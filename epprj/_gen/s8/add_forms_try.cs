using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Specialized;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Add master-data forms (listed in s7/forms.txt, one file name per line) to ZB_Y011_term.elk.
public class AddFormsTry
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower()) prj = p;
            if (prj == null) throw new Exception("copy project not open");
            StringCollection files = new StringCollection();
            foreach (string l in File.ReadAllLines(@"D:\work\epprj\_gen\s8\forms.txt")) {
                string f = l.Trim(); if (f.Length==0) continue;
                string full = Path.IsPathRooted(f) ? f : Path.Combine(@"D:\Users\Public\EPLAN\Data\Forms\Company name", f);
                if (!File.Exists(full)) { log.Append("MISSING "+f+"; "); fail++; continue; }
                files.Add(f);                       // absolute path = form file outside the master data folder
            }
            object md = Activator.CreateInstance(T("Eplan.EplApi.HEServices.Masterdata"));
            MethodInfo add = null;
            foreach (MethodInfo mi in md.GetType().GetMethods()) if (mi.Name=="AddToProjectEx" && mi.GetParameters()[0].ParameterType.Name=="Project") add = mi;
            Hashtable res = (Hashtable)add.Invoke(md, new object[]{prj, files});
            if (res != null) foreach (DictionaryEntry e in res) log.Append(e.Key+" => "+e.Value+"; ");
            log.Append("added "+files.Count);
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
