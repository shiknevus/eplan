using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// READ-ONLY: graphical connectivity of schematic pages of ZB_Y011_term.elk (copy).
// Starts from Functions + InterruptionPoints (no Page.AllPlacements - that crashed EPLAN 2024),
// follows GraphicalConnections breadth-first through corner/connection symbols.
// Page filter: s7/graph_pages.txt (one page name per line; empty file = all circuit pages)
// Output: D:\work\_scratch\review\eplan_nodes.tsv / eplan_edges.tsv
public class TermSt25
{
    static string Esc(string s){ return (s??"").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static bool Has(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return true; return false; }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return ""; } }
    static string H(object o){ return o.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(o,null).ToString(); }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int nn=0, ne=0, fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            HashSet<string> pagesWanted = new HashSet<string>();
            foreach (string l in File.ReadAllLines(@"D:\work\epprj\_gen\s7\graph_pages.txt", Encoding.UTF8)) if (l.Trim().Length>0) pagesWanted.Add(l.Trim());
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open");
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gf = null, gi = null;
            foreach (MethodInfo mi in finder.GetType().GetMethods()) {
                if (mi.Name=="GetFunctions" && mi.GetParameters().Length==1) gf=mi;
                if (mi.Name=="GetInterruptionPoints" && mi.GetParameters().Length==1) gi=mi;
            }
            Queue<object> q = new Queue<object>();
            foreach (object f in (IEnumerable)gf.Invoke(finder,new object[]{null})) q.Enqueue(f);
            foreach (object f in (IEnumerable)gi.Invoke(finder,new object[]{null})) q.Enqueue(f);
            StringBuilder nodes = new StringBuilder(), edges = new StringBuilder();
            HashSet<string> seen = new HashSet<string>();
            while (q.Count > 0) {
                object pl = q.Dequeue();
                string h = "";
                try {
                    h = H(pl);
                    if (!seen.Add(h)) continue;
                    object page = null; try { page = Get(pl,"Page"); } catch {}
                    if (page == null) continue;
                    string pname = S(page,"Name");
                    string ptype = S(page,"PageType");
                    if (!(ptype=="Circuit" || ptype=="CircuitSingleLine")) continue;
                    if (pagesWanted.Count>0 && !pagesWanted.Contains(pname)) continue;
                    string cls = pl.GetType().Name;
                    string name = Has(pl,"Name") ? S(pl,"Name") : "";
                    string vis = Has(pl,"VisibleName") ? S(pl,"VisibleName") : "";
                    string sym = ""; try { object sv=Get(pl,"SymbolVariant"); if (sv!=null) sym=S(sv,"SymbolName")+"/"+S(sv,"VariantIndex"); } catch {}
                    string x="", y=""; try { object l=Get(pl,"Location"); x=S(l,"X"); y=S(l,"Y"); } catch {}
                    string cat = "";
                    StringBuilder pins = new StringBuilder();
                    if (cls=="Function" || cls=="Terminal" || cls=="PLC" || cls=="BlackBox") {
                        try { object fd=Get(pl,"FunctionDefinition"); if (fd!=null) cat=S(fd,"Category"); } catch {}
                        try { foreach (object pin in (IEnumerable)Get(pl,"Pins")) pins.Append(S(pin,"Designation")+"|"); } catch {}
                    }
                    nodes.Append(h+"\t"+pname+"\t"+cls+"\t"+Esc(name)+"\t"+Esc(vis)+"\t"+cat+"\t"+sym+"\t"+x+"\t"+y+"\t"+Esc(pins.ToString())+"\n"); nn++;
                    if (!Has(pl,"GraphicalConnections")) continue;
                    object gcs = Get(pl,"GraphicalConnections");
                    if (gcs == null) continue;
                    foreach (object gc in (IEnumerable)gcs) {
                        object a = Get(gc,"StartSymbolRef"), b = Get(gc,"EndSymbolRef");
                        object ca = Get(gc,"StartConnectionPoint"), cb = Get(gc,"EndConnectionPoint");
                        if (a==null || b==null) continue;
                        string ha = H(a), hb = H(b);
                        edges.Append(ha+"\t"+S(ca,"Index")+"\t"+hb+"\t"+S(cb,"Index")+"\n"); ne++;
                        if (!seen.Contains(ha)) q.Enqueue(a);
                        if (!seen.Contains(hb)) q.Enqueue(b);
                    }
                } catch (Exception ex) { fail++; if (fail<8) log.Append(h+": "+(ex.InnerException??ex).Message+"; "); }
            }
            File.WriteAllText(@"D:\work\_scratch\review\eplan_nodes.tsv", nodes.ToString(), new UTF8Encoding(false));
            File.WriteAllText(@"D:\work\_scratch\review\eplan_edges.tsv", edges.ToString(), new UTF8Encoding(false));
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"nodes\":"+nn+",\"edges\":"+ne+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString()).Replace("\\","/").Replace("\"","'")+"\"}", new UTF8Encoding(false));
    }
}
