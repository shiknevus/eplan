using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections.Specialized;
using System.Text.RegularExpressions;
using Eplan.EplApi.Scripting;
// setnode_cfg.txt: line1 = node path, line2 = regex on setting path. Lists child nodes + matching settings (all values) -> setnode_out.txt
public class SetNode
{
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; StringBuilder o = new StringBuilder(); string err="";
        try {
            string[] cfg = File.ReadAllLines(@"D:\work\epprj\_gen\s8\setnode_cfg.txt");
            Type snT = T("Eplan.EplApi.Base.SettingNode");
            object sn = Activator.CreateInstance(snT, new object[]{cfg[0].Trim()});
            StringCollection nodes = new StringCollection();
            object[] a1 = new object[]{nodes, true}; snT.GetMethod("GetListOfNodes").Invoke(sn, a1); nodes = (StringCollection)a1[0];
            o.Append("NODES "+nodes.Count+"\n"); foreach (string s in nodes) o.Append("N "+s+"\n");
            if (cfg.Length>1 && cfg[1].Trim().Length>0) {
                Regex rx = new Regex(cfg[1].Trim(), RegexOptions.IgnoreCase);
                StringCollection all = new StringCollection();
                object[] a2 = new object[]{all, true}; snT.GetMethod("GetListOfAllSettings").Invoke(sn, a2); all = (StringCollection)a2[0];
                o.Append("SETTINGS "+all.Count+"\n");
                object st = Activator.CreateInstance(T("Eplan.EplApi.Base.Settings"));
                foreach (string s in all) {
                    if (!rx.IsMatch(s)) continue;
                    StringBuilder v = new StringBuilder();
                    try {
                        int n = (int)st.GetType().GetMethod("GetCountOfValues").Invoke(st, new object[]{s});
                        for (int i=0;i<n && i<60;i++) { try { v.Append("["+i+"]"+st.GetType().GetMethod("GetStringSetting").Invoke(st, new object[]{s,i})+" "); } catch { try { v.Append("["+i+"]"+st.GetType().GetMethod("GetNumericSetting").Invoke(st, new object[]{s,i})+" "); } catch { try { v.Append("["+i+"]"+st.GetType().GetMethod("GetBoolSetting").Invoke(st, new object[]{s,i})+" "); } catch {} } } }
                    } catch (Exception e3) { v.Append("ERR "+(e3.InnerException??e3).Message); }
                    o.Append("S "+s+" = "+v.ToString().Replace("\n"," ")+"\n");
                }
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\setnode_out.txt", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"err\":\""+err.Replace("\\","/").Replace("\"","'")+"\"}", new UTF8Encoding(false));
    }
}
