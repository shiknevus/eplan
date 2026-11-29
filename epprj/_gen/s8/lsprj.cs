using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using Eplan.EplApi.Scripting;
public class LsPrj
{
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; StringBuilder o = new StringBuilder();
        IDisposable ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
        try {
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            foreach (object p in (IEnumerable)pm.GetType().GetProperty("OpenProjects").GetValue(pm,null))
                o.Append("[" + p.GetType().GetProperty("ProjectLinkFilePath").GetValue(p,null) + "] ");
        } catch (Exception ex) { o.Append("ERR " + ex.Message); }
        finally { ls.Dispose(); }
        File.WriteAllText(rp, "{}", new UTF8Encoding(false)); File.WriteAllText(@"D:\work\epprj\_gen\s8\lsprj_out.txt", o.ToString(), new UTF8Encoding(false));
    }
}
