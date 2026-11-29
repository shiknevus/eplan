using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Read-only: every PotentialDefinition (PDP/PCP) and InterruptionPoint of the target project -> s8/potdump_out.tsv
// kind, page, id, name, x, y, symbol, key=value;...  (selected properties only, empty ones skipped)
public class PotDump
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0 && q.CanRead && q.GetGetMethod()!=null) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return ""; } }
    static string XY(object pt){ try { return Math.Round((double)Get(pt,"X"),2)+"\t"+Math.Round((double)Get(pt,"Y"),2); } catch { return "\t"; } }
    static string PV(object props, string name){
        try {
            object v = Get(props, name); if (v == null) return null;
            try { if ((bool)Get(v,"IsEmpty")) return null; } catch {}
            string s = v.ToString(); return s;
        } catch { return null; }
    }
    static readonly string[] PDP = { "POTENTIAL_NAME","POTENTIAL_SIGNAL","POTENTIAL_TYPE","POTENTIAL_VALUE","POTENTIAL_NETNAME",
        "CONNECTION_WIRENUMBER","CONNECTION_WIRECROSSSECTION","CONNECTION_DESIGNATION","CONNECTION_ACL_COLOR","CONNECTION_ACL_STYLE",
        "CONNECTION_ACL_WIDTH","CONNECTION_ACL_LAYER","CONNECTION_DESCRIPTION" };
    static readonly string[] BP = { "INTERRUPTIONPOINT_CROSSREFERENCE","INTERRUPTIONPOINT_DESTINATION","INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES",
        "INTERRUPTIONPOINT_DESCRIPTION","INTERRUPTIONPOINT_SORT_CODE" };
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder o = new StringBuilder(); string err=""; int n=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            // optional page filter s8/potdump_pages.txt (one page name per line)
            System.Collections.Generic.List<string> want = File.Exists(@"D:\work\epprj\_gen\s8\potdump_pages.txt") ? new System.Collections.Generic.List<string>(File.ReadAllLines(@"D:\work\epprj\_gen\s8\potdump_pages.txt", Encoding.UTF8)) : null;
            MethodInfo gp = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
            foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})) {
                string pn = S(pg,"Name");
                if (want != null && !want.Contains(pn)) continue;
                foreach (object pl in (IEnumerable)Get(pg,"AllPlacements")) { try {
                    string ty = pl.GetType().Name;
                    if (ty!="PotentialDefinition" && ty!="InterruptionPoint") continue;
                    string id=""; try { id=pl.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(pl,null).ToString(); } catch {}
                    string sym="";
                    try { object sv=Get(pl,"SymbolVariant"); if (sv!=null) { object s=Get(sv,"Parent"); sym=S(Get(s,"Parent"),"Name")+"/"+S(sv,"SymbolName")+"/"+S(sv,"VariantNr"); } } catch {}
                    string xy="\t"; try { xy = XY(Get(pl,"Location")); } catch {}
                    StringBuilder pv = new StringBuilder();
                    object props = Get(pl,"Properties");
                    string name;
                    if (ty=="PotentialDefinition") {
                        name = S(pl,"PotentialName");
                        pv.Append("SIG="+Esc(S(pl,"SignalName"))+";");
                        foreach (string k in PDP) { string v=PV(props,k); if (v!=null && v.Length>0) pv.Append(k+"="+Esc(v)+";"); }
                    } else {
                        name = S(pl,"Name");
                        pv.Append("STAR="+S(pl,"IsStarSource")+";");
                        foreach (string k in BP) { string v=PV(props,k); if (v!=null && v.Length>0) pv.Append(k.Replace("INTERRUPTIONPOINT_","")+"="+Esc(v)+";"); }
                    }
                    o.Append(ty+"\t"+pn+"\t"+id+"\t"+Esc(name)+"\t"+xy+"\t"+sym+"\t"+pv+"\n"); n++;
                } catch (Exception e3) { o.Append("ERR\t"+pn+"\t"+Esc(e3.Message)+"\n"); } }
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText((File.Exists(@"D:\work\epprj\_gen\s8\potdump_outname.txt") ? File.ReadAllText(@"D:\work\epprj\_gen\s8\potdump_outname.txt").Trim() : @"D:\work\epprj\_gen\s8\potdump_out.tsv"), o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
