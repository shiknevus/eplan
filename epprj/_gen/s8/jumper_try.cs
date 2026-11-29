using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Saddle-jumper test on ZB_Y011_term.elk (copy). Ops in s7/jumper_ops.txt:
//   J|<full terminal name e.g. +B02-X3:1>|<jumperbar int>|<crest extern or empty>
//   READ|<name substring>     (log jumper props of matching terminals)
public class JumperTry
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object GetIdx(object o,string p,int i){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==1) return q.GetValue(o,new object[]{i}); throw new Exception("no idx prop "+p); }
    static object Props(object f){ foreach (PropertyInfo q in f.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0 && q.PropertyType.Name=="FunctionPropertyList") return q.GetValue(f,null); foreach (PropertyInfo q in f.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0) return q.GetValue(f,null); throw new Exception("no Properties"); }
    static object Call(object o,string m,params object[] args){
        foreach (MethodInfo mi in o.GetType().GetMethods()){
            if (mi.Name!=m) continue; ParameterInfo[] ps=mi.GetParameters(); if(ps.Length!=args.Length) continue;
            bool okk=true; for(int i=0;i<ps.Length;i++){ if(args[i]!=null && !ps[i].ParameterType.IsAssignableFrom(args[i].GetType())){okk=false;break;} }
            if(okk) return mi.Invoke(o,args);
        }
        throw new Exception("no method "+m+"/"+args.Length+" on "+o.GetType().Name);
    }
    static string Val(object pv){ try { if ((bool)Get(pv,"IsEmpty")) return "-"; return pv.ToString(); } catch (Exception ex){ return "!"+(ex.InnerException??ex).Message; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int ok=0, fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower()) prj = p;
            if (prj == null) throw new Exception("copy project not open");
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gt = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetTerminals" && mi.GetParameters().Length==1) gt=mi;
            Dictionary<string,object> byName = new Dictionary<string,object>();
            foreach (object t in (IEnumerable)gt.Invoke(finder,new object[]{null})) {
                if (!(bool)Get(t,"IsMainTerminal")) continue;
                string n = Get(t,"Name").ToString();
                if (!byName.ContainsKey(n)) byName[n]=t;
            }
            foreach (string raw in File.ReadAllLines(@"D:\work\epprj\_gen\s8\jumper_ops.txt", Encoding.UTF8)) {
                if (raw.Trim().Length==0 || raw.StartsWith("#")) continue;
                string[] a = raw.Split('|');
                try {
                    if (a[0]=="READ") {
                        foreach (KeyValuePair<string,object> kv in byName) {
                            if (!kv.Key.Contains(a[1])) continue;
                            object pl = Props(kv.Value);
                            log.Append(kv.Key+" bar="+Val(Get(pl,"FUNC_TERMINAL_JUMPERBAR"))+" ext="+Val(GetIdx(pl,"FUNC_TERMINAL_JUMPER_EXTERN",1))+" int="+Val(GetIdx(pl,"FUNC_TERMINAL_JUMPER_INTERN",1))+"; ");
                        }
                        continue;
                    }
                    if (a[0]=="J") {
                        object t; if (!byName.TryGetValue(a[1], out t)) throw new Exception("terminal not found");
                        Call(t,"LockObject");
                        object pl = Props(t);
                        Call(Get(pl,"FUNC_TERMINAL_JUMPERBAR"),"Set",int.Parse(a[2]));
                        object ext = GetIdx(pl,"FUNC_TERMINAL_JUMPER_EXTERN",1);
                        if (a.Length>3 && a[3].Length>0) Call(ext,"Set",a[3]);
                        else { try { Call(ext,"Set",""); } catch {} }
                        ok++;
                    }
                } catch (Exception ex) { fail++; log.Append("FAIL "+raw+": "+(ex.InnerException??ex).Message+"; "); }
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
