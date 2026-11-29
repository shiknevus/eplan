using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// READ-ONLY dump of all functions on schematic pages of ZB_Y011_term.elk (copy) to
// D:\work\_scratch\review\eplan_funcs.tsv:
// page \t handle \t name \t visibleName \t category \t symbol \t x \t y \t functext \t isMain \t pins(desig=>targets;...)
public class TermSt25
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return "?"; } }
    static string FT(object f){
        try {
            foreach (PropertyInfo q in f.GetType().GetProperties()) {
                if (q.Name!="Properties" || q.GetIndexParameters().Length!=0) continue;
                object pl=q.GetValue(f,null); if (pl==null) continue;
                foreach (PropertyInfo r in pl.GetType().GetProperties()) if (r.Name=="FUNC_TEXT" && r.GetIndexParameters().Length==0) {
                    object pv=r.GetValue(pl,null); if ((bool)Get(pv,"IsEmpty")) return "";
                    return pv.ToString();
                }
            }
        } catch {}
        return "";
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int n=0, fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith(@"try_term\zb_y011_term.elk")) prj = p;
            if (prj == null) throw new Exception("copy project not open");
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gf = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetFunctions" && mi.GetParameters().Length==1) gf=mi;
            StringBuilder sb = new StringBuilder();
            foreach (object f in (IEnumerable)gf.Invoke(finder,new object[]{null})) {
                try {
                    object page = null; try { page = Get(f,"Page"); } catch {}
                    string pg = page==null ? "" : S(page,"Name");
                    string ptype = page==null ? "" : S(page,"PageType");
                    if (page != null && !(ptype=="Circuit" || ptype=="CircuitSingleLine")) continue;
                    string loc = S(f,"Location");
                    string sym = ""; try { object sv=Get(f,"SymbolVariant"); if (sv!=null) sym=S(sv,"SymbolName")+"/"+S(sv,"VariantIndex"); } catch {}
                    string cat = ""; try { object fd=Get(f,"FunctionDefinition"); cat=S(fd,"Category")+"|"+S(fd,"Description"); } catch {}
                    StringBuilder pins = new StringBuilder();
                    try {
                        foreach (object pin in (IEnumerable)Get(f,"Pins")) {
                            pins.Append(S(pin,"Designation")+"=>");
                            try { foreach (object tp in (IEnumerable)Get(pin,"TargetPins")) { object pf=Get(tp,"ParentFunction"); pins.Append(S(pf,"Name")+"["+S(tp,"Designation")+"],"); } } catch {}
                            pins.Append(";");
                        }
                    } catch {}
                    sb.Append(pg+"\t"+f.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(f,null)+"\t"+Esc(S(f,"Name"))+"\t"+Esc(S(f,"VisibleName"))+"\t"+Esc(cat)+"\t"+sym+"\t"+loc+"\t"+Esc(FT(f))+"\t"+S(f,"IsMainFunction")+"\t"+Esc(pins.ToString())+"\n");
                    n++;
                } catch (Exception ex) { fail++; if (fail<5) log.Append((ex.InnerException??ex).Message+"; "); }
            }
            File.WriteAllText(@"D:\work\_scratch\review\eplan_funcs.tsv", sb.ToString(), new UTF8Encoding(false));
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"n\":"+n+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
