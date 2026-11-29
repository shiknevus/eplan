using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Read-only: all non-empty FUNC_* properties of functions whose Name matches s8/fprops_filter.txt -> s8/fprops_out.tsv
public class FProps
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
        try {
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            System.Text.RegularExpressions.Regex flt = new System.Text.RegularExpressions.Regex(File.ReadAllText(@"D:\work\epprj\_gen\s8\fprops_filter.txt").Trim());
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gf = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetFunctions" && mi.GetParameters().Length==1) gf=mi;
            List<PropertyInfo> fps = null;
            foreach (object f in (IEnumerable)gf.Invoke(finder,new object[]{null})) {
                string name = S(f,"Name");
                if (!flt.IsMatch(name)) continue;
                string id=""; try { id=f.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(f,null).ToString(); } catch {}
                string pg=""; try { pg=S(Get(f,"Page"),"Name"); } catch { pg="-"; }
                object props = Get(f,"Properties");
                if (fps==null) { fps=new List<PropertyInfo>(); foreach (PropertyInfo r in props.GetType().GetProperties()) if ((r.Name.StartsWith("FUNC_")||r.Name.StartsWith("DESIGNATION")) && r.GetIndexParameters().Length==0 && r.Name.IndexOf("DBOBJECTID")<0 && r.Name.IndexOf("ARTICLE")<0 && System.Text.RegularExpressions.Regex.IsMatch(r.Name,"DESCR|CONNECTIONDESIGNATION|PLCADDRESS|SYMBOLICADDRESS|FUNC_TEXT|CHANNEL|DATATYPE|CONNECTIONPOINT|PLCTERMINAL|GRAVINGTEXT|_DESIGNATION")) fps.Add(r); }
                StringBuilder pv=new StringBuilder();
                foreach (PropertyInfo r in fps) {
                    try { object v=r.GetValue(props,null); if (v==null) continue; if ((bool)Get(v,"IsEmpty")) continue; string s=v.ToString(); if (s.Length==0) continue; pv.Append(r.Name+"="+Esc(s)+";"); IDisposable dd=v as IDisposable; if(dd!=null) dd.Dispose(); } catch {}
                }
                o.Append(id+"\t"+Esc(name)+"\t"+pg+"\t"+S(f,"IsMainFunction")+"\t"+pv+"\n"); n++;
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\fprops_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"n\":"+n+",\"err\":\""+Esc(err)+"\"}", new UTF8Encoding(false));
    }
}
