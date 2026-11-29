using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using Eplan.EplApi.Scripting;
// Read-only: every function of the target project -> funcstat_out.tsv: name, placed, template, coveredTemplate, main, category, page
public class FuncStat
{
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0 && q.CanRead && q.GetGetMethod()!=null) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return ""; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; StringBuilder o = new StringBuilder(); string err=""; int n=0;
        IDisposable ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
        try {
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gf = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetFunctions" && mi.GetParameters().Length==1) gf=mi;
            foreach (object f in (IEnumerable)gf.Invoke(finder,new object[]{null})) {
                string pg=""; try { object p=Get(f,"Page"); if (p!=null) pg=S(p,"Name"); } catch {}
                string id=""; try { id=f.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(f,null).ToString(); } catch {}
                o.Append(id+"\t"+S(f,"Name")+"\t"+S(f,"IsPlaced")+"\t"+S(f,"IsTemplate")+"\t"+S(f,"IsCoveredTemplate")+"\t"+S(f,"IsMainFunction")+"\t"+S(f,"Category")+"\t"+pg+"\n"); n++;
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\funcstat_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+err.Replace("\\","/").Replace("\"","'")+"\"}", new UTF8Encoding(false));
    }
}
