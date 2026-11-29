using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Specialized;
using Eplan.EplApi.Scripting;
// Project settings of the target project (s7/target.txt) via ProjectSettingNode. Ops in projset_ops.txt:
//   READ|node                 list settings of the node with value [0]
//   SETB|node|name|0/1        SETN|node|name|int        SETS|node|name|text
public class ProjSet
{
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static object Call(object o, string m, params object[] a){
        foreach (MethodInfo mi in o.GetType().GetMethods()) {
            if (mi.Name!=m) continue; ParameterInfo[] ps = mi.GetParameters(); if (ps.Length!=a.Length) continue;
            bool ok=true; for (int i=0;i<ps.Length;i++) if (a[i]!=null && !ps[i].ParameterType.IsAssignableFrom(a[i].GetType()) && !(ps[i].ParameterType.IsByRef)) ok=false;
            if (ok) return mi.Invoke(o,a);
        }
        throw new Exception("no method "+m);
    }
    static string Val(object n, string s){
        try { return "s:"+Call(n,"GetStringSetting",s,0); } catch {}
        try { return "n:"+Call(n,"GetNumericSetting",s,0); } catch {}
        try { return "b:"+Call(n,"GetBoolSetting",s,0); } catch {}
        return "?";
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; StringBuilder o = new StringBuilder(); int fail=0;
        IDisposable ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
        try {
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            Type pnT = T("Eplan.EplApi.DataModel.ProjectSettingNode");
            foreach (string l in File.ReadAllLines(@"D:\work\epprj\_gen\s8\projset_ops.txt", Encoding.UTF8)) {
                string[] a = l.Trim().Split('|'); if (a[0].Length==0) continue;
                try {
                    object node = Activator.CreateInstance(pnT, new object[]{prj, a[1]});
                    if (a[0]=="READ") {
                        StringCollection sc = new StringCollection(); object[] args = new object[]{sc, false};
                        pnT.GetMethod("GetListOfSettings").Invoke(node, args); sc = (StringCollection)args[0];
                        foreach (string s in sc) o.Append(a[1]+"."+s+" = "+Val(node, s)+"\n");
                    } else if (a[0]=="SETB") { Call(node,"SetBoolSetting",a[2],a[3]=="1",0); o.Append("set "+a[2]+" -> "+Val(node,a[2])+"\n"); }
                    else if (a[0]=="SETN") { Call(node,"SetNumericSetting",a[2],int.Parse(a[3]),0); o.Append("set "+a[2]+" -> "+Val(node,a[2])+"\n"); }
                    else if (a[0]=="SETS") { Call(node,"SetStringSetting",a[2],a[3],0); o.Append("set "+a[2]+" -> "+Val(node,a[2])+"\n"); }
                } catch (Exception e2) { fail++; o.Append("ERR "+l+": "+(e2.InnerException??e2).Message+"\n"); }
            }
        } catch (Exception ex) { fail++; o.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\projset_out.txt", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"fail\":"+fail+"}", new UTF8Encoding(false));
    }
}
