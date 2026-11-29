using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Eplan.EplApi.Scripting;

// Assign PXC.3031212 (ST 2,5) to every MAIN terminal of the real X/XT strips
// in ZB_Y011_term.elk (the copy). Mode from s7/term_mode.txt: DRY or RUN.
public class TermSt25
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," "); }
    static Dictionary<string,Type> tc = new Dictionary<string,Type>();
    static Type T(string n){ Type t; if (tc.TryGetValue(n,out t)) return t; foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ t=a.GetType(n,false); if(t!=null){tc[n]=t;return t;} } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object Call(object o,string m,params object[] args){
        foreach (MethodInfo mi in o.GetType().GetMethods()){
            if (mi.Name!=m) continue; ParameterInfo[] ps=mi.GetParameters(); if(ps.Length!=args.Length) continue;
            bool okk=true; for(int i=0;i<ps.Length;i++){ if(args[i]!=null && !ps[i].ParameterType.IsAssignableFrom(args[i].GetType())){okk=false;break;} }
            if(okk) return mi.Invoke(o,args);
        }
        throw new Exception("no method "+m+"/"+args.Length+" on "+o.GetType().Name);
    }
    const string PN = "PXC.3031212", VAR = "1";
    static readonly Regex StripOk = new Regex(@"-XT?\d+$");

    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder();
        int ok=0, skip=0, fail=0, replaced=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string mode = File.ReadAllText(@"D:\work\epprj\_gen\s7\term_mode.txt").Trim();
            bool run = mode.StartsWith("RUN");
            bool replace = mode.EndsWith("REPLACE");
            Dictionary<string,int> existing = new Dictionary<string,int>();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith(@"try_term\zb_y011_term.elk")) prj = p;
            if (prj == null) throw new Exception("copy project not open");
            log.Append("mode="+mode+" prj="+Get(prj,"ProjectLinkFilePath")+"; ");
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gt = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetTerminals" && mi.GetParameters().Length==1) gt=mi;
            Dictionary<string,int> perStrip = new Dictionary<string,int>();
            List<string> excluded = new List<string>();
            foreach (object t in (IEnumerable)gt.Invoke(finder,new object[]{null}))
            {
                string name = "";
                try {
                    name = Get(t,"Name").ToString();
                    if (!(bool)Get(t,"IsMainTerminal")) continue;
                    int c = name.LastIndexOf(':');
                    string strip = c>0 ? name.Substring(0,c) : name;
                    if (!StripOk.IsMatch(strip) || strip.Contains("?")) { if(!excluded.Contains(strip)) excluded.Add(strip); continue; }
                    bool has = false; bool isSt = false;
                    foreach (object ar in (IEnumerable)Get(t,"ArticleReferences")) {
                        has = true;
                        string pn = Get(ar,"PartNr").ToString();
                        if (pn == PN) isSt = true;
                        string k = "PN:"+pn+"@"+strip; int m; existing.TryGetValue(k,out m); existing[k]=m+1;
                    }
                    if (isSt) { skip++; continue; }
                    if (has && replace) {
                        if (run) {
                            Call(t,"LockObject");
                            List<object> refs = new List<object>();
                            foreach (object ar in (IEnumerable)Get(t,"ArticleReferences")) refs.Add(ar);
                            foreach (object ar in refs) Call(t,"RemoveArticleReference",ar);
                        }
                        replaced++;
                    } else if (has) { skip++; continue; }
                    int n; perStrip.TryGetValue(strip,out n); perStrip[strip]=n+1;
                    if (run) {
                        Call(t,"LockObject");
                        Call(t,"AddArticleReference",PN,VAR,(uint)1);
                    }
                    ok++;
                } catch (Exception ex) { fail++; log.Append("FAIL "+name+": "+(ex.InnerException??ex).Message+"; "); }
            }
            if (run) {
                // make sure the project carries the master data of the part (graphic macro etc.)
                try {
                    object art = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Article"));
                    try { Call(art,"Create",prj,PN,VAR); } catch (Exception ex) { log.Append("Article.Create: "+(ex.InnerException??ex).Message+"; "); }
                    object r = Call(art,"LoadFromMasterdata");
                    log.Append("LoadFromMasterdata="+r+"; ");
                } catch (Exception ex) { log.Append("ARTICLE "+(ex.InnerException??ex).Message+"; "); }
            }
            foreach (KeyValuePair<string,int> kv in perStrip) log.Append(kv.Key+"="+kv.Value+" ");
            log.Append("; replaced="+replaced+"; existing: ");
            foreach (KeyValuePair<string,int> kv in existing) log.Append(kv.Key+"="+kv.Value+" ");
            log.Append("; excluded: "+string.Join(",",excluded.ToArray()));
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"skip\":"+skip+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
