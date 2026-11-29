using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Read-only: for pages listed in s8/probe_pages.txt dump texts / function texts / part numbers to s8/probe_out.tsv
public class ProbeTxt
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object Props(object o){ object best=null; foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name=="Properties" && q.GetIndexParameters().Length==0){ if(best==null || q.PropertyType.Name.EndsWith("PropertyList")) { object v=q.GetValue(o,null); if (v!=null && (best==null || q.DeclaringType==o.GetType() || q.PropertyType.Name.Contains("Function"))) best=v; } } return best; }
    static string PV(object props,string name){
        if (props==null) return "";
        foreach(PropertyInfo r in props.GetType().GetProperties()) if(r.Name==name && r.GetIndexParameters().Length==0){
            try { object pv=r.GetValue(props,null); if(pv==null) return ""; if((bool)Get(pv,"IsEmpty")) return ""; return Esc(pv.ToString()); } catch(Exception e){ return "!"+e.Message; } }
        return "";
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); StringBuilder o = new StringBuilder(); int n=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            List<string> want = new List<string>(File.ReadAllLines(@"D:\work\epprj\_gen\s8\probe_pages.txt", Encoding.UTF8));
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gp = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
            foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})) {
                string pn = Get(pg,"Name").ToString();
                if (!want.Contains(pn)) continue;
                foreach (object pl in (IEnumerable)Get(pg,"AllPlacements")) {
                    string cls = pl.GetType().Name, id = "", txt = "", nm = "", extra = "";
                    try { id = Get(pl,"ToStringIdentifier").ToString(); } catch { try { id = pl.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(pl,null).ToString(); } catch {} }
                    string loc=""; try { object L=Get(pl,"Location"); loc=Get(L,"X")+","+Get(L,"Y"); } catch {}
                    if (cls=="Text" || cls=="PropertyPlacement") { try { txt = Esc(Get(pl,"Contents").ToString()); } catch {} if (txt=="") continue; }
                    else {
                        try { nm = Esc(Get(pl,"Name").ToString()); } catch { continue; }
                        object pr = Props(pl);
                        txt = PV(pr,"FUNC_TEXT");
                        extra = "tech="+PV(pr,"FUNC_TECHNICAL_CHARACTERISTIC")+" cmt="+PV(pr,"FUNC_COMMENT")+" desc="+PV(pr,"FUNC_SUPPLEMENTARYFIELD");
                        try { foreach (object ar in (IEnumerable)Get(pl,"ArticleReferences")) extra += " art="+Get(ar,"PartNr"); } catch {}
                        try { extra += " main="+Get(pl,"IsMainFunction"); } catch {}
                        try { extra += " mainT="+Get(pl,"IsMainTerminal"); } catch {}
                        if (txt=="" && extra.IndexOf("art=")<0 && nm=="") continue;
                    }
                    o.Append(pn+"\t"+id+"\t"+cls+"\t"+nm+"\t"+loc+"\t"+txt+"\t"+extra+"\n"); n++;
                }
            }
        } catch (Exception ex) { log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\probe_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
