using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;

// Data cleanup for EPLAN-native device connection diagrams. Target = s7/target.txt, ops = s8/clean_ops.txt (ids from fdump2 of the SAME session)
//   NAME|id|newFullName              Function.Name (DT + ":" + connection designation)
//   PLUG|id|value                    FUNC_PLCPLUG_DESIGNATION_MANUAL ("" clears)
//   CDESC|id|value                   FUNC_CONNECTIONDESCRIPTION[1]
//   DEL|id                           Function.Remove() (only unplaced duplicates)
//   SYM1|id|lib|symbol               2-point symbol with one unused point -> 1-point symbol; the variant whose single
//                                    connection point lies where the connected point was (else restore the old symbol)
//   PINS|id                          log pins: designation, connection count, location
public class Clean
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    static object Get(object o,string p){ foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.GetIndexParameters().Length==0 && q.CanRead) return q.GetValue(o,null); throw new Exception("no prop "+p); }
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
    static object SV(object prj,string lib,string sym,int v){
        object l = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, lib});
        object s = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{l, sym});
        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
        Call(sv,"Initialize",s,v); return sv;
    }
    static object Prop(object o, string name, int idx){
        object props=Get(o,"Properties");
        foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==name && r.GetIndexParameters().Length==(idx>0?1:0)) return idx>0 ? r.GetValue(props,new object[]{idx}) : r.GetValue(props,null);
        throw new Exception("no prop "+name);
    }
    static string PStr(object pv){ try { if ((bool)Get(pv,"IsEmpty")) return ""; } catch {} return pv.ToString(); }
    static double X(object pt){ return (double)Get(pt,"X"); } static double Y(object pt){ return (double)Get(pt,"Y"); }
    static string PinInfo(object f){
        StringBuilder s = new StringBuilder();
        foreach (object p in (IEnumerable)Get(f,"Pins")) {
            int nc=0; try { nc=((Array)Get(p,"Connections")).Length; } catch {}
            string loc=""; try { object sp=Get(p,"SymbolConnPoint"); if (sp!=null) { object l=Get(sp,"Location"); loc=Math.Round(X(l),2)+","+Math.Round(Y(l),2)+"/"+Get(sp,"Direction"); } } catch {}
            s.Append("["+Get(p,"Designation")+" c="+nc+" @"+loc+"]");
        }
        return s.ToString();
    }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int ok=0, fail=0, skip=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim().ToLower();
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) if (Get(p,"ProjectLinkFilePath").ToString().ToLower()==tgt) prj = p;
            if (prj == null) throw new Exception("target project not open: "+tgt);
            foreach (string raw in File.ReadAllLines(@"D:\work\epprj\_gen\s8\clean_ops.txt", Encoding.UTF8)) {
                if (raw.Trim().Length==0 || raw.StartsWith("#")) continue;
                string[] a = raw.Split('|');
                try {
                    object o = FromId(a[1]);
                    if (o == null) throw new Exception("not found");
                    if (!Get(o,"Project").Equals(prj)) throw new Exception("object not in target project");
                    switch (a[0]) {
                    case "NAME": Call(o,"LockObject"); Set(o,"Name",a[2]); if (Get(o,"Name").ToString()!=a[2]) log.Append("NAME? "+a[2]+" -> "+Get(o,"Name")+"; "); ok++; break;
                    case "PLUG": { object pv=Prop(o,"FUNC_PLCPLUG_DESIGNATION_MANUAL",0); Call(o,"LockObject"); Call(pv,"Set",a[2]); ok++; break; }
                    case "CDESC": { object pv=Prop(o,"FUNC_CONNECTIONDESCRIPTION",1); Call(o,"LockObject"); Call(pv,"Set",a[2]); ok++; break; }
                    case "CD": { object pv=Prop(o,"FUNC_CONNECTIONDESIGNATION",1); Call(o,"LockObject"); Call(pv,"Set",a[2]); log.Append("CD "+Get(o,"Name")+"; "); ok++; break; }
                    case "DEL": {
                        if ((bool)Get(o,"IsPlaced")) throw new Exception("refuse: placed");
                        Call(o,"LockObject"); Call(o,"Remove"); ok++; break; }
                    case "PINS": log.Append(Get(o,"Name")+" "+PinInfo(o)+"; "); break;
                    case "FDEF": {     // FDEF|id|refId: take the function definition of the reference function (e.g. a 1-point DCP)
                        object rf = FromId(a[2]); object fd = Get(rf,"FunctionDefinition");
                        Call(o,"LockObject"); Set(o,"FunctionDefinition",fd);
                        if (ok<3) log.Append("FDEF "+Get(o,"Name")+" "+PinInfo(o)+"; "); ok++; break; }
                    case "VIS": {      // VIS|id|visibleName[|expectedName]: "" = take the DT from the surrounding black box
                        Call(o,"LockObject"); Set(o,"VisibleName",a[2]);
                        if (a.Length>3 && a[3].Length>0 && Get(o,"Name").ToString()!=a[3]) {
                            log.Append("VIS name "+Get(o,"Name")+" != "+a[3]+", name restored; "); Set(o,"Name",a[3]); fail++;
                        } else ok++;
                        break; }
                    case "SYM1": {
                        object conLoc=null, firstLoc=null; int ncon=0, npin=0;
                        foreach (object p in (IEnumerable)Get(o,"Pins")) {
                            npin++; int nc=0; try { nc=((Array)Get(p,"Connections")).Length; } catch {}
                            object pl=null; try { pl=Get(Get(p,"SymbolConnPoint"),"Location"); } catch {}
                            if (firstLoc==null) firstLoc=pl;
                            if (nc>0) { ncon++; conLoc=pl; }
                        }
                        if (ncon==0) conLoc=firstLoc;          // unwired pin: keep the first point
                        if (npin!=2 || ncon>1 || conLoc==null) { skip++; log.Append("skip "+Get(o,"Name")+" pins="+npin+" con="+ncon+"; "); break; }
                        object osv=Get(o,"SymbolVariant"); object osym=Get(osv,"Parent");
                        string olib=Get(Get(osym,"Parent"),"Name").ToString(), oname=Get(osv,"SymbolName").ToString(); int ovar=(int)Get(osv,"VariantNr");
                        Call(o,"LockObject");
                        int found=-1;
                        for (int v=0; v<8 && found<0; v++) {
                            try {
                                Call(o,"SetSymbolVariant",SV(prj,a[2],a[3],v),true);
                                foreach (object gp in (IEnumerable)Get(o,"GraphicalConnectionPoints")) {
                                    object l=Get(gp,"Location");
                                    if (Math.Abs(X(l)-X(conLoc))<0.01 && Math.Abs(Y(l)-Y(conLoc))<0.01) found=v;
                                }
                            } catch {}
                        }
                        if (found<0) { Call(o,"SetSymbolVariant",SV(prj,olib,oname,ovar),true); fail++; log.Append("SYM1 nomatch "+Get(o,"Name")+" restored "+oname+"/"+ovar+"; "); break; }
                        ok++; if (ok<6) log.Append("SYM1 "+Get(o,"Name")+" "+oname+"/"+ovar+" -> "+a[3]+"/"+found+" "+PinInfo(o)+"; ");
                        break; }
                    default: throw new Exception("unknown op");
                    }
                } catch (Exception ex) { fail++; if (fail<40) log.Append("FAIL "+raw+": "+(ex.InnerException??ex).Message+"; "); }
            }
        } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"fail\":"+fail+",\"skip\":"+skip+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
