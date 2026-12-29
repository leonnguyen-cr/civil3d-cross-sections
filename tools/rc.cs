using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

// Small compiler host: rc.exe <src.cs> <out.dll> <ref1;ref2;...>
// Runs under the .NET 8 runtime and drives the Roslyn shipped with AutoCAD.
class RC
{
    static object Call(Type t, object inst, string name, Func<ParameterInfo[], bool> pick, params object[] first)
    {
        var flags = BindingFlags.Public | (inst == null ? BindingFlags.Static : BindingFlags.Instance);
        var ms = t.GetMethods(flags).Where(m => m.Name == name && pick(m.GetParameters())).ToList();
        if (ms.Count == 0) throw new Exception("no method " + t.Name + "." + name);
        var mi = ms.OrderBy(m => m.GetParameters().Length).First();
        return mi.Invoke(inst, Fill(mi.GetParameters(), first));
    }
    static object[] Fill(ParameterInfo[] ps, object[] first)
    {
        var args = new object[ps.Length];
        for (int i = 0; i < ps.Length; i++)
        {
            if (i < first.Length) args[i] = first[i];
            else if (ps[i].HasDefaultValue && ps[i].DefaultValue != null) args[i] = ps[i].DefaultValue;
            else if (ps[i].ParameterType.IsValueType) args[i] = Activator.CreateInstance(ps[i].ParameterType);
            else args[i] = null;
        }
        return args;
    }

    static int Main(string[] a)
    {
        string acad = Environment.GetEnvironmentVariable("RC_ACAD") ?? @"C:\Program Files\Autodesk\AutoCAD 2025";
        var ca = Assembly.LoadFrom(Path.Combine(acad, "Microsoft.CodeAnalysis.dll"));
        var cs = Assembly.LoadFrom(Path.Combine(acad, "Microsoft.CodeAnalysis.CSharp.dll"));
        Type tTree = cs.GetType("Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree");
        Type tSyntaxTree = ca.GetType("Microsoft.CodeAnalysis.SyntaxTree");
        Type tMetaRef = ca.GetType("Microsoft.CodeAnalysis.MetadataReference");
        Type tPortable = ca.GetType("Microsoft.CodeAnalysis.PortableExecutableReference");
        Type tOutKind = ca.GetType("Microsoft.CodeAnalysis.OutputKind");
        Type tPlatform = ca.GetType("Microsoft.CodeAnalysis.Platform");
        Type tOpts = cs.GetType("Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions");
        Type tComp = cs.GetType("Microsoft.CodeAnalysis.CSharp.CSharpCompilation");
        Type tCompBase = ca.GetType("Microsoft.CodeAnalysis.Compilation");

        string src = File.ReadAllText(a[0]);
        object tree = Call(tTree, null, "ParseText", p => p.Length > 0 && p[0].ParameterType == typeof(string), src);
        var trees = Array.CreateInstance(tSyntaxTree, 1); trees.SetValue(tree, 0);

        var paths = new List<string>();
        foreach (var r in a[2].Split(';'))
        {
            if (r.Length == 0) continue;
            if (Directory.Exists(r)) paths.AddRange(Directory.GetFiles(r, "*.dll"));
            else paths.Add(r);
        }
        var refs = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            try { AssemblyName.GetAssemblyName(p); } catch { continue; }
            if (!seen.Add(Path.GetFileName(p))) continue;
            refs.Add(Call(tMetaRef, null, "CreateFromFile", q => q.Length > 0 && q[0].ParameterType == typeof(string), p));
        }
        var refArr = Array.CreateInstance(tMetaRef, refs.Count);
        for (int i = 0; i < refs.Count; i++) refArr.SetValue(refs[i], i);

        var ctor = tOpts.GetConstructors().Where(c => c.GetParameters().Length > 0 && c.GetParameters()[0].ParameterType == tOutKind)
            .OrderByDescending(c => c.GetParameters().Length).First();
        object opts = ctor.Invoke(Fill(ctor.GetParameters(), new object[] { Enum.Parse(tOutKind, "DynamicallyLinkedLibrary") }));
        opts = Call(tOpts, opts, "WithPlatform", p => p.Length == 1, Enum.Parse(tPlatform, "X64"));
        opts = Call(tOpts, opts, "WithAllowUnsafe", p => p.Length == 1, true);

        object comp = Call(tComp, null, "Create", p => p.Length == 4, Path.GetFileNameWithoutExtension(a[1]), trees, refArr, opts);
        using (var fs = new FileStream(a[1], FileMode.Create))
        {
            object res = Call(tCompBase, comp, "Emit", p => p.Length > 0 && p[0].ParameterType == typeof(Stream), fs);
            bool ok = (bool)res.GetType().GetProperty("Success").GetValue(res);
            var diags = (System.Collections.IEnumerable)res.GetType().GetProperty("Diagnostics").GetValue(res);
            int n = 0;
            foreach (var d in diags)
            {
                string s = d.ToString();
                if (s.Contains("error") || n < 0) Console.WriteLine(s);
                n++;
            }
            Console.WriteLine(ok ? "BUILD OK" : "BUILD FAILED");
            return ok ? 0 : 1;
        }
    }
}

