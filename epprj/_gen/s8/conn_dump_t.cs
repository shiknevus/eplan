using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Read-only: dump all Connections of the target project to s8/conn_out.tsv
// id, page, startFunc, startPin, endFunc, endPin, non-empty CONNECTION_* props (name=value;...)
public class ConnDumpT
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return "?"; } }
    static StreamWriter TR;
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
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gc = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetConnections" && mi.GetParameters().Length==1) gc=mi;
            if (gc==null) throw new Exception("no GetConnections");
            List<PropertyInfo> cps = null;
            foreach (object c in (IEnumerable)gc.Invoke(finder,new object[]{null})) {
                string id=""; try { id=c.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(c,null).ToString(); } catch {}
                string pg=""; try { pg=S(Get(c,"Page"),"Name"); } catch {}
                string sf="",sp="",ef="",ep="";
                try { object pin=Get(c,"StartPin"); if(pin!=null){ sp=S(pin,"Name"); try{ sf=S(Get(pin,"ParentFunction"),"Name"); }catch{} } } catch {}
                try { object pin=Get(c,"EndPin"); if(pin!=null){ ep=S(pin,"Name"); try{ ef=S(Get(pin,"ParentFunction"),"Name"); }catch{} } } catch {}
                object props=Get(c,"Properties");
                if (cps==null) { cps=new List<PropertyInfo>(); foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name.StartsWith("CONNECTION_") && r.GetIndexParameters().Length==0 && r.Name.IndexOf("ROUTE")<0 && r.Name.IndexOf("DBOBJECTID")<0) cps.Add(r); }
                StringBuilder pv=new StringBuilder(); if(TR==null) TR=new StreamWriter(@"D:\work\epprj\_gen\s8/trace.txt",false);
                foreach (PropertyInfo r in cps) {
                    TR.WriteLine(id+" "+r.Name); TR.Flush(); try { object v=r.GetValue(props,null); if (v==null) continue; if ((bool)Get(v,"IsEmpty")) continue; string s=v.ToString(); if (s.Length==0||s=="0") continue; pv.Append(r.Name.Substring(11)+"="+Esc(s)+";"); } catch {}
                }
                o.Append(id+"\t"+pg+"\t"+Esc(sf)+"\t"+Esc(sp)+"\t"+Esc(ef)+"\t"+Esc(ep)+"\t"+pv+"\n"); n++;
            }
        } catch (Exception ex) { log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\conn_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
