using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using Eplan.EplApi.Scripting;

// Read-only: terminals with jumper settings (JUMPERBAR, JUMPER_EXTERN[1], JUMPER_INTERN[1]) -> path in s8/tjump_outname.txt
public class TJump
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string PV(object props, string name, int idx){
        try {
            object pv=null;
            foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==name && r.GetIndexParameters().Length==(idx>0?1:0)) { pv = idx>0 ? r.GetValue(props,new object[]{idx}) : r.GetValue(props,null); break; }
            if (pv==null) return "";
            try { if ((bool)Get(pv,"IsEmpty")) return ""; } catch {}
            return pv.ToString();
        } catch { return "?"; }
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        const string S8 = @"D:\work\epprj\_gen\s8\";
        string outPath = File.ReadAllText(S8+"tjump_outname.txt").Trim();
        StringBuilder o = new StringBuilder(); string err=""; int n=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gt = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetTerminals" && mi.GetParameters().Length==1) gt=mi;
            foreach (object t in (IEnumerable)gt.Invoke(finder,new object[]{null})) {
                object pl = Get(t,"Properties");
                string jb=PV(pl,"FUNC_TERMINAL_JUMPERBAR",0), je=PV(pl,"FUNC_TERMINAL_JUMPER_EXTERN",1), ji=PV(pl,"FUNC_TERMINAL_JUMPER_INTERN",1);
                o.Append(Esc(Get(t,"Name").ToString())+"\t"+Get(t,"IsMainTerminal")+"\t"+jb+"\t"+je+"\t"+ji+"\n"); n++;
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(outPath, o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
