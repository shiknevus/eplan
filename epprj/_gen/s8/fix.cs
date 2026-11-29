using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;

// Review fixes 2026-11-28. Project = s7/target.txt. Ops from s8/ops.txt (UTF-8):
//   NAME|handle|newName        set Name (Function / Terminal / InterruptionPoint)
//   VIS|handle|visibleName     set VisibleName
//   READ|handle                log Name / VisibleName
//   UPDC                       (no-op marker)
public class FixOps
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
    static object FromId(string h){ MethodInfo mi=T("Eplan.EplApi.DataModel.StorableObject").GetMethod("FromStringIdentifier",new Type[]{typeof(string)}); return mi.Invoke(null,new object[]{h}); }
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
            foreach (string raw in File.ReadAllLines(@"D:\work\epprj\_gen\s8\ops.txt", Encoding.UTF8)) {
                if (raw.Trim().Length==0 || raw.StartsWith("#")) continue;
                string[] a = raw.Split('|');
                try {
                    object o = a.Length>1 ? FromId(a[1]) : null;
                    if (a.Length>1 && o == null) throw new Exception("not found");
                    if (o != null && !Get(o,"Project").Equals(prj)) throw new Exception("object not in target project");
                    switch (a[0]) {
                    case "NAME": Call(o,"LockObject"); Set(o,"Name",a[2]); ok++; break;
                    case "VIS":  Call(o,"LockObject"); Set(o,"VisibleName",a[2]); ok++; break;
                    case "READ": log.Append(a[1]+" N="+Get(o,"Name")+" V="+Get(o,"VisibleName")+"; "); break;
                    case "SYM": {
                        object sv=Get(o,"SymbolVariant"); object sym=Get(sv,"Parent");
                        string lib=""; try { lib=Get(Get(sym,"Parent"),"Name").ToString(); } catch (Exception e1) { lib="?"+e1.Message; }
                        string main=""; try { main=Get(o,"IsMainTerminal").ToString(); } catch {}
                        string nn=""; try { nn=" N="+Get(o,"Name")+" V="+Get(o,"VisibleName"); } catch {}
                        log.Append(a[1]+" "+o.GetType().Name+" lib="+lib+" sym="+Get(sv,"SymbolName")+" var="+Get(sv,"VariantNr")+nn+" main="+main+" loc="+Get(Get(o,"Location"),"X")+","+Get(Get(o,"Location"),"Y")+"; ");
                        break; }
                    case "MAIN": Call(o,"LockObject"); Set(o,"IsMainTerminal",a[2]=="1"); ok++; break;
                    case "STAR": Call(o,"LockObject"); Set(o,"IsStarSource",a[2]=="1"); log.Append("STAR "+Get(o,"Name")+"="+Get(o,"IsStarSource")+"; "); ok++; break;   // STAR|bpHandle|1/0
                    case "MAINF": Call(o,"LockObject"); Set(o,"IsMainFunction",a[2]=="1"); ok++; break;
                    case "FTEXT": case "FREAD": {
                        object props=null;
                        object pv=null;
                        foreach (PropertyInfo q in o.GetType().GetProperties()) {
                            if (q.Name!="Properties" || q.GetIndexParameters().Length!=0) continue;
                            props=q.GetValue(o,null); if (props==null) continue;
                            foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name=="FUNC_TEXT" && r.GetIndexParameters().Length==0) { pv=r.GetValue(props,null); break; }
                            if (pv!=null) break;
                        }
                        if (pv==null) throw new Exception("no FUNC_TEXT");
                        if (a[0]=="FTEXT") { Call(o,"LockObject"); Eplan.EplApi.Base.MultiLangString ml=new Eplan.EplApi.Base.MultiLangString(); ml.AddString(Eplan.EplApi.Base.ISOCode.Language.L___, a[2]); Call(pv,"Set",ml); ok++; }
                        log.Append(a[1]+" "+Get(o,"Name")+" FT="+pv.ToString()+"; ");
                        break; }
                    case "ART": {
                        Call(o,"LockObject"); int n=0;
                        foreach (object ar in (IEnumerable)Get(o,"ArticleReferences")) { string old=Get(ar,"PartNr").ToString(); Set(ar,"PartNr",a[2]); Call(ar,"StoreToObject"); log.Append("ART "+old+" -> "+a[2]+"; "); n++; break; }
                        if (n==0) { Call(o,"AddArticleReference",a[2]); log.Append("ART add "+a[2]+"; "); }
                        string now=""; foreach (object ar in (IEnumerable)Get(o,"ArticleReferences")) now+=Get(ar,"PartNr")+" ";
                        log.Append("ART now "+now+"; "); ok++; break; }
                    case "ARTDEL": {
                        Call(o,"LockObject"); List<object> l=new List<object>();
                        foreach (object ar in (IEnumerable)Get(o,"ArticleReferences")) l.Add(ar);
                        foreach (object ar in l) { log.Append("ARTDEL "+Get(ar,"PartNr")+"; "); Call(o,"RemoveArticleReference",ar); }
                        ok++; break; }
                    case "TXT": {
                        Call(o,"LockObject");
                        Eplan.EplApi.Base.MultiLangString ml=new Eplan.EplApi.Base.MultiLangString();
                        ml.AddString(Eplan.EplApi.Base.ISOCode.Language.L_de_DE, a[2]);
                        ml.AddString(Eplan.EplApi.Base.ISOCode.Language.L_en_US, a[2]);
                        Set(o,"Contents",ml); log.Append("TXT "+Get(o,"Contents")+"; "); ok++; break; }
                    case "PSET": {
                        object pv=null;
                        foreach (PropertyInfo q in o.GetType().GetProperties()) {
                            if (q.Name!="Properties" || q.GetIndexParameters().Length!=0) continue;
                            object props=q.GetValue(o,null); if (props==null) continue;
                            foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==a[2] && r.GetIndexParameters().Length==0) { pv=r.GetValue(props,null); break; }
                            if (pv!=null) break;
                        }
                        if (pv==null) throw new Exception("no prop "+a[2]);
                        Call(o,"LockObject");
                        if (a.Length>4 && a[4]=="i") Call(pv,"Set",int.Parse(a[3]));          // PSET|handle|prop|value|i  (integer property)
                        else if (a[3]=="true"||a[3]=="false") Call(pv,"Set",a[3]=="true"); else Call(pv,"Set",a[3]);
                        log.Append(a[1]+" "+a[2]+"="+pv.ToString()+"; "); ok++; break; }
                    case "PSETI": case "PGETI": {   // PSETI|handle|prop|index|value  (indexed property, e.g. FUNC_CONNECTIONDESIGNATION 1/2)
                        object props=Get(o,"Properties"); object pv=null;
                        foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==a[2] && r.GetIndexParameters().Length==1) { pv=r.GetValue(props,new object[]{int.Parse(a[3])}); break; }
                        if (pv==null) throw new Exception("no indexed prop "+a[2]);
                        if (a[0]=="PSETI") { Call(o,"LockObject"); Call(pv,"Set",a[4]); ok++; }
                        string cur="-"; try { if (!(bool)Get(pv,"IsEmpty")) cur=pv.ToString(); } catch {}
                        log.Append(a[1]+" "+Get(o,"Name")+" "+a[2]+"["+a[3]+"]="+cur+"; "); break; }
                    case "MREAD": {
                        string s=a[1]+" "+o.GetType().Name+" N="+Get(o,"Name");
                        try { s+=" mainF="+Get(o,"IsMainFunction"); } catch {}
                        try { s+=" mainT="+Get(o,"IsMainTerminal"); } catch {}
                        log.Append(s+"; "); break; }
                    default: throw new Exception("unknown op");
                    }
                } catch (Exception ex) { fail++; if (fail<30) log.Append("FAIL "+raw+": "+(ex.InnerException??ex).Message+"; "); }
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
