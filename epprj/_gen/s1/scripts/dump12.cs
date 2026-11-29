using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;

public class DumpPage
{
    static string Esc(string s){ return (s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ PropertyInfo pi=o.GetType().GetProperty(p); return pi==null?null:pi.GetValue(o,null); }
    static string S(object o,string p){ try{ object v=Get(o,p); return v==null?"":v.ToString(); }catch(Exception e){return "!"+(e.InnerException??e).Message;} }
    [Start]
    public void Run()
    {
        StringBuilder sb=new StringBuilder();
        try{
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj=null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith("zb26_try.elk")) prj=p;
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gp=null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
            string want=@"=A01+B02/12";
            foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})){
                if (Get(pg,"Name").ToString()!=want) continue;
                foreach (object pl in (IEnumerable)Get(pg,"AllPlacements")){
                    string tn=pl.GetType().Name;
                    string id=""; try{ id=pl.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(pl,null).ToString(); }catch{}
                    string extra="";
                    if (tn=="Text") extra=S(pl,"Contents");
                    if (tn=="Function"||tn=="BlackBox"||tn=="DeviceListEntry"||tn=="PLCBox"){ extra=S(pl,"FunctionDefinition")+" | cat="+S(pl,"Category")+" | main="+S(pl,"IsMainFunction"); }
                    sb.Append(tn+"\t"+id+"\t"+S(pl,"Name")+"\t"+S(pl,"Location")+"\t"+extra+"\n");
                    if (tn=="BlackBox"||tn=="PropertyPlacement"||tn=="Rectangle") { sb.Append("\t\tbbox "+S(pl,"BoundingBox")+" start="+S(pl,"StartPoint")+" end="+S(pl,"EndPoint")+"\n"); }
                }
            }
        }catch(Exception ex){ sb.Append("FATAL "+(ex.InnerException??ex).Message); }
        File.WriteAllText(@"D:\work\epprj\_gen\dump.txt", sb.ToString(), new UTF8Encoding(false));
        File.WriteAllText(@"{{RESULT_PATH}}", "{\"ok\":true}", new UTF8Encoding(false));
    }
}
