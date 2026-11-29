using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Eplan.EplApi.Scripting;

// Report blocks from s8/report_cfg.txt (one op per line), target project = s7/target.txt
//   NEW|docTypeNr|form|firstPage[|deviceRegex]   new report block + CreateReport (25 = DeviceConnectionDiagram)
//                                               deviceRegex: only these main functions (ReportBlock.Functions)
//   LIST                                         log page count per structure after the run
public class MkReport
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0 && q.CanRead && q.GetGetMethod()!=null) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static void Set(object o,string p,object v){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0 && q.CanWrite){ q.SetValue(o,v,null); return; } throw new Exception("no setter "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return ""; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            Type rbT = T("Eplan.EplApi.DataModel.ReportBlock");
            Type dtT = T("Eplan.EplApi.DataModel.DocumentTypeManager+DocumentType");
            object rep = Activator.CreateInstance(T("Eplan.EplApi.HEServices.Reports"));
            bool list = false;
            foreach (string line in File.ReadAllLines(@"D:\work\epprj\_gen\s8\report_cfg.txt", Encoding.UTF8)) {
                string[] a = line.Trim().Split('|'); if (a[0].Length==0) continue;
                try {
                    if (a[0]=="LIST") { list = true; continue; }
                    if (a[0]!="NEW") { log.Append("unknown op "+a[0]+"; "); fail++; continue; }
                    object rb = Activator.CreateInstance(rbT);
                    rbT.GetMethod("Create").Invoke(rb, new object[]{prj});
                    Set(rb,"Type",Enum.ToObject(dtT,int.Parse(a[1])));
                    Set(rb,"FormName",a[2]);
                    if (a.Length>4 && a[4].Length>0) {
                        Regex rx = new Regex(a[4]);
                        object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
                        MethodInfo gf = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetFunctions" && mi.GetParameters().Length==1) gf=mi;
                        Type fT = T("Eplan.EplApi.DataModel.Function");
                        ArrayList sel = new ArrayList();
                        foreach (object f in (IEnumerable)gf.Invoke(finder,new object[]{null}))
                            if (S(f,"IsMainFunction")=="True" && rx.IsMatch(S(f,"Name"))) sel.Add(f);
                        Array arr = Array.CreateInstance(fT, sel.Count); for (int i=0;i<sel.Count;i++) arr.SetValue(sel[i],i);
                        Set(rb,"Functions",arr);
                        log.Append("functions "+sel.Count+"; ");
                    }
                    object ok = rep.GetType().GetMethod("CreateReport").Invoke(rep, new object[]{rb, a[3]});
                    log.Append("NEW "+a[2]+" -> "+a[3]+" ok="+ok+"; ");
                } catch (Exception e2) { fail++; log.Append("ERR "+line+": "+Esc((e2.InnerException??e2).Message)+"; "); }
            }
            if (list) {
                object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
                MethodInfo gp = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
                SortedDictionary<string,int> cnt = new SortedDictionary<string,int>();
                foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})) {
                    string pn = S(pg,"Name"); int k = pn.LastIndexOf('/'); string st = k>0 ? pn.Substring(0,k) : pn;
                    st += " "+S(pg,"PageType");
                    int c; cnt.TryGetValue(st, out c); cnt[st] = c+1;
                }
                foreach (KeyValuePair<string,int> kv in cnt) log.Append(kv.Key+"="+kv.Value+"; ");
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+Esc((ex.InnerException??ex).Message)); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
