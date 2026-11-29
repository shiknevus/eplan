using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using Eplan.EplApi.Scripting;

// Read-only: functions whose Name matches s8/fdump2_filter.txt -> s8/fdump2_out.tsv (or the path in s8/fdump2_outname.txt)
// id name visible placed category page x y symbol plugManual plugAuto cd1 cd2 cdesc1 FUNC_TEXT main
public class FDump2
{
    const string S8 = @"D:\work\epprj\_gen\s8\";
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return "?"; } }
    static string PV(object props, string name, int idx){
        try {
            object pv=null;
            foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==name && r.GetIndexParameters().Length==(idx>0?1:0)) { pv = idx>0 ? r.GetValue(props,new object[]{idx}) : r.GetValue(props,null); break; }
            if (pv==null) return "";
            try { if ((bool)Get(pv,"IsEmpty")) return ""; } catch {}
            return pv.ToString();
        } catch { return "?"; }
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder o = new StringBuilder(); string err=""; int n=0;
        IDisposable ls = null;
        string outPath = S8 + "fdump2_out.tsv";
        if (File.Exists(S8 + "fdump2_outname.txt")) outPath = File.ReadAllText(S8 + "fdump2_outname.txt").Trim();
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            System.Text.RegularExpressions.Regex flt = new System.Text.RegularExpressions.Regex(File.ReadAllText(S8 + "fdump2_filter.txt", Encoding.UTF8).Trim());
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gf = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetFunctions" && mi.GetParameters().Length==1) gf=mi;
            foreach (object f in (IEnumerable)gf.Invoke(finder,new object[]{null})) {
                string name = S(f,"Name");
                if (!flt.IsMatch(name)) continue;
                string id=""; try { id=f.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(f,null).ToString(); } catch {}
                bool placed = S(f,"IsPlaced")=="True";
                string pg="", x="", y="", sym="";
                if (placed) {
                    try { pg=S(Get(f,"Page"),"Name"); } catch {}
                    try { object loc=Get(f,"Location"); x=Math.Round((double)Get(loc,"X"),1).ToString(); y=Math.Round((double)Get(loc,"Y"),1).ToString(); } catch {}
                    try { object sv=Get(f,"SymbolVariant"); object s=Get(sv,"Parent"); sym=S(Get(s,"Parent"),"Name")+"/"+S(sv,"SymbolName")+"/"+S(sv,"VariantNr"); } catch {}
                }
                object pl = Get(f,"Properties");
                o.Append(id+"\t"+Esc(name)+"\t"+Esc(S(f,"VisibleName"))+"\t"+(placed?"P":"U")+"\t"+S(f,"Category")+"\t"+pg+"\t"+x+"\t"+y+"\t"+sym
                    +"\t"+Esc(PV(pl,"FUNC_PLCPLUG_DESIGNATION_MANUAL",0))+"\t"+Esc(PV(pl,"FUNC_PLCPLUG_DESIGNATION_AUTOMATIC",0))
                    +"\t"+Esc(PV(pl,"FUNC_CONNECTIONDESIGNATION",1))+"\t"+Esc(PV(pl,"FUNC_CONNECTIONDESIGNATION",2))
                    +"\t"+Esc(PV(pl,"FUNC_CONNECTIONDESCRIPTION",1))+"\t"+Esc(PV(pl,"FUNC_TEXT",0))+"\t"+S(f,"IsMainFunction")+"\n"); n++;
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(outPath, o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
