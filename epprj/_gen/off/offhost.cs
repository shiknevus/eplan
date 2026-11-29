// EPLAN 2024 offline host: EplApplication.Init without GUI, then processes command files from a queue.
// Queue: D:\work\epprj\_gen\off\queue\*.cmd  (one command per line, '|' separated). Result: same name .res, then .cmd renamed .done
//   open|<elk>[|ro|std]        ProjectManager.OpenProject (exclusive / read-only / standard)
//   script|<cs>|<class>|<res>  compile s8-style script ({{RESULT_PATH}}, [Start] stripped), invoke Run()
//   action|<command line>      CommandLineInterpreter.Execute
//   reports|<elk>              Reports.GenerateProject
//   pdf|<elk>|<out.pdf>|<scheme>  Export.PdfProject
//   close|<elk>                Project.Close (writes the project)
//   quit
using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Threading;
using System.CodeDom.Compiler;
using System.Runtime.CompilerServices;
using Microsoft.CSharp;

public static class OffHost
{
    public const string PBIN = @"D:\Program Files\EPLAN\Platform\2024.0.3\Bin";
    public const string EBIN = @"D:\Program Files\EPLAN\Electric P8\2024.0.3\Bin";
    public const string Q = @"D:\work\epprj\_gen\off\queue";
    public static string LOG = @"D:\work\epprj\_gen\off\host.log";

    public static void Log(string s)
    {
        string l = DateTime.Now.ToString("HH:mm:ss") + " " + s;
        Console.WriteLine(l);
        try { File.AppendAllText(LOG, l + "\r\n", Encoding.UTF8); } catch { }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate (object s, ResolveEventArgs e)
        {
            string n = new AssemblyName(e.Name).Name;
            foreach (string d in new string[] { PBIN, EBIN })
            {
                string p = Path.Combine(d, n + ".dll");
                if (File.Exists(p)) return Assembly.LoadFrom(p);
            }
            return null;
        };
        Environment.SetEnvironmentVariable("PATH", PBIN + ";" + EBIN + ";" + Environment.GetEnvironmentVariable("PATH"));
        try { return Stage1(args); }
        catch (Exception ex) { Log("FATAL " + ex); return 2; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Stage1(string[] args)
    {
        var r = new Eplan.EplApi.Starter.AssemblyResolver();
        r.SetEplanBinPath(EBIN);
        r.PinToEplan();
        Log("resolver pinned: " + r.GetEplanBinPath());
        return Stage2(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Stage2(string[] args)
    {
        var app = new Eplan.EplApi.System.EplApplication();
        app.EplanBinFolder = EBIN;
        DateTime t0 = DateTime.Now;
        app.Init("", false, false);
        Log("EPLAN offline initialised in " + (DateTime.Now - t0).TotalSeconds.ToString("0") + " s");
        int idleMin = args.Length > 0 ? int.Parse(args[0]) : 30;
        DateTime last = DateTime.Now;
        bool quit = false;
        while (!quit)
        {
            string[] cmds = Directory.GetFiles(Q, "*.cmd");
            Array.Sort(cmds);
            if (cmds.Length == 0)
            {
                if ((DateTime.Now - last).TotalMinutes > idleMin) { Log("idle exit"); break; }
                Thread.Sleep(500); continue;
            }
            foreach (string c in cmds)
            {
                StringBuilder res = new StringBuilder();
                foreach (string raw in File.ReadAllLines(c, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    Log(">> " + line); DateTime t1 = DateTime.Now;
                    string outp;
                    try { outp = Exec(line, ref quit); }
                    catch (Exception ex) { Exception x = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex; outp = "ERROR " + x.GetType().Name + ": " + x.Message; }
                    string msg = line + "  =>  " + outp + "  (" + (DateTime.Now - t1).TotalSeconds.ToString("0.0") + " s)";
                    Log(msg); res.AppendLine(msg);
                    if (quit) break;
                }
                File.WriteAllText(Path.ChangeExtension(c, ".res"), res.ToString(), Encoding.UTF8);
                string done = Path.ChangeExtension(c, ".done");
                if (File.Exists(done)) File.Delete(done);
                File.Move(c, done);
                last = DateTime.Now;
                if (quit) break;
            }
        }
        try
        {
            var pm = new Eplan.EplApi.DataModel.ProjectManager();
            using (new Eplan.EplApi.DataModel.LockingStep())
                foreach (var p in pm.OpenProjects) { Log("closing " + p.ProjectLinkFilePath); p.Close(); }
        }
        catch (Exception ex) { Log("close on exit: " + ex.Message); }
        app.Exit();
        Log("exit");
        return 0;
    }

    static Eplan.EplApi.DataModel.Project Find(string elk)
    {
        var pm = new Eplan.EplApi.DataModel.ProjectManager();
        using (new Eplan.EplApi.DataModel.LockingStep())   // reading OpenProjects offline needs a LockingStep too
            foreach (var p in pm.OpenProjects)
                if (string.Equals(p.ProjectLinkFilePath, elk, StringComparison.OrdinalIgnoreCase)) return p;
        throw new Exception("project not open: " + elk);
    }

    static string Exec(string line, ref bool quit)
    {
        string[] a = line.Split('|');
        switch (a[0])
        {
            case "quit": quit = true; return "bye";
            case "ping": return "pong";
            case "open":
                {
                    var pm = new Eplan.EplApi.DataModel.ProjectManager();
                    using (new Eplan.EplApi.DataModel.LockingStep())
                        foreach (var p in pm.OpenProjects)
                            if (string.Equals(p.ProjectLinkFilePath, a[1], StringComparison.OrdinalIgnoreCase)) return "already open";
                    // optional 3rd field: ro = read-only (works while the GUI has the project open), std = standard
                    var mode = Eplan.EplApi.DataModel.ProjectManager.OpenMode.Exclusive;
                    if (a.Length > 2 && a[2] == "ro") mode = Eplan.EplApi.DataModel.ProjectManager.OpenMode.ReadOnly;
                    if (a.Length > 2 && a[2] == "std") mode = Eplan.EplApi.DataModel.ProjectManager.OpenMode.Standard;
                    Eplan.EplApi.DataModel.Project prj;
                    using (new Eplan.EplApi.DataModel.LockingStep()) prj = pm.OpenProject(a[1], mode);
                    return "opened(" + mode + ") " + prj.ProjectName + " pages=" + prj.Pages.Length;
                }
            case "close": { var p = Find(a[1]); using (new Eplan.EplApi.DataModel.LockingStep()) p.Close(); return "closed"; }
            case "reports":
                {
                    var p = Find(a[1]);
                    using (new Eplan.EplApi.DataModel.LockingStep())
                        new Eplan.EplApi.HEServices.Reports().GenerateProject(p);
                    return "reports updated";
                }
            case "pdf":
                {
                    var p = Find(a[1]);
                    string scheme = a.Length > 3 ? a[3] : "";
                    new Eplan.EplApi.HEServices.Export().PdfProject(p, scheme, a[2], Eplan.EplApi.HEServices.Export.DegreeOfColor.Color, false, "", false);
                    return File.Exists(a[2]) ? "pdf " + new FileInfo(a[2]).Length + " bytes" : "pdf call returned (file not at given path)";
                }
            case "action":
                {
                    var cli = new Eplan.EplApi.ApplicationFramework.CommandLineInterpreter();
                    bool ok = cli.Execute(a[1]);
                    return "action returned " + ok;
                }
            case "script": return RunScript(a[1], a[2], a[3]);
        }
        return "unknown command";
    }

    static string RunScript(string cs, string cls, string rp)
    {
        string src = File.ReadAllText(cs, Encoding.UTF8)
            .Replace("{{RESULT_PATH}}", rp)
            .Replace("using Eplan.EplApi.Scripting;", "")
            .Replace("[Start]", "");
        var cp = new CompilerParameters();
        cp.GenerateInMemory = true;
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try { if (!asm.IsDynamic && asm.Location.Length > 0) cp.ReferencedAssemblies.Add(asm.Location); } catch { }
        }
        var r = new CSharpCodeProvider().CompileAssemblyFromSource(cp, src);
        if (r.Errors.HasErrors)
        {
            var sb = new StringBuilder();
            foreach (CompilerError e in r.Errors) if (!e.IsWarning) sb.Append(e.Line + ":" + e.ErrorText + "; ");
            return "COMPILE " + sb;
        }
        Type t = r.CompiledAssembly.GetType(cls);
        if (File.Exists(rp)) File.Delete(rp);
        t.GetMethod("Run").Invoke(Activator.CreateInstance(t), null);
        string head = File.Exists(rp) ? File.ReadAllText(rp, Encoding.UTF8) : "(no result file)";
        if (head.Length > 400) head = head.Substring(0, 400) + "...";
        return "ran " + cls + ": " + head.Replace("\r", " ").Replace("\n", " ");
    }
}
