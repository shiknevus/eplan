using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;

public class OpsInterp4
{
    static string Esc(string s){ return (s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," "); }
    static Dictionary<string,Type> tc = new Dictionary<string,Type>();
    static Type T(string n){ Type t; if (tc.TryGetValue(n,out t)) return t; foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ t=a.GetType(n,false); if(t!=null){tc[n]=t;return t;} } throw new Exception("type "+n); }
    static object Get(object o,string p){ return o.GetType().GetProperty(p).GetValue(o,null); }
    static void Set(object o,string p,object v){ PropertyInfo pi=null; foreach(PropertyInfo q in o.GetType().GetProperties()) if(q.Name==p && q.CanWrite){pi=q;break;} if(pi==null) throw new Exception("no setter "+p); pi.SetValue(o,v,null); }
    static object Call(object o,string m,params object[] args){
        foreach (MethodInfo mi in o.GetType().GetMethods()){
            if (mi.Name!=m) continue; ParameterInfo[] ps=mi.GetParameters(); if(ps.Length!=args.Length) continue;
            bool okk=true; for(int i=0;i<ps.Length;i++){ if(args[i]!=null && !ps[i].ParameterType.IsAssignableFrom(args[i].GetType())){okk=false;break;} }
            if(okk) return mi.Invoke(o,args);
        }
        throw new Exception("no method "+m+"/"+args.Length+" on "+o.GetType().Name);
    }
    static object FromId(string h){ MethodInfo mi=T("Eplan.EplApi.DataModel.StorableObject").GetMethod("FromStringIdentifier",new Type[]{typeof(string)}); return mi.Invoke(null,new object[]{h}); }
    static double D(string s){ return double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }
    static void SetFT(object f, string text){
        object props=null;
        foreach (PropertyInfo q in f.GetType().GetProperties()) {
            if (q.Name!="Properties" || q.GetIndexParameters().Length!=0) continue;
            object p=q.GetValue(f,null); if (p==null) continue;
            foreach (PropertyInfo r in p.GetType().GetProperties()) if (r.Name=="FUNC_TEXT" && r.GetIndexParameters().Length==0){ props=p; break; }
            if (props!=null) break;
        }
        if (props==null) throw new Exception("no FUNC_TEXT");
        object pv=null; foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name=="FUNC_TEXT" && r.GetIndexParameters().Length==0){ pv=r.GetValue(props,null); break; }
        MultiLangString ml=new MultiLangString(); ml.AddString(ISOCode.Language.L___, text);
        Call(pv,"Set",ml);
    }
    [Start]
    public void Run()
    {
        StringBuilder log = new StringBuilder();
        int ok=0, fail=0;
        IDisposable ls = null;
        try {
            ls = (IDisposable)Activator.CreateInstance(T("Eplan.EplApi.DataModel.LockingStep"));
            string[] lines = File.ReadAllLines(@"D:\work\epprj\_gen\ops.txt", Encoding.UTF8);
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) { if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith("zb26_try.elk")) prj = p; }
            if (prj == null) throw new Exception("project not open");
            object page = null;
            foreach (string raw in lines)
            {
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
                        Call(page,"LockObject");
                        break; }
                    case "RM": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject"); Call(o,"Remove"); break; }
                    case "MV": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject"); Set(o,"Location",new PointD(D(a[2]),D(a[3]))); break; }
                    case "REN": {
                        object o = FromId(a[1]); Call(o,"LockObject"); Set(o,"Name",a[2]); break; }
                    case "PL": {
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, a[1]});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, a[2]});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        Call(sv,"Initialize",sym,int.Parse(a[3]));
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Function"));
                        Call(f,"Create",page,sv);
                        Set(f,"Location",new PointD(D(a[4]),D(a[5])));
                        if (a.Length > 6 && a[6].Length > 0) Set(f,"Name",a[6]);
                        if (a.Length > 7 && a[7].Length > 0) SetFT(f,a[7]);
                        log.Append("PL " + Get(f,"Name") + " " + Call(f,"ToStringIdentifier") + "; ");
                        break; }
                    case "TX": {
                        object t = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Text"));
                        Call(t,"Create",page,a[4],D(a[3]));
                        Set(t,"Location",new PointD(D(a[1]),D(a[2])));
                        break; }
                    case "RMG": {
                        int n=0; List<object> del=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            string tn = pl.GetType().Name;
                            if (tn=="Text" || tn=="Rectangle" || tn=="Line") del.Add(pl);
                        }
                        foreach (object pl in del){ Call(pl,"LockObject"); Call(pl,"Remove"); n++; }
                        log.Append("RMG " + n + "; "); break; }
                    case "PLC": {
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, a[2]});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, a[3]});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        Call(sv,"Initialize",sym,int.Parse(a[4]));
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel."+a[1]));
                        Call(f,"Create",page,sv);
                        Set(f,"Location",new PointD(D(a[5]),D(a[6])));
                        if (a.Length > 7 && a[7].Length > 0) Set(f,"Name",a[7]);
                        log.Append("PLC " + Get(f,"Name") + " " + Call(f,"ToStringIdentifier") + "; ");
                        break; }
                    case "LB": {
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, "SPECIAL"});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, "SC"});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        Call(sv,"Initialize",sym,0);
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.LocationBox"));
                        Call(f,"Create",page,sv);
                        Call(f,"SetLogicalArea",new PointD(D(a[1]),D(a[2])),new PointD(D(a[3]),D(a[4])));
                        break; }
                    case "AREA": {
                        object o = FromId(a[1]); Call(o,"LockObject");
                        Call(o,"SetLogicalArea",new PointD(D(a[2]),D(a[3])),new PointD(D(a[4]),D(a[5])));
                        break; }
                    case "TXR": {
                        object t = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Text"));
                        Call(t,"Create",page,a[5],D(a[3]));
                        Set(t,"Location",new PointD(D(a[1]),D(a[2])));
                        Set(t,"Rotation",D(a[4]));
                        break; }
                    default: throw new Exception("bad op");
                    }
                    ok++;
                } catch (Exception ex) { fail++; Exception ie = ex.InnerException ?? ex; log.Append("ERR[" + raw + "]: " + ie.Message + "; "); }
            }
        } catch (Exception ex) { Exception ie = ex.InnerException ?? ex; log.Append("FATAL: " + ie.Message); }
        finally { if (ls != null) ls.Dispose(); }
        File.WriteAllText(@"{{RESULT_PATH}}", "{\"ok\":" + ok + ",\"fail\":" + fail + ",\"log\":\"" + Esc(log.ToString()) + "\"}", new UTF8Encoding(false));
    }
}
