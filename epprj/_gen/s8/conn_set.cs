using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Apply s8/wire_ops.txt (C|connId|number|colour|cross|info[|aclColour]) to connections of the target project (s7/target.txt).
// Sets CONNECTION_DESIGNATION, CONNECTION_WIRENUMBER (colour), CONNECTION_WIRECROSSSECTION, CONNECTION_ACL_COLOR (line colour).
public class ConnSet
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object PV(object pl,string n){ foreach (PropertyInfo r in pl.GetType().GetProperties()) if (r.Name==n && r.GetIndexParameters().Length==0) return r.GetValue(pl,null); throw new Exception("no "+n); }
    static bool Empty(object pv){ try { return (bool)Get(pv,"IsEmpty") || pv.ToString().Length==0; } catch { return true; } }
    static void SetS(object pv,string v){ pv.GetType().GetMethod("Set",new Type[]{typeof(string)}).Invoke(pv,new object[]{v}); }
    static void SetD(object pv,double v){ pv.GetType().GetMethod("Set",new Type[]{typeof(double)}).Invoke(pv,new object[]{v}); }
    static object FromId(string h){ MethodInfo mi=T("Eplan.EplApi.DataModel.StorableObject").GetMethod("FromStringIdentifier",new Type[]{typeof(string)}); return mi.Invoke(null,new object[]{h}); }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int ok=0, fail=0, col=0, acl=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            foreach (string raw in File.ReadAllLines(@"D:\work\epprj\_gen\s8\wire_ops.txt", Encoding.UTF8)) {
                if (raw.Trim().Length==0 || raw.StartsWith("#")) continue;
                string[] a = raw.Split('|');
                try {
                    object c = FromId(a[1]);
                    if (c == null) throw new Exception("not found");
                    if (!Get(c,"Project").Equals(prj)) throw new Exception("not in target project");
                    c.GetType().GetMethod("LockObject",Type.EmptyTypes).Invoke(c,null);
                    object pl = Get(c,"Properties");
                    SetS(PV(pl,"CONNECTION_DESIGNATION"), a[2]);
                    if (a[3].Length>0) { object w=PV(pl,"CONNECTION_WIRENUMBER"); string wv=""; try { if (!Empty(w)) wv=w.ToString(); } catch { wv=""; } if (wv!=a[3]) { SetS(w,a[3]); col++; } }
                    if (a[4].Length==0 && a[3]=="CAT6") { try { object xs=PV(pl,"CONNECTION_WIRECROSSSECTION"); if (!Empty(xs)) SetS(xs,""); } catch {} }
                    if (a[4].Length>0) SetD(PV(pl,"CONNECTION_WIRECROSSSECTION"), double.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture));
                    if (a.Length>6 && a[6].Length>0) {           // graphic colour of the connection line (CONNECTION_ACL_COLOR, -16002 = from layer)
                        object ac=PV(pl,"CONNECTION_ACL_COLOR"); int want=int.Parse(a[6]); int cur=-16002;
                        try { if (!Empty(ac)) cur=int.Parse(ac.ToString()); } catch {}
                        if (cur!=want) { ac.GetType().GetMethod("Set",new Type[]{typeof(int)}).Invoke(ac,new object[]{want}); acl++; }
                    }
                    ok++;
                    if (false) log.Append(a[1]+" D="+PV(pl,"CONNECTION_DESIGNATION")+" W="+PV(pl,"CONNECTION_WIRENUMBER")+" X="+PV(pl,"CONNECTION_WIRECROSSSECTION")+"; ");
                } catch (Exception ex) { fail++; if (fail<20) log.Append("FAIL "+a[1]+": "+(ex.InnerException??ex).Message+"; "); }
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"colourSet\":"+col+",\"aclSet\":"+acl+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
