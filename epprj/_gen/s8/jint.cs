using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// RUN mode (s8/jint_mode.txt): clear FUNC_TERMINAL_JUMPER_INTERN[1] on all terminals whose name matches s8/t5_filter.txt regex, log jumper props per terminal object
public class JIntClear
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object Props(object o){ foreach (PropertyInfo q in o.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0) { object v=q.GetValue(o,null); if (v!=null) return v; } throw new Exception("no Properties"); }
    static object PIdx(object pl,string n,int i){ try { foreach (PropertyInfo r in pl.GetType().GetProperties()) if (r.Name==n && r.GetIndexParameters().Length==1) return r.GetValue(pl,new object[]{i}); } catch {} return null; }
    static object P0(object pl,string n){ foreach (PropertyInfo r in pl.GetType().GetProperties()) if (r.Name==n && r.GetIndexParameters().Length==0) return r.GetValue(pl,null); return null; }
    static string V(object pv){ try { if (pv==null) return "?"; if ((bool)Get(pv,"IsEmpty")) return "-"; return pv.ToString(); } catch { return "!"; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder o = new StringBuilder(); string err="";
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            System.Text.RegularExpressions.Regex flt = new System.Text.RegularExpressions.Regex(File.ReadAllText(@"D:\work\epprj\_gen\s8\t5_filter.txt").Trim());
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            bool run = File.ReadAllText(@"D:\work\epprj\_gen\s8\jint_mode.txt").Trim()=="RUN";
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gt = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetTerminals" && mi.GetParameters().Length==1) gt=mi;
            foreach (object t in (IEnumerable)gt.Invoke(finder,new object[]{null})) {
                string n = Get(t,"Name").ToString();
                if (!flt.IsMatch(n)) continue;
                string id=""; try { id=t.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(t,null).ToString(); } catch {}
                string pg=""; try { pg=Get(Get(t,"Page"),"Name").ToString(); } catch { pg="-"; }
                object pl = Props(t);
                StringBuilder s = new StringBuilder();
                s.Append(id+"\t"+n+"\t"+pg+"\tmain="+Get(t,"IsMainTerminal"));
                s.Append("\tbar="+V(P0(pl,"FUNC_TERMINAL_JUMPERBAR")));
                for (int i=1;i<=4;i++) s.Append("\tbar"+i+"="+V(PIdx(pl,"FUNC_TERMINAL_JUMPERBAR",i)));
                for (int i=1;i<=4;i++) s.Append("\text"+i+"="+V(PIdx(pl,"FUNC_TERMINAL_JUMPER_EXTERN",i)));
                for (int i=1;i<=4;i++) s.Append("\tint"+i+"="+V(PIdx(pl,"FUNC_TERMINAL_JUMPER_INTERN",i)));
                s.Append("\tsort="+V(P0(pl,"FUNC_TERMINALSORTCODE")));
                object ji=PIdx(pl,"FUNC_TERMINAL_JUMPER_INTERN",1);
                if (run && ji!=null && V(ji)!="-") { t.GetType().GetMethod("LockObject",Type.EmptyTypes).Invoke(t,null); ji.GetType().GetMethod("Set",new Type[]{typeof(string)}).Invoke(ji,new object[]{""}); s.Append("\tCLEARED now="+V(PIdx(pl,"FUNC_TERMINAL_JUMPER_INTERN",1))); }
                o.Append(s.ToString()+"\n");
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\jint_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
