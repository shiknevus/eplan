using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;

public class DumpPages2
{
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); return null; }
    static string S(object o,string p){ try{ object v=Get(o,p); if(v is PointD){PointD d=(PointD)v; return d.X+","+d.Y;} return v==null?"":v.ToString(); }catch(Exception e){return "!"+(e.InnerException??e).Message;} }
    static string PV(object f,string name){
        try{
            object props=Get(f,"Properties"); if(props==null) return "";
            object pv=Get(props,name); if(pv==null) return "";
            MethodInfo m=pv.GetType().GetMethod("ToString",new Type[]{typeof(ISOCode.Language)});
            if(m!=null) return m.Invoke(pv,new object[]{ISOCode.Language.L___}).ToString();
            return pv.ToString();
        }catch(Exception e){ return "!"+(e.InnerException??e).Message; }
    }
    [Start]
    public void Run()
    {
        StringBuilder sb=new StringBuilder();
        IDisposable ls=null;
        try{
            ls=(IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj=null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith("zb26_try.elk")) prj=p;
            object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
            MethodInfo gp=null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
            string[] want=File.ReadAllLines(@"D:\work\epprj\_gen\s2\pages.txt");
            bool listed=false;
            foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})){
                string pn=Get(pg,"Name").ToString();
                if (Array.IndexOf(want,pn)<0) continue;
                sb.Append("#PAGE "+pn+"\n");
                foreach (object pl in (IEnumerable)Get(pg,"AllPlacements")){
                    string tn=pl.GetType().Name;
                    string id=""; try{ id=pl.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(pl,null).ToString(); }catch{}
                    string extra="";
                    if (tn=="Text") extra="txt="+S(pl,"Contents")+" rot="+S(pl,"Rotation")+" h="+S(pl,"Height");
                    if (tn=="Line") extra="s="+S(pl,"StartPoint")+" e="+S(pl,"EndPoint");
                    if (tn=="Function"||tn=="Terminal"||tn=="PLC"||tn=="InterruptionPoint"||tn=="BlackBox"||tn=="Connection"||tn=="PLCBox"){
                        string sv=""; try{ object v=Get(pl,"SymbolVariant"); if(v!=null) sv=S(Get(v,"Parent"),"Name")+"/"+S(v,"VariantNr"); }catch{}
                        extra="sym="+sv+" ft="+PV(pl,"FUNC_TEXT")+" addr="+PV(pl,"FUNC_PLCADDRESS")+" cd="+PV(pl,"FUNC_CONNECTIONDESIGNATION")+" main="+S(pl,"IsMainFunction");
                        if (tn=="Terminal" && !listed){ listed=true; object props=Get(pl,"Properties"); StringBuilder nm=new StringBuilder(); foreach(PropertyInfo q in props.GetType().GetProperties()) if(q.Name.Contains("PLC")) nm.Append(q.Name+","); sb.Append("#PROPS "+nm+"\n"); }
                    }
                    sb.Append(tn+"\t"+id+"\t"+S(pl,"Name")+"\t"+S(pl,"Location")+"\t"+extra+"\n");
                }
            }
        }catch(Exception ex){ sb.Append("FATAL "+(ex.InnerException??ex).Message); }
        finally{ if(ls!=null) ls.Dispose(); }
        File.WriteAllText(@"D:\work\epprj\_gen\s2\dump.txt", sb.ToString(), new UTF8Encoding(false));
        File.WriteAllText(@"{{RESULT_PATH}}", "{\"ok\":true}", new UTF8Encoding(false));
    }
}
