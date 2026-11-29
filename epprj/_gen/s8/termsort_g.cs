using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Set FUNC_TERMINALSORTCODE = numeric terminal designation for every terminal of the target project
// (mode file s8/termsort_mode.txt: DRY = only report, RUN = write). Strip filter regex in s8/termsort_filter.txt.
public class TermSortG
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object Call(object o,string m,params object[] args){
        foreach (MethodInfo mi in o.GetType().GetMethods()){
            if (mi.Name!=m) continue; ParameterInfo[] ps=mi.GetParameters(); if(ps.Length!=args.Length) continue;
            bool okk=true; for(int i=0;i<ps.Length;i++){ if(args[i]!=null && !ps[i].ParameterType.IsAssignableFrom(args[i].GetType())){okk=false;break;} }
            if(okk) return mi.Invoke(o,args);
        }
        throw new Exception("no method "+m);
    }
    static object PV(object o,string name){
        foreach (PropertyInfo q in o.GetType().GetProperties()) {
            if (q.Name!="Properties" || q.GetIndexParameters().Length!=0) continue;
            object props=q.GetValue(o,null); if (props==null) continue;
            foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==name && r.GetIndexParameters().Length==0) return r.GetValue(props,null);
        }
        throw new Exception("no "+name);
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int changed=0, same=0, fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            bool run = File.ReadAllText(@"D:\work\epprj\_gen\s8\termsort_mode.txt").Trim()=="RUN";
            System.Text.RegularExpressions.Regex flt = new System.Text.RegularExpressions.Regex(File.ReadAllText(@"D:\work\epprj\_gen\s8\termsort_filter.txt").Trim());
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            log.Append(run?"RUN ":"DRY ");
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gt = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetTerminals" && mi.GetParameters().Length==1) gt=mi;
            Dictionary<string,string> ren = new Dictionary<string,string>();
            if (File.Exists(@"D:\work\epprj\_gen\s8\term_rename.txt"))
                foreach (string l in File.ReadAllLines(@"D:\work\epprj\_gen\s8\term_rename.txt")) { string[] kv=l.Trim().Split('|'); if (kv.Length==2) ren[kv[0]]=kv[1]; }
            List<object> all = new List<object>();
            foreach (object t in (IEnumerable)gt.Invoke(finder,new object[]{null})) all.Add(t);
            foreach (object t in all) {
                string n0 = Get(t,"Name").ToString();
                if (ren.ContainsKey(n0)) { log.Append("REN "+n0+"->"+ren[n0]+"; "); if (run) { Call(t,"LockObject"); foreach(PropertyInfo q in t.GetType().GetProperties()) if(q.Name=="Name" && q.CanWrite && q.GetIndexParameters().Length==0){ q.SetValue(t,ren[n0],null); break; } } }
            }
            foreach (object t in all) {
                string n = Get(t,"Name").ToString();
                if (!flt.IsMatch(n)) continue;
                int c = n.LastIndexOf(':'); int num;
                if (c<0 || !int.TryParse(n.Substring(c+1), out num)) continue;
                try {
                    object pv = PV(t,"FUNC_TERMINALSORTCODE_GRAPHIC");
                    string cur = ""; try { cur = ((bool)Get(pv,"IsEmpty")) ? "" : pv.ToString(); } catch {}
                    if (cur == num.ToString()) { same++; continue; }
                    if (changed < 40) log.Append(n+" "+cur+"->"+num+"; ");
                    if (run) { Call(t,"LockObject"); Call(pv,"Set",num); }
                    changed++;
                } catch (Exception ex) { fail++; if (fail<10) log.Append("FAIL "+n+": "+(ex.InnerException??ex).Message+"; "); }
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"changed\":"+changed+",\"same\":"+same+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
