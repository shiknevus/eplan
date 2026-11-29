using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Read-only: functions whose Name matches s8/fdump_filter.txt -> s8/fdump_out.tsv
// id, name, visibleName, page, isMain, category, FUNC_TEXT, x, y
public class FDump
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static string S(object o,string p){ try { object v=Get(o,p); return v==null?"":v.ToString(); } catch { return "?"; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder o = new StringBuilder(); string err=""; int n=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            System.Text.RegularExpressions.Regex flt = new System.Text.RegularExpressions.Regex(File.ReadAllText(@"D:\work\epprj\_gen\s8\fdump_filter.txt").Trim());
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
                string pg=""; try { pg=S(Get(f,"Page"),"Name"); } catch {}
                string ft=""; try { object pl=Get(f,"Properties"); foreach (PropertyInfo r in pl.GetType().GetProperties()) if (r.Name=="FUNC_TEXT" && r.GetIndexParameters().Length==0) { ft=r.GetValue(pl,null).ToString(); break; } } catch {}
                string x="",y=""; try { object loc=Get(f,"Location"); x=S(loc,"X"); y=S(loc,"Y"); } catch {}
                string art=""; try { foreach (object ar in (IEnumerable)Get(f,"ArticleReferences")) art+=Get(ar,"PartNr")+" "; } catch {}
                string cat=""; try { cat=S(Get(f,"Category"),"ToString"); cat=Get(f,"Category").ToString(); } catch {}
                o.Append(id+"\t"+Esc(name)+"\t"+Esc(S(f,"VisibleName"))+"\t"+pg+"\t"+S(f,"IsMainFunction")+"\t"+cat+"\t"+Esc(ft)+"\t"+x+"\t"+y+"\t"+art.Trim()+"\n"); n++;
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\fdump_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
