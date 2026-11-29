using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;

public class OpsInterpFile
{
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
    static object SV(object prj,string l,string s,string v){
        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, l});
        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, s});
        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
        Call(sv,"Initialize",sym,int.Parse(v)); return sv; }
    static string Dump(object o){
        StringBuilder sb=new StringBuilder();
        sb.Append(o.GetType().Name+" "+Call(o,"ToStringIdentifier"));
        try{ sb.Append(" n="+Get(o,"Name")); }catch{}
        try{ PointD p=(PointD)Get(o,"Location"); sb.Append(" @"+p.X+","+p.Y); }catch{}
        try{ if(o.GetType().Name=="Text") sb.Append(" t="+Call(o,"GetDisplayString")); }catch{}
        return sb.ToString(); }
    [Start]
    public void Run()
    {
        StringBuilder log = new StringBuilder();
        int ok=0, fail=0;
        Type lsT = null; object ls = null;
        try {
            lsT = T("Eplan.EplApi.DataModel.LockingStep");
            ls = Activator.CreateInstance(lsT);
            string[] lines = File.ReadAllLines(@"D:\work\epprj\_gen\ops.txt", Encoding.UTF8);
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) { if (Get(p,"ProjectFullName").ToString().ToLower().Contains("zb26_try")) prj = p; }
            if (prj == null) throw new Exception("project not open");
            try { Call(prj,"LockObject"); } catch {}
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
                    case "LIST": {
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) { string tn=pl.GetType().Name; if (a.Length<2 || a[1].Contains(tn)) log.Append(Dump(pl)+"\n"); }
                        break; }
                    case "RM": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject"); Call(o,"Remove"); break; }
                    case "MV": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject"); Set(o,"Location",new PointD(D(a[2]),D(a[3]))); break; }
                    case "VIS": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject"); Set(o,"VisibleName",a[2]); break; }
                    case "VAR": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject"); Set(o,"SymbolVariant",SV(prj,a[2],a[3],a[4])); break; }
                    case "REN": {
                        object o = FromId(a[1]); Call(o,"LockObject"); Set(o,"Name",a[2]); break; }
                    case "TXT": {
                        object o = FromId(a[1]); Call(o,"LockObject");
                        MultiLangString ml = new MultiLangString(); ml.AddString(ISOCode.Language.L___, a[2]); Set(o,"Contents",ml); break; }
                    case "PLS": {
                        object sv = SV(prj,a[1],a[2],a[3]);
                        MethodInfo cm = T("Eplan.EplApi.DataModel.SymbolReference").GetMethod("Create", new Type[]{ sv.GetType(), page.GetType() });
                        object f = cm.Invoke(null, new object[]{ sv, page });
                        Set(f,"Location",new PointD(D(a[4]),D(a[5])));
                        if (a.Length > 6 && a[6].Length > 0) Set(f,"Name",a[6]);
                        if (a.Length > 7 && a[7].Length > 0) Set(f,"VisibleName",a[7]);
                        log.Append("PLS " + Dump(f) + "\n");
                        break; }
                    case "PL": {
                        object sv = SV(prj,a[1],a[2],a[3]);
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Function"));
                        Call(f,"Create",page,sv);
                        Set(f,"Location",new PointD(D(a[4]),D(a[5])));
                        if (a.Length > 6 && a[6].Length > 0) Set(f,"Name",a[6]);
                        if (a.Length > 7 && a[7].Length > 0) Set(f,"VisibleName",a[7]);
                        if (a.Length > 8 && a[8].Length > 0) Call(f,"AddArticleReference",a[8]);
                        log.Append("PL " + Dump(f) + "\n");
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
                        log.Append("RMG " + n + "\n"); break; }
                    default: throw new Exception("bad op");
                    }
                    ok++;
                } catch (Exception ex) { fail++; Exception ie = ex.InnerException ?? ex; log.Append("ERR[" + raw + "]: " + ie.Message + "\n"); }
            }
        } catch (Exception ex) { Exception ie = ex.InnerException ?? ex; log.Append("FATAL: " + ie.Message); }
        finally { if (ls != null) { try { lsT.GetMethod("Dispose").Invoke(ls, null); } catch {} } }
        File.WriteAllText(@"D:\work\epprj\_gen\result.txt", "ok=" + ok + " fail=" + fail + "\n" + log.ToString(), new UTF8Encoding(false));
    }
}
