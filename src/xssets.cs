using System;
using System.IO;
using System.Linq;
using System.Collections;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;

public class SetsCmd
{
    static string OUT = Environment.GetEnvironmentVariable("XS_OUT") ?? Path.Combine(Path.GetTempPath(), "xs_sets.txt");
    static void W(string s) { File.AppendAllText(OUT, s + "\r\n"); }
    static string N(Transaction tr, ObjectId id)
    {
        if (id.IsNull) return "<null>";
        try { var o = tr.GetObject(id, OpenMode.ForRead); try { return (string)((dynamic)o).Name; } catch { return o.GetType().Name; } } catch (System.Exception e) { return "<err " + e.Message + ">"; }
    }
    static string Dump(object o, Transaction tr)
    {
        return string.Join("; ", o.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0 && p.Name != "UnmanagedObject").Select(p =>
        {
            try { var v = p.GetValue(o); return p.Name + "=" + (v is ObjectId id ? N(tr, id) : v?.ToString()); } catch { return p.Name + "=?"; }
        }));
    }

    [CommandMethod("XSSETS")]
    public void Run()
    {
        if (File.Exists(OUT)) File.Delete(OUT);
        var db = Application.DocumentManager.MdiActiveDocument.Database;
        try
        {
            var civ = CivilDocument.GetCivilDocument(db);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in civ.Styles.SectionViewBandSetStyles)
                {
                    var st = (SectionViewBandSetStyle)tr.GetObject(id, OpenMode.ForRead);
                    W("BANDSET " + st.Name);
                    foreach (var kind in new[] { "Top", "Bottom" })
                    {
                        var m = st.GetType().GetMethod("Get" + kind + "BandSetItems");
                        if (m == null) { W("  no method " + kind); continue; }
                        foreach (var it in (IEnumerable)m.Invoke(st, null)) W("  " + kind + ": " + Dump(it, tr));
                    }
                }
                foreach (ObjectId id in civ.Styles.LabelSetStyles.SectionLabelSetStyles)
                {
                    var st = tr.GetObject(id, OpenMode.ForRead);
                    W("LABELSET " + N(tr, id));
                    if (st is IEnumerable en) foreach (var it in en) W("  item: " + Dump(it, tr));
                    else W("  (not enumerable) " + string.Join(",", st.GetType().GetMethods().Where(mm => mm.DeclaringType == st.GetType()).Select(mm => mm.Name)));
                }
                tr.Abort();
            }
        }
        catch (System.Exception e) { W("FATAL " + e); }
    }
}

