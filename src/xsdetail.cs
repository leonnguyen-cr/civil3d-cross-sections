using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using CSection = Autodesk.Civil.DatabaseServices.Section;

public class DetailCmd
{
    static string OUT = Environment.GetEnvironmentVariable("XS_OUT") ?? Path.Combine(Path.GetTempPath(), "xs_detail.txt");
    static void W(string s) { File.AppendAllText(OUT, s + "\r\n"); }
    static string N(Transaction tr, ObjectId id)
    {
        if (id.IsNull) return "<null>";
        try { var o = tr.GetObject(id, OpenMode.ForRead); try { return (string)((dynamic)o).Name; } catch { return o.GetType().Name; } }
        catch (System.Exception e) { return "<err " + e.Message + ">"; }
    }
    static string V(object o, string name, Transaction tr)
    {
        try
        {
            var p = o.GetType().GetProperty(name); if (p == null) return "-";
            var v = p.GetValue(o); if (v is ObjectId id) return N(tr, id); return v?.ToString();
        }
        catch (System.Exception e) { return "<err " + (e.InnerException?.Message ?? e.Message) + ">"; }
    }

    [CommandMethod("XSDETAIL")]
    public void Run()
    {
        if (File.Exists(OUT)) File.Delete(OUT);
        var db = Application.DocumentManager.MdiActiveDocument.Database;
        try
        {
            var civ = CivilDocument.GetCivilDocument(db);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                W("FILE " + db.Filename);
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    var dxf = id.ObjectClass.DxfName;
                    if (dxf == "INSERT" || dxf == "LINE" || dxf == "AECC_SHEET")
                    {
                        var e = (Autodesk.AutoCAD.DatabaseServices.Entity)tr.GetObject(id, OpenMode.ForRead);
                        string ext = ""; try { var x = e.GeometricExtents; ext = x.MinPoint + " - " + x.MaxPoint; } catch { }
                        W("ENT " + dxf + " layer=" + e.Layer + " ext=" + ext + (e is BlockReference br ? " block=" + br.Name + " pos=" + br.Position : "") + (e is Line ln ? " " + ln.StartPoint + "->" + ln.EndPoint : ""));
                    }
                }
                foreach (ObjectId aid in civ.GetAlignmentIds())
                {
                    var al = (Alignment)tr.GetObject(aid, OpenMode.ForRead);
                    W("== ALIGNMENT " + al.Name + " len=" + al.Length.ToString("F3"));
                    foreach (ObjectId gid in al.GetSampleLineGroupIds())
                    {
                        var g = (SampleLineGroup)tr.GetObject(gid, OpenMode.ForWrite);
                        W(" SLG " + g.Name + " defSLstyle=" + N(tr, g.DefaultSamplineStyleId) + " defSLlabel=" + N(tr, g.DefaultSamplineLabelStyleId) + " layer=" + g.Layer);
                        foreach (ObjectId lg in g.GetAvailableSampleLineLabelGroupIds()) { var o = tr.GetObject(lg, OpenMode.ForRead); W("   SL label group " + o.GetType().Name + " style=" + V(o, "StyleId", tr) + " layer=" + ((Autodesk.AutoCAD.DatabaseServices.Entity)o).Layer); }
                        bool first = true;
                        foreach (ObjectId sid in g.GetSampleLineIds())
                        {
                            var sl = (SampleLine)tr.GetObject(sid, OpenMode.ForRead);
                            var verts = string.Join(" | ", Enumerable.Range(0, sl.Vertices.Count).Select(i => sl.Vertices[i]).Select(v => v.Side + "@" + v.Location.X.ToString("F3") + "," + v.Location.Y.ToString("F3")));
                            double sx = 0, sy = 0; double off = 0, sta = 0;
                            var offs = new List<string>();
                            for (int i = 0; i < sl.Vertices.Count; i++) { var p = sl.Vertices[i].Location; try { al.StationOffset(p.X, p.Y, ref sta, ref off); offs.Add(off.ToString("F2")); } catch { offs.Add("?"); } }
                            W("  SL " + sl.Name + " #" + sl.Number + " sta=" + sl.Station.ToString("F3") + " lock=" + sl.LockToStation + " style=" + N(tr, sl.StyleId) + " offsets=[" + string.Join(",", offs) + "]");
                            foreach (ObjectId secId in sl.GetSectionIds())
                            {
                                var s = (CSection)tr.GetObject(secId, OpenMode.ForRead);
                                if (first) W("     SEC " + s.SourceName + " type=" + s.SourceType + " style=" + N(tr, s.StyleId) + " Lsw=" + s.LeftSwathWidth + " Rsw=" + s.RightSwathWidth + " layer=" + s.Layer);
                            }
                            foreach (ObjectId vid in sl.GetSectionViewIds())
                            {
                                var sv = (SectionView)tr.GetObject(vid, OpenMode.ForRead);
                                if (first)
                                {
                                    W("     SV " + sv.Name + " group=" + sv.SectionViewGroupName + " layer=" + sv.Layer);
                                    try
                                    {
                                        foreach (var kind in new[] { "TOP", "BOTTOM" })
                                        {
                                            var items = kind == "TOP" ? sv.Bands.GetTopBandItems() : sv.Bands.GetBottomBandItems();
                                            foreach (var bi in items)
                                            {
                                                var props = bi.GetType().GetProperties().Where(pp => pp.GetIndexParameters().Length == 0).Select(pp => pp.Name + "=" + V(bi, pp.Name, tr));
                                                W("       BAND " + kind + " " + string.Join("; ", props));
                                            }
                                        }
                                    }
                                    catch (System.Exception e) { W("       BAND err " + e.Message); }
                                    var lbls = new Dictionary<string, ObjectIdCollection> {
                                        {"gradebreak", sv.GetSectionGradeBreakLabelGroupIds()}, {"offset", sv.GetSectionOffsetLabelGroupIds()}, {"minoroffset", sv.GetSectionMinorOffsetLabelGroupIds()},
                                        {"segment", sv.GetSectionSegmentLabelGroupIds()}, {"corridorpt", sv.GetSectionCorridorPointLabelGroupIds()}, {"offsetelev", sv.GetSectionViewOffsetElevationLabelIds()},
                                        {"depth", sv.GetSectionViewDepthLabelIds()}, {"projection", sv.GetSectionProjectionLabelIds()}, {"pipe", sv.GetPipeSectionLabelIds()}, {"struct", sv.GetStructureSectionLabelIds()} };
                                    foreach (var kv in lbls)
                                        foreach (ObjectId lid in kv.Value)
                                        {
                                            var o = tr.GetObject(lid, OpenMode.ForRead);
                                            W("       LABEL " + kv.Key + " " + o.GetType().Name + " style=" + V(o, "StyleId", tr) + " layer=" + ((Autodesk.AutoCAD.DatabaseServices.Entity)o).Layer + " parent=" + V(o, "FeatureId", tr));
                                        }
                                    try { var ex = sv.GeometricExtents; W("       EXT " + ex.MinPoint + " - " + ex.MaxPoint + " loc=" + sv.Location); } catch { }
                                }
                                else
                                {
                                    try { var ex = sv.GeometricExtents; W("     SV " + sv.Name + " loc=" + sv.Location + " ext=" + ex.MinPoint + " - " + ex.MaxPoint); } catch { }
                                }
                            }
                            first = false;
                        }
                        for (int k = 0; k < g.SectionViewGroups.Count; k++)
                        {
                            var grp = g.SectionViewGroups[k];
                            W("  GROUP " + grp.Name + " plot=" + N(tr, grp.PlotStyleId) + " individual=" + grp.IsIndividual + " layout=" + grp.LayoutName + " tpl=" + grp.TemplateFilePath);
                        }
                    }
                }
                tr.Abort();
            }
        }
        catch (System.Exception e) { W("FATAL " + e); }
        Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\nXSDETAIL done\n");
    }
}

