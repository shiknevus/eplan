using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using Eplan.EplApi.Scripting;

// Read-only: page list of the target project (s7/target.txt) -> path in s8/pglist_outname.txt (default s8/pglist_out.tsv)
// name, PageType, description (PAGE_NOMINATIOMN)
public class PgList
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return "?"; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        const string S8 = @"D:\work\epprj\_gen\s8\";
        string outPath = File.Exists(S8+"pglist_outname.txt") ? File.ReadAllText(S8+"pglist_outname.txt").Trim() : S8+"pglist_out.tsv";
        StringBuilder o = new StringBuilder(); string err=""; int n=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            foreach (object pg in (Array)Get(prj,"Pages")) {
                string desc="";
                try { object props=Get(pg,"Properties"); object pv=Get(props,"PAGE_NOMINATIOMN"); if (!(bool)Get(pv,"IsEmpty")) desc=pv.ToString(); } catch {}
                o.Append(S(pg,"Name")+"\t"+S(pg,"PageType")+"\t"+Esc(desc)+"\n"); n++;
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(outPath, o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
