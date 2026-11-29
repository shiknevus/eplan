using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// READ-ONLY probe: first 2 interruption points on =A01+B03/20 -> GraphicalConnections members
public class TermSt25
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string Dump(object o){
        StringBuilder sb=new StringBuilder(o.GetType().FullName+"{");
        foreach (PropertyInfo q in o.GetType().GetProperties()) {
            if (q.GetIndexParameters().Length!=0) continue;
            string v; try { object x=q.GetValue(o,null); v = x==null?"null":(x is Array? ((Array)x).Length+" items "+x.GetType().Name : x.ToString()); if (x!=null && q.PropertyType.Name=="PointD") v=Get(x,"X")+","+Get(x,"Y"); } catch (Exception ex) { v="!"+(ex.InnerException??ex).GetType().Name; }
            sb.Append(q.Name+"="+v+"; ");
        }
        return sb.Append("}").ToString();
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder();
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith(@"try_term\zb_y011_term.elk")) prj = p;
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gi = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetInterruptionPoints" && mi.GetParameters().Length==1) gi=mi;
            int k=0;
            foreach (object bp in (IEnumerable)gi.Invoke(finder,new object[]{null})) {
                object pg = Get(bp,"Page"); if (pg==null || Get(pg,"Name").ToString()!="=A01+B03/20") continue;
                log.Append("BP "+Get(bp,"Name")+" @"+Get(Get(bp,"Location"),"X")+","+Get(Get(bp,"Location"),"Y")+" :: ");
                foreach (object gc in (IEnumerable)Get(bp,"GraphicalConnections")) log.Append(Dump(gc)+" || ");
                foreach (object cp in (IEnumerable)Get(bp,"GraphicalConnectionPoints")) log.Append(" CP "+Dump(cp)+" || ");
                if (++k>=2) break;
            }
        } catch (Exception ex) { log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
