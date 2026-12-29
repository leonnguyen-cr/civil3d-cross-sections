using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using CivEntity = Autodesk.Civil.DatabaseServices.Entity;

public class InfoCmd
{
    static StringBuilder sb = new StringBuilder();
    static string OUT = Environment.GetEnvironmentVariable("XS_OUT") ?? Path.Combine(Path.GetTempPath(), "xs_info.txt"); static void W(string s) { File.AppendAllText(OUT, s + "\r\n"); }
    static string N(Transaction tr, ObjectId id)
    {
        if (id.IsNull) return "<null>";
        try { var o = tr.GetObject(id, OpenMode.ForRead); try { return (string)((dynamic)o).Name; } catch { return o.GetType().Name; } }
        catch (System.Exception e) { return "<err " + e.Message + ">"; }
    }

    static void Api(Type t)
    {
        W("== API " + t.FullName);
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            if (!m.IsSpecialName) W("  M " + m.ReturnType.Name + " " + m.Name + "(" + string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)) + ")");
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            W("  P " + p.PropertyType.Name + " " + p.Name + (p.CanWrite ? " {rw}" : ""));
    }

    static void Props(object o, string ind)
    {
        foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0) continue;
            var pt = p.PropertyType;
            if (!(pt.IsPrimitive || pt == typeof(string) || pt.IsEnum || pt == typeof(ObjectId) || pt == typeof(Point3d) || pt == typeof(Point2d))) continue;
            if (p.DeclaringType.Namespace != null && p.DeclaringType.Namespace.StartsWith("Autodesk.AutoCAD.DatabaseServices") && p.DeclaringType != typeof(object)) continue;
            try { W(ind + p.Name + " = " + p.GetValue(o)); } catch { }
        }
    }

    [CommandMethod("XSINFO")]
    public void Run()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var db = doc.Database;
        if (File.Exists(OUT)) File.Delete(OUT); string outp = Environment.GetEnvironmentVariable("XS_OUT") ?? Path.Combine(Path.GetTempPath(), "xs_info.txt");
        try
        {
            var civ = CivilDocument.GetCivilDocument(db);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                W("FILE " + db.Filename);
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                var counts = new Dictionary<string, int>();
                foreach (ObjectId id in ms) { var k = id.ObjectClass.DxfName + "/" + id.ObjectClass.Name; counts[k] = counts.TryGetValue(k, out var c) ? c + 1 : 1; }
                W("== MODELSPACE COUNTS"); foreach (var kv in counts.OrderBy(k => k.Key)) W("  " + kv.Key + " : " + kv.Value);

                var aligns = new List<ObjectId>();
                foreach (ObjectId id in civ.GetAlignmentIds()) aligns.Add(id);
                foreach (ObjectId id in civ.GetSitelessAlignmentIds()) if (!aligns.Contains(id)) aligns.Add(id);
                foreach (var aid in aligns)
                {
                    var al = (Alignment)tr.GetObject(aid, OpenMode.ForRead);
                    W("== ALIGNMENT '" + al.Name + "' ref=" + al.IsReferenceObject + " sub=" + al.IsReferenceSubObject + " sta " + al.StartingStation.ToString("F3") + "-" + al.EndingStation.ToString("F3") + " style=" + N(tr, al.StyleId) + " layer=" + al.Layer);
                    foreach (ObjectId pid in al.GetProfileIds()) { var pr = (Profile)tr.GetObject(pid, OpenMode.ForRead); W("   profile '" + pr.Name + "' type=" + pr.ProfileType + " ref=" + pr.IsReferenceObject); }
                    foreach (ObjectId gid in al.GetSampleLineGroupIds())
                    {
                        var g = (SampleLineGroup)tr.GetObject(gid, OpenMode.ForWrite);
                        W("   SLG '" + g.Name + "' ref=" + g.IsReferenceObject + " sub=" + g.IsReferenceSubObject + " layer=" + g.Layer + " style? ");
                        
                        try
                        {
                            var srcs = g.GetSectionSources();
                            foreach (SectionSource s in srcs)
                                W("      SRC type=" + s.SourceType + " sampled=" + s.IsSampled + " src=" + N(tr, s.SourceId) + " style=" + N(tr, s.StyleId) + " labelset? " + TryP(s, "SectionLabelSetId", tr) + " update=" + TryP(s, "UpdateMode", tr));
                        }
                        catch (System.Exception e) { W("      SRC err " + e.Message); }
                        int i = 0;
                        foreach (ObjectId sid in g.GetSampleLineIds())
                        {
                            var sl = (SampleLine)tr.GetObject(sid, OpenMode.ForRead);
                            var svs = sl.GetSectionViewIds();
                            W("      SL[" + (i++) + "] '" + sl.Name + "' sta=" + sl.Station.ToString("F3") + " views=" + svs.Count + " sections=" + sl.GetSectionIds().Count + " style=" + N(tr, sl.StyleId) + " layer=" + sl.Layer);
                            foreach (ObjectId vid in svs)
                            {
                                var sv = (SectionView)tr.GetObject(vid, OpenMode.ForRead);
                                W("         SV '" + sv.Name + "' loc=" + sv.Location + " style=" + N(tr, sv.StyleId) + " layer=" + sv.Layer);
                                foreach (var nm in new[]{"OffsetLeft","OffsetRight","IsOffsetRangeAutomatic","ElevationMin","ElevationMax","IsElevationRangeAutomatic","Description"}) W("            sv." + nm + " = " + TryP(sv, nm, tr));
                            }
                        }
                        try
                        {
                            var grps = g.SectionViewGroups;
                            W("      SVGROUPS count=" + grps.Count);
                            for (int k = 0; k < grps.Count; k++)
                            {
                                var sg = grps[k];
                                W("       group[" + k + "] views=" + sg.GetSectionViewIds().Count);
                                foreach (var nm in new[]{"PlotStyleId","SampleLineGroupId","Name"}) W("          grp." + nm + " = " + TryP(sg, nm, tr));
                            }
                        }
                        catch (System.Exception e) { W("      SVGROUPS err " + e.Message); }
                    }
                }

                W("== STYLES");
                try { foreach (ObjectId id in civ.Styles.SectionViewStyles) W("  SectionViewStyle: " + N(tr, id)); } catch (System.Exception e) { W(" svs err " + e.Message); }
                try { foreach (ObjectId id in civ.Styles.GroupPlotStyles) W("  GroupPlotStyle: " + N(tr, id)); } catch (System.Exception e) { W(" gps err " + e.Message); }
                try { foreach (ObjectId id in civ.Styles.SectionViewBandSetStyles) W("  SV BandSet: " + N(tr, id)); } catch (System.Exception e) { W(" bandset err " + e.Message); }
                try { foreach (ObjectId id in civ.Styles.SampleLineStyles) W("  SampleLineStyle: " + N(tr, id)); } catch (System.Exception e) { W(" sls err " + e.Message); }
                try { foreach (ObjectId id in civ.Styles.SectionStyles) W("  SectionStyle: " + N(tr, id)); } catch (System.Exception e) { W(" ss err " + e.Message); }
                try { foreach (ObjectId id in civ.Styles.LabelSetStyles.SectionLabelSetStyles) W("  SectionLabelSet: " + N(tr, id)); } catch (System.Exception e) { W(" sls err " + e.Message); }
                try { foreach (ObjectId id in civ.CorridorCollection) W("  Corridor: " + N(tr, id) + " ref=" + ((Corridor)tr.GetObject(id, OpenMode.ForRead)).IsReferenceObject); } catch (System.Exception e) { W(" cor err " + e.Message); }
                try { foreach (ObjectId id in civ.GetSurfaceIds()) { var s = (Autodesk.Civil.DatabaseServices.Surface)tr.GetObject(id, OpenMode.ForRead); W("  Surface: " + s.Name + " ref=" + s.IsReferenceObject); } } catch (System.Exception e) { W(" surf err " + e.Message); }
                tr.Abort();
            }
            W("");
            Api(typeof(SectionViewGroupCollection));
            Api(typeof(SectionViewGroup));
            foreach (var t in typeof(SectionViewGroupCollection).Assembly.GetTypes().Where(t => t.IsPublic && (t.Name.StartsWith("SectionViewGroupCreation") || t.Name.StartsWith("MultipleSectionView") || t.Name.Contains("SectionViewGroupCreation"))))
                Api(t);
            Api(typeof(SampleLineGroup)); Api(typeof(SectionSource)); Api(typeof(SectionSourceCollection)); Api(typeof(SampleLine)); Api(typeof(SampleLineVertex)); Api(typeof(SectionViewBandSet)); Api(typeof(SectionViewBandItem)); Api(typeof(SectionViewBandItemCollection)); Api(typeof(SectionDisplayOptionCollection)); Api(typeof(SectionDisplayOption)); Api(typeof(Autodesk.Civil.DatabaseServices.Section)); Api(typeof(SampleLineVertexCollection));
            Api(typeof(SectionView));
        }
        catch (System.Exception e) { W("FATAL " + e); }
        
        doc.Editor.WriteMessage("\nXSINFO done\n");
    }

    static string TryP(object o, string name, Transaction tr)
    {
        var p = o.GetType().GetProperty(name); if (p == null) return "-";
        var v = p.GetValue(o); if (v is ObjectId id) return N(tr, id); return v?.ToString();
    }
}








