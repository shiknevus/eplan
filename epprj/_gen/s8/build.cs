using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Base;
using Eplan.EplApi.Scripting;

// Build field-interface pages (XT01-XT08). Project = s7/target.txt. Ops in s8/build_ops.txt:
//   PAGE|=A01+B03/45            select page
//   CLEAR                       remove every placement on the selected page (only used on the new pages)
//   TERM|x|y|name               IEC_symbol/X var1 terminal, Name e.g. +B03-XT01:1
//   BP|x|y|name                 SPECIAL/BP var0, Name =A01-<name>, VisibleName <name>
//   TX|x|y|h|text               graphic text
//   LN|x0|y0|x1|y1|width        graphic line
//   NEWPAGE|refPage|plant|loc|counter[|type]   new page (type = DocumentType name, default Circuit)
//   IMG|file|x1|y1|x2|y2        image (copied into the project)
//   PGREN|plant|loc|counter     rename the selected page
public class BuildOps
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0) return q.GetValue(o,null); throw new Exception("no prop "+p); }
    static void Set(object o,string p,object v){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.CanWrite && q.GetIndexParameters().Length==0){ q.SetValue(o,v,null); return; } throw new Exception("no setter "+p); }
    static object Call(object o,string m,params object[] args){
        foreach (MethodInfo mi in o.GetType().GetMethods()){
            if (mi.Name!=m) continue; ParameterInfo[] ps=mi.GetParameters(); if(ps.Length!=args.Length) continue;
            bool okk=true; for(int i=0;i<ps.Length;i++){ if(args[i]!=null && !ps[i].ParameterType.IsAssignableFrom(args[i].GetType())){okk=false;break;} }
            if(okk) return mi.Invoke(o,args);
        }
        throw new Exception("no method "+m+"/"+args.Length+" on "+o.GetType().Name);
    }
    static double D(string s){ return double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }
    static object SV(object prj,string lib,string sym,int v){
        object l = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, lib});
        object s = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{l, sym});
        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
        Call(sv,"Initialize",s,v); return sv;
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int ok=0, fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            object page = null;
            foreach (string raw in File.ReadAllLines(@"D:\work\epprj\_gen\s8\build_ops.txt", Encoding.UTF8)) {
                if (raw.Trim().Length==0 || raw.StartsWith("#")) continue;
                string[] a = raw.Split('|');
                try {
                    switch (a[0]) {
                    case "PAGE": {
                        page = null;
                        object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
                        MethodInfo gp = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
                        foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})) if (Get(pg,"Name").ToString()==a[1]) page=pg;
                        if (page == null) throw new Exception("page not found " + a[1]);
                        Call(page,"LockObject"); break; }
                    case "CLEAR": {
                        List<object> del = new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) del.Add(pl);
                        int n=0; foreach (object pl in del) { try { Call(pl,"LockObject"); Call(pl,"Remove"); n++; } catch {} }
                        log.Append("CLEAR "+n+"; "); break; }
                    case "TERM": {
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.EObjects.Terminal"));
                        Call(f,"Create",page,SV(prj,"IEC_symbol","X",1));
                        Set(f,"Location",new PointD(D(a[1]),D(a[2])));
                        Set(f,"Name",a[3]); ok++; break; }
                    case "BP": {
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.InterruptionPoint"));
                        int bv = a.Length>4 && a[4].Length>0 ? int.Parse(a[4]) : 0;
                        Call(f,"Create",page,SV(prj,"SPECIAL","BP",bv));
                        Set(f,"Location",new PointD(D(a[1]),D(a[2])));
                        Set(f,"Name","=A01-"+a[3]); Set(f,"VisibleName",a[3]);
                        if (bv!=0) log.Append("BP "+a[3]+" id="+f.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(f,null)+"; ");
                        ok++; break; }
                    case "MOVE": {
                        MethodInfo mi=T("Eplan.EplApi.DataModel.StorableObject").GetMethod("FromStringIdentifier",new Type[]{typeof(string)});
                        object o = mi.Invoke(null,new object[]{a[1]});
                        Call(o,"LockObject"); Set(o,"Location",new PointD(D(a[2]),D(a[3])));
                        object L=Get(o,"Location"); log.Append("MOVE "+a[1]+" -> "+Get(L,"X")+","+Get(L,"Y")+"; "); ok++; break; }
                    case "DEL": {
                        MethodInfo mi=T("Eplan.EplApi.DataModel.StorableObject").GetMethod("FromStringIdentifier",new Type[]{typeof(string)});
                        object o = mi.Invoke(null,new object[]{a[1]});
                        Call(o,"LockObject"); Call(o,"Remove"); log.Append("DEL "+a[1]+"; "); ok++; break; }
                    case "TXTREPL": {
                        int n=0;
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="Text") continue;
                            object c=Get(pl,"Contents"); string s=c.ToString();
                            if (s.IndexOf(a[1])<0) continue;
                            MultiLangString ml=new MultiLangString(); ml.SetAsString(s.Replace(a[1],a[2]));
                            Call(pl,"LockObject"); Set(pl,"Contents",ml); n++;
                            log.Append("TXTREPL "+Get(pl,"Contents")+"; ");
                        }
                        if (n==0) throw new Exception("text not found"); ok++; break; }
                    case "TX": {
                        object t = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Text"));
                        Call(t,"Create",page,a[4],D(a[3]));
                        Set(t,"Location",new PointD(D(a[1]),D(a[2]))); ok++; break; }
                    case "LN": {
                        object ln = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Line"));
                        Call(ln,"Create",page,new PointD(D(a[1]),D(a[2])),new PointD(D(a[3]),D(a[4])));
                        if (a.Length>5 && a[5].Length>0) Set(ln,"Width",D(a[5]));
                        ok++; break; }
                    case "PGREAD": case "PGSET": {
                        object props = null;
                        foreach (PropertyInfo q in page.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0 && q.PropertyType.Name=="PagePropertyList") props=q.GetValue(page,null);
                        object pv=null; foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==a[1] && r.GetIndexParameters().Length==0){ pv=r.GetValue(props,null); break; }
                        if (pv==null) throw new Exception("no page prop "+a[1]);
                        if (a[0]=="PGSET") {
                            if (a.Length>3 && a[3]=="ML") { MultiLangString ml=new MultiLangString(); ml.AddString(ISOCode.Language.L___, a[2]); Call(pv,"Set",ml); }
                            else Call(pv,"Set",a[2]);
                            ok++;
                        }
                        string v=""; try { v=((bool)Get(pv,"IsEmpty"))?"<empty>":pv.ToString(); } catch (Exception e2){ v="!"+e2.Message; }
                        log.Append(Get(page,"Name")+" "+a[1]+"="+v+"; "); break; }
                    case "NEWPAGE": {   // NEWPAGE|refPage|plant|location|counter  -> new circuit page, frame copied from refPage, becomes current page
                        object finder = Activator.CreateInstance(T("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[]{prj});
                        MethodInfo gp = null; foreach (MethodInfo mi in finder.GetType().GetMethods()) if (mi.Name=="GetPages" && mi.GetParameters().Length==1) gp=mi;
                        object refp=null; string want="="+a[2]+"+"+a[3]+"/"+a[4];
                        foreach (object pg in (IEnumerable)gp.Invoke(finder,new object[]{null})) { string nm=Get(pg,"Name").ToString(); if (nm==a[1]) refp=pg; if (nm==want) throw new Exception("page exists "+want); }
                        if (refp==null) throw new Exception("ref page not found");
                        object ppl = Activator.CreateInstance(T("Eplan.EplApi.DataModel.PagePropertyList"));
                        foreach (string[] kv in new string[][]{ new string[]{"DESIGNATION_PLANT",a[2]}, new string[]{"DESIGNATION_LOCATION",a[3]}, new string[]{"PAGE_COUNTER",a[4]} }) {
                            object pv=null; foreach (PropertyInfo r in ppl.GetType().GetProperties()) if (r.Name==kv[0] && r.GetIndexParameters().Length==0) pv=r.GetValue(ppl,null);
                            Call(pv,"Set",kv[1]);
                        }
                        Type dtt = T("Eplan.EplApi.DataModel.DocumentTypeManager+DocumentType");
                        object np = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Page"));
                        Call(np,"Create",prj,Enum.Parse(dtt,a.Length>5 && a[5].Length>0 ? a[5] : "Circuit"),ppl);   // optional 6th field: page type, e.g. Graphics
                        try { Set(np,"PlotFrame",Get(refp,"PlotFrame")); } catch (Exception e4) { log.Append("frame: "+e4.Message+"; "); }
                        page = np; Call(page,"LockObject");
                        log.Append("NEWPAGE "+Get(np,"Name")+"; "); ok++; break; }
                    case "IMG": {       // IMG|file|x1|y1|x2|y2  image on the current page, copied into the project (Images folder)
                        object im = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Image"));
                        Call(im,"Create",page,a[1],new PointD(D(a[2]),D(a[3])),new PointD(D(a[4]),D(a[5])),true,true);
                        log.Append("IMG "+Get(im,"FileName")+"; "); ok++; break; }
                    case "PGREN": {     // PGREN|plant|location|counter  rename the current page
                        object ppl = Activator.CreateInstance(T("Eplan.EplApi.DataModel.PagePropertyList"));
                        foreach (string[] kv in new string[][]{ new string[]{"DESIGNATION_PLANT",a[1]}, new string[]{"DESIGNATION_LOCATION",a[2]}, new string[]{"PAGE_COUNTER",a[3]} }) {
                            object pv=null; foreach (PropertyInfo r in ppl.GetType().GetProperties()) if (r.Name==kv[0] && r.GetIndexParameters().Length==0) pv=r.GetValue(ppl,null);
                            Call(pv,"Set",kv[1]);
                        }
                        Call(page,"SetName",ppl); log.Append("PGREN "+Get(page,"Name")+"; "); ok++; break; }
                    case "FUNC": {      // FUNC|x|y|lib|symbol|variant|name
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Function"));
                        Call(f,"Create",page,SV(prj,a[3],a[4],int.Parse(a[5])));
                        Set(f,"Location",new PointD(D(a[1]),D(a[2])));
                        Set(f,"Name",a[6]);
                        log.Append("FUNC "+Get(f,"Name")+" id="+f.GetType().GetMethod("ToStringIdentifier",Type.EmptyTypes).Invoke(f,null)+"; ");
                        ok++; break; }
                    case "TVIS": {
                        object o;
                        MethodInfo mi=T("Eplan.EplApi.DataModel.StorableObject").GetMethod("FromStringIdentifier",new Type[]{typeof(string)});
                        o = mi.Invoke(null,new object[]{a[1]});
                        Call(o,"LockObject"); Set(o,"VisibleName",a[2]);
                        log.Append("TVIS "+Get(o,"Name")+" / "+Get(o,"VisibleName")+"; "); ok++; break; }
                    default: throw new Exception("unknown op");
                    }
                } catch (Exception ex) { fail++; if (fail<30) log.Append("FAIL "+raw+": "+(ex.InnerException??ex).Message+"; "); }
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
