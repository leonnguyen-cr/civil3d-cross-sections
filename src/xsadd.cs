using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;
using CSection = Autodesk.Civil.DatabaseServices.Section;

public class XsAddCmd
{
    static string OUT = Environment.GetEnvironmentVariable("XS_OUT") ?? Path.Combine(Path.GetTempPath(), "xs_add.txt");
    static void W(string s) { File.AppendAllText(OUT, s + "\r\n"); }
    static string S(string k, string d) { var v = Environment.GetEnvironmentVariable(k); return string.IsNullOrEmpty(v) ? d : v; }
    // corridor surface sections are named "<corridor> <surface>"
    static bool IsSrc(string src, string name) { return src == name || src.EndsWith(" " + name); }
    // style: the env override by name, else the id read from the reference group
    static ObjectId Pick(Transaction tr, IEnumerable<ObjectId> ids, string env, ObjectId fromRef)
    {
        var v = Environment.GetEnvironmentVariable(env);
        ObjectId id = string.IsNullOrEmpty(v) ? fromRef : Find(tr, ids, v);
        W("auto " + env + " = " + N(tr, id) + (string.IsNullOrEmpty(v) ? "  (from reference)" : "  (set by user)"));
        return id;
    }
    // source of a band section; null when the band type has none (segment bands have only one)
    static string SrcName(Transaction tr, Func<ObjectId> get)
    {
        try { var id = get(); return id.IsNull ? null : ((CSection)tr.GetObject(id, OpenMode.ForRead)).SourceName; } catch (System.InvalidOperationException) { return null; }
    }
    // number for the report; empty sections do not support every property
    static string F2(Func<double> get) { try { return get().ToString("F2"); } catch (System.Exception) { return "-"; } }
    // content of a band item, to compare a view's bands with the band sets
    static string BandSig(object o)
    {
        return string.Join("|", new[] { "BandType", "MajorInterval", "MinorInterval", "Weeding", "Gap", "StaggerLabel", "ShowLabels" }.Select(p =>
        {
            try { var v = o.GetType().GetProperty(p).GetValue(o); return v is double d ? d.ToString("F4", CultureInfo.InvariantCulture) : v?.ToString(); } catch { return "?"; }
        }));
    }
    static double Env(string k, double d) { var v = Environment.GetEnvironmentVariable(k); return string.IsNullOrEmpty(v) ? d : double.Parse(v, CultureInfo.InvariantCulture); }
    static string N(Transaction tr, ObjectId id)
    {
        if (id.IsNull) return "<null>";
        try { var o = tr.GetObject(id, OpenMode.ForRead); try { return (string)((dynamic)o).Name; } catch { return o.GetType().Name; } } catch (System.Exception e) { return "<err " + e.Message + ">"; }
    }
    static ObjectId Find(Transaction tr, IEnumerable<ObjectId> ids, string name)
    {
        foreach (var id in ids) if (N(tr, id) == name) return id;
        throw new System.Exception("style not found: " + name);
    }
    static IEnumerable<ObjectId> E(System.Collections.IEnumerable c) { foreach (ObjectId id in c) yield return id; }

    [CommandMethod("XSADD")]
    public void Run()
    {
        if (File.Exists(OUT)) File.Delete(OUT);
        string mode = Environment.GetEnvironmentVariable("XS_MODE") ?? "probe";
        double L, R;
        double ix = Env("XS_IX", 0), iy = Env("XS_IY", 0);
        var doc = Application.DocumentManager.MdiActiveDocument;
        var db = doc.Database;
        try
        {
            var civ = CivilDocument.GetCivilDocument(db);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                ObjectId alId = ObjectId.Null, refSlg = ObjectId.Null;
                foreach (ObjectId id in civ.GetAlignmentIds())
                {
                    var a = (Alignment)tr.GetObject(id, OpenMode.ForRead);
                    if (a.Name == S("XS_ALIGN", "")) alId = id;
                    if (a.Name == S("XS_REF_ALIGN", "") && a.GetSampleLineGroupIds().Count > 0) refSlg = a.GetSampleLineGroupIds()[0];
                }
                if (alId.IsNull) throw new System.Exception("alignment not found: XS_ALIGN = " + S("XS_ALIGN", "(not set)"));
                if (refSlg.IsNull) throw new System.Exception("no alignment with sample lines: XS_REF_ALIGN = " + S("XS_REF_ALIGN", "(not set)"));
                var al = (Alignment)tr.GetObject(alId, OpenMode.ForRead);
                if (al.GetSampleLineGroupIds().Count > 0) throw new System.Exception("target alignment already has a sample line group");
                var rg = (SampleLineGroup)tr.GetObject(refSlg, OpenMode.ForWrite);

                // everything not set by the user is read from the reference group
                var sty = civ.Styles;
                var rsl = (SampleLine)tr.GetObject(rg.GetSampleLineIds()[0], OpenMode.ForRead);
                if (rsl.GetSectionViewIds().Count == 0 || rg.SectionViewGroups.Count == 0) throw new System.Exception("the reference alignment has no section views to copy from");
                var refView = (SectionView)tr.GetObject(rsl.GetSectionViewIds()[0], OpenMode.ForRead);
                var rgrp = rg.SectionViewGroups[0];
                ObjectId svStyle = Pick(tr, E(sty.SectionViewStyles), "XS_VIEW_STYLE", refView.StyleId);
                ObjectId plotSt = Pick(tr, E(sty.GroupPlotStyles), "XS_PLOT_STYLE", rgrp.PlotStyleId);
                ObjectId slStyle = Pick(tr, E(sty.SampleLineStyles), "XS_SL_STYLE", rsl.StyleId);

                // swath: the most common left/right width of the reference sample lines
                var refAl = (Alignment)tr.GetObject(rg.ParentAlignmentId, OpenMode.ForRead);
                var widths = new List<(double, double)>();
                foreach (ObjectId sid in rg.GetSampleLineIds())
                {
                    var s0 = (SampleLine)tr.GetObject(sid, OpenMode.ForRead); double lo = 0, hi = 0;
                    try { for (int i = 0; i < s0.Vertices.Count; i++) { double sta = 0, off = 0; var p = s0.Vertices[i].Location; refAl.StationOffset(p.X, p.Y, ref sta, ref off); lo = Math.Min(lo, off); hi = Math.Max(hi, off); } } catch { continue; }
                    widths.Add((Math.Round(-lo, 2), Math.Round(hi, 2)));
                }
                var usual = widths.Count > 0 ? widths.GroupBy(w => w).OrderByDescending(w => w.Count()).First().Key : (0.0, 0.0);
                L = Env("XS_L", usual.Item1); R = Env("XS_R", usual.Item2);
                W("auto swath left " + L + " right " + R + "  (reference: " + usual.Item1 + " / " + usual.Item2 + " on " + widths.Count(w => w.Equals(usual)) + " of " + widths.Count + " sample lines)");
                if (L <= 0 && R <= 0) throw new System.Exception("swath width not found, set XS_L and XS_R");

                // surfaces that the reference group samples, by name, with their section styles
                var refSurf = new Dictionary<string, ObjectId>(); var tins = new List<string>(); var corrSurfs = new List<string>();
                foreach (SectionSource s in rg.GetSectionSources())
                {
                    if (!s.IsSampled) continue;
                    string nm = N(tr, s.SourceId);
                    if (s.SourceType == SectionSourceType.TinSurface) { refSurf[nm] = s.StyleId; tins.Add(nm); }
                    else if (s.SourceType == SectionSourceType.CorridorSurface) { refSurf[nm] = s.StyleId; corrSurfs.Add(nm); }
                    else if (s.SourceType != SectionSourceType.Corridor) W("note: reference also samples " + s.SourceType + " " + nm + ", not copied");
                }
                string exName = S("XS_SURF_EXIST", tins.Contains("Existing Surface") ? "Existing Surface" : tins.Count == 1 ? tins[0] : "");
                string deName = S("XS_SURF_DESIGN", tins.Contains("Proposed Surface") ? "Proposed Surface" : corrSurfs.Count > 0 ? corrSurfs[0] : tins.Count == 2 && exName != "" ? tins.First(x => x != exName) : "");
                W("auto existing surface = " + exName + ", design surface = " + deName + "  (reference samples: " + string.Join(", ", refSurf.Keys) + ")");
                if (exName == "" || deName == "") throw new System.Exception("set XS_SURF_EXIST and XS_SURF_DESIGN to two of: " + string.Join(", ", refSurf.Keys));
                ObjectId secDesign = Pick(tr, E(sty.SectionStyles), "XS_SEC_DESIGN", refSurf.TryGetValue(deName, out var sd) ? sd : ObjectId.Null);
                ObjectId secExist = Pick(tr, E(sty.SectionStyles), "XS_SEC_EXIST", refSurf.TryGetValue(exName, out var se) ? se : ObjectId.Null);
                // corridor section style: take it from an existing corridor section
                ObjectId secCorr = ObjectId.Null, refDesignSec = ObjectId.Null;
                foreach (ObjectId sid in rsl.GetSectionIds()) { var s = (CSection)tr.GetObject(sid, OpenMode.ForRead); if (s.SourceType == SectionSourceType.Corridor) secCorr = s.StyleId; else if (IsSrc(s.SourceName, deName)) refDesignSec = sid; }
                W("corridor section style = " + N(tr, secCorr));

                // band set: the API does not tell which set a view uses, so compare the contents.
                // One match is used; with several the user chooses (they can differ in band style, e.g. colours).
                var problems = new List<string>();
                ObjectId bandSet = ObjectId.Null;
                if (S("XS_BANDSET", "") != "") bandSet = Pick(tr, E(sty.SectionViewBandSetStyles), "XS_BANDSET", ObjectId.Null);
                else
                {
                    string want = string.Join(" + ", refView.Bands.GetBottomBandItems().Cast<object>().Select(BandSig));
                    var same = new List<ObjectId>();
                    foreach (ObjectId id in sty.SectionViewBandSetStyles)
                    {
                        var st = tr.GetObject(id, OpenMode.ForRead); var m = st.GetType().GetMethod("GetBottomBandSetItems");
                        if (m != null && string.Join(" + ", ((System.Collections.IEnumerable)m.Invoke(st, null)).Cast<object>().Select(BandSig)) == want) same.Add(id);
                    }
                    if (same.Count == 1) { bandSet = same[0]; W("auto XS_BANDSET = " + N(tr, bandSet) + "  (the only band set with the content of the reference view)"); }
                    else problems.Add("set XS_BANDSET to one of: " + string.Join(" | ", (same.Count > 0 ? same : E(sty.SectionViewBandSetStyles)).Select(b => N(tr, b))) + (same.Count > 0 ? "  (same content as the reference view)" : "  (none has the content of the reference view)"));
                }

                // label set: the one whose label styles are those on the reference design section
                ObjectId labelSet = ObjectId.Null;
                if (S("XS_LABELSET", "") != "") labelSet = Pick(tr, E(sty.LabelSetStyles.SectionLabelSetStyles), "XS_LABELSET", ObjectId.Null);
                else
                {
                    var used = new HashSet<string>();
                    foreach (var ids in new System.Collections.IEnumerable[] { refView.GetSectionGradeBreakLabelGroupIds(), refView.GetSectionSegmentLabelGroupIds(), refView.GetSectionOffsetLabelGroupIds(), refView.GetSectionMinorOffsetLabelGroupIds() })
                        foreach (ObjectId lid in ids) { dynamic o = tr.GetObject(lid, OpenMode.ForRead); if ((ObjectId)o.FeatureId == refDesignSec) used.Add(N(tr, (ObjectId)o.StyleId)); }
                    var fit = new List<ObjectId>();
                    foreach (ObjectId id in sty.LabelSetStyles.SectionLabelSetStyles)
                    {
                        var has = new HashSet<string>();
                        if (tr.GetObject(id, OpenMode.ForRead) is System.Collections.IEnumerable en) foreach (dynamic it in en) has.Add((string)it.LabelStyleName);
                        if (has.SetEquals(used)) fit.Add(id);
                    }
                    if (fit.Count > 0) labelSet = fit[0];
                    W("auto XS_LABELSET: labels on the reference design section: " + (used.Count > 0 ? string.Join(", ", used) : "none") + "; matching label sets: " + (fit.Count > 0 ? string.Join(" | ", fit.Select(x => N(tr, x))) : "none"));
                    if (used.Count > 0 && fit.Count != 1) problems.Add("set XS_LABELSET to one of: " + string.Join(" | ", (fit.Count > 0 ? fit : E(sty.LabelSetStyles.SectionLabelSetStyles)).Select(x => N(tr, x))));
                }
                foreach (var pb in problems) W("CHOOSE: " + pb);
                if (problems.Count > 0 && mode == "build") throw new System.Exception("nothing created: " + string.Join("; ", problems));

                ObjectId gid = SampleLineGroup.Create(S("XS_SLG_NAME", al.Name), alId);
                var g = (SampleLineGroup)tr.GetObject(gid, OpenMode.ForWrite);
                g.Layer = rg.Layer;
                g.DefaultSamplineStyleId = rg.DefaultSamplineStyleId;
                g.DefaultSamplineLabelStyleId = rg.DefaultSamplineLabelStyleId;

                ObjectId proposedId = ObjectId.Null;
                foreach (SectionSource s in g.GetSectionSources())
                {
                    string nm = N(tr, s.SourceId);
                    if ((s.SourceType == SectionSourceType.TinSurface || s.SourceType == SectionSourceType.CorridorSurface) && nm == deName) { s.IsSampled = true; if (!secDesign.IsNull) s.StyleId = secDesign; proposedId = s.SourceId; }
                    else if (s.SourceType == SectionSourceType.TinSurface && nm == exName) { s.IsSampled = true; if (!secExist.IsNull) s.StyleId = secExist; }
                    else if (s.SourceType == SectionSourceType.Corridor) { s.IsSampled = true; if (!secCorr.IsNull) s.StyleId = secCorr; }
                    else if ((s.SourceType == SectionSourceType.TinSurface || s.SourceType == SectionSourceType.CorridorSurface) && refSurf.TryGetValue(nm, out var rst)) { s.IsSampled = true; s.StyleId = rst; }
                    else s.IsSampled = false;
                    W("source " + s.SourceType + " " + nm + " sampled=" + s.IsSampled + " style=" + N(tr, s.StyleId));
                }

                var stations = new List<double>();
                for (double st = Env("XS_START", 10); st < al.EndingStation - 0.5; st += Env("XS_STEP", 10)) stations.Add(st);
                if (S("XS_END", "1") == "1") stations.Add(al.EndingStation);
                var names = new HashSet<string>();
                foreach (ObjectId a2 in civ.GetAlignmentIds())
                    foreach (ObjectId g2 in ((Alignment)tr.GetObject(a2, OpenMode.ForRead)).GetSampleLineGroupIds())
                        foreach (ObjectId s2 in ((SampleLineGroup)tr.GetObject(g2, OpenMode.ForRead)).GetSampleLineIds())
                            names.Add(((SampleLine)tr.GetObject(s2, OpenMode.ForRead)).Name);
                foreach (var st in stations)
                {
                    double x1 = 0, y1 = 0, x2 = 0, y2 = 0, xc = 0, yc = 0;
                    al.PointLocation(st, -L, ref x1, ref y1);
                    al.PointLocation(st, 0, ref xc, ref yc);
                    al.PointLocation(st, R, ref x2, ref y2);
                    var pts = new Point2dCollection { new Point2d(x1, y1), new Point2d(xc, yc), new Point2d(x2, y2) };
                    string nm = st.ToString("F3", CultureInfo.InvariantCulture); int k = 2;
                    while (names.Contains(nm)) nm = st.ToString("F3", CultureInfo.InvariantCulture) + " (" + (k++) + ")";
                    names.Add(nm);
                    var slId = SampleLine.Create(nm, gid, pts);
                    var sl = (SampleLine)tr.GetObject(slId, OpenMode.ForWrite);
                    sl.StyleId = slStyle; sl.Layer = rsl.Layer; sl.LockToStation = true;
                    W("SL " + nm + " sta=" + sl.Station.ToString("F3"));
                }
                tr.TransactionManager.QueueForGraphicsFlush();
                // report sampled section extents
                foreach (ObjectId sid in g.GetSampleLineIds())
                {
                    var sl = (SampleLine)tr.GetObject(sid, OpenMode.ForRead);
                    foreach (ObjectId secId in sl.GetSectionIds())
                    {
                        var s = (CSection)tr.GetObject(secId, OpenMode.ForRead);
                        double lo = double.NaN, ro = double.NaN;
                        try { var pts = s.SectionPoints; if (pts.Count > 0) { lo = Enumerable.Range(0, pts.Count).Min(i => pts[i].Location.X); ro = Enumerable.Range(0, pts.Count).Max(i => pts[i].Location.X); } } catch { }
                        W("   SEC " + sl.Name + " " + s.SourceName + " pts " + lo.ToString("F2") + " .. " + ro.ToString("F2") + " elev " + F2(() => s.MinmumElevation) + "-" + F2(() => s.MaximumElevation));
                    }
                }
                foreach (ObjectId sid in g.GetSampleLineIds())
                {
                    var sl = (SampleLine)tr.GetObject(sid, OpenMode.ForRead);
                    List<Point3d> P = null, Q = null;
                    foreach (ObjectId secId in sl.GetSectionIds())
                    {
                        var s = (CSection)tr.GetObject(secId, OpenMode.ForRead);
                        var lst = new List<Point3d>(); var sp = s.SectionPoints; for (int i = 0; i < sp.Count; i++) lst.Add(sp[i].Location);
                        lst = lst.OrderBy(p => p.X).ToList();
                        if (IsSrc(s.SourceName, deName)) P = lst; else if (IsSrc(s.SourceName, exName)) Q = lst;
                    }
                    if (P == null || Q == null || P.Count == 0 || Q.Count == 0) { W("   DIFF " + sl.Name + " skipped (design or existing surface has no section here)"); continue; }
                    Func<List<Point3d>, double, double> at = (lst, x) => { for (int i = 1; i < lst.Count; i++) if (x <= lst[i].X) { var a = lst[i - 1]; var b = lst[i]; return b.X == a.X ? a.Y : a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X); } return lst[lst.Count - 1].Y; };
                    double mn = 99, mx = -99;
                    for (double x = -L; x <= R; x += 0.25) { if (Math.Abs(at(P, x) - at(Q, x)) > 0.02) { mn = Math.Min(mn, x); mx = Math.Max(mx, x); } }
                    W("   DIFF " + sl.Name + " design extent " + mn.ToString("F2") + " .. " + mx.ToString("F2"));
                }


                if (mode == "build")
                {
                    var ro = new SectionViewGroupCreationRangeOptions(gid);
                    var po = new SectionViewGroupCreationPlacementOptions();
                    string tpl = S("XS_TEMPLATE", rgrp.TemplateFilePath), lay = S("XS_LAYOUT", rgrp.LayoutName);
                    if (File.Exists(tpl)) po.UseProductionPlacement(tpl, lay);
                    else { po.UseDraftPlacement(); W("template not found, draft placement used (no sheet frames): " + tpl); }
                    var grp = g.SectionViewGroups.Add(new Point3d(ix, iy, 0), al.StartingStation, al.EndingStation, ro, po);
                    grp.PlotStyleId = plotSt;
                    // label set on the proposed surface sections, as in the reference groups
                    foreach (SectionSource s in g.GetSectionSources())
                        if (s.SourceId == proposedId && !labelSet.IsNull) grp.ImportLabelSetForSectionsInGroup(s, labelSet);

                    // reference bands from an existing view
                    var refBands = refView.Bands.GetBottomBandItems();
                    var refPairs = new List<(string, string)>();
                    foreach (var bi in refBands) refPairs.Add((SrcName(tr, () => bi.Section1Id), SrcName(tr, () => bi.Section2Id)));

                    foreach (ObjectId vid in grp.GetSectionViewIds())
                    {
                        var sv = (SectionView)tr.GetObject(vid, OpenMode.ForWrite);
                        sv.StyleId = svStyle;
                        sv.Layer = refView.Layer;
                        sv.Bands.ImportBandSetStyle(bandSet);
                        var sl = (SampleLine)tr.GetObject(sv.SampleLineId, OpenMode.ForRead);
                        var bySrc = new Dictionary<string, ObjectId>();
                        foreach (ObjectId secId in sl.GetSectionIds()) bySrc[((CSection)tr.GetObject(secId, OpenMode.ForRead)).SourceName] = secId;
                        var items = sv.Bands.GetBottomBandItems();
                        int i = 0;
                        foreach (var bi in items)
                        {
                            if (i < refPairs.Count)
                            {
                                if (refPairs[i].Item1 == null) { } else if (bySrc.TryGetValue(refPairs[i].Item1, out var s1)) bi.Section1Id = s1; else W("band " + i + ": source not sampled, left as imported: " + refPairs[i].Item1);
                                if (refPairs[i].Item2 == null) { } else if (bySrc.TryGetValue(refPairs[i].Item2, out var s2)) bi.Section2Id = s2; else W("band " + i + ": source not sampled, left as imported: " + refPairs[i].Item2);
                                try { bi.MajorInterval = refBands[i].MajorInterval; bi.MinorInterval = refBands[i].MinorInterval; } catch (System.InvalidOperationException) { } // segment bands have no intervals
                            }
                            i++;
                        }
                        sv.Bands.SetBottomBandItems(items);
                    }
                    grp.UpdateLayout();
                    foreach (ObjectId vid in grp.GetSectionViewIds())
                    {
                        var sv = (SectionView)tr.GetObject(vid, OpenMode.ForRead);
                        string ext = ""; try { var x = sv.GeometricExtents; ext = x.MinPoint + " - " + x.MaxPoint; } catch { }
                        W("SV " + sv.Name + " style=" + N(tr, sv.StyleId) + " loc=" + sv.Location + " ext=" + ext + " off " + sv.OffsetLeft + "/" + sv.OffsetRight + " elev " + sv.ElevationMin.ToString("F2") + "-" + sv.ElevationMax.ToString("F2"));
                        foreach (var bi in sv.Bands.GetBottomBandItems()) W("    band " + bi.BandType + " " + SrcName(tr, () => bi.Section1Id) + " / " + SrcName(tr, () => bi.Section2Id));
                        foreach (ObjectId lid in sv.GetSectionGradeBreakLabelGroupIds()) { var o = tr.GetObject(lid, OpenMode.ForRead); W("    gb label " + N(tr, ((dynamic)o).StyleId) + " layer=" + ((Autodesk.AutoCAD.DatabaseServices.Entity)o).Layer); }
                    }
                    W("GROUP " + grp.Name + " plot=" + N(tr, grp.PlotStyleId) + " layout=" + grp.LayoutName);
                    tr.Commit();
                    W("COMMITTED");
                }
                else tr.Abort();
            }
            if (mode == "build")
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                        if (id.ObjectClass.DxfName == "AECC_SECTION_CORRIDOR" || id.ObjectClass.DxfName == "AECC_SECTION")
                        {
                            var s = tr.GetObject(id, OpenMode.ForRead) as CSection;
                            if (s == null || s.SourceType != SectionSourceType.Corridor) continue;
                            var sl = (SampleLine)tr.GetObject(s.SampleLineId, OpenMode.ForRead);
                            var gg = (SampleLineGroup)tr.GetObject(sl.GroupId, OpenMode.ForRead);
                            
                            var sp = s.SectionPoints; double lo = 99, hi = -99;
                            for (int i = 0; i < sp.Count; i++) { lo = Math.Min(lo, sp[i].Location.X); hi = Math.Max(hi, sp[i].Location.X); }
                            W("CORR " + sl.Name + " n=" + sp.Count + " " + lo.ToString("F2") + " .. " + hi.ToString("F2") + " LeftOff=" + F2(() => s.LeftOffset) + " RightOff=" + F2(() => s.RightOffset));
                        }
                    foreach (ObjectId id in ms)
                        if (id.ObjectClass.DxfName == "AECC_SHEET") { var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead); W("SHEET ext=" + e.GeometricExtents.MinPoint + " - " + e.GeometricExtents.MaxPoint); }
                    tr.Abort();
                }
            }
        }
        catch (System.Exception e) { W("FATAL " + e); }
        doc.Editor.WriteMessage("\nXSADD done\n");
    }
}





