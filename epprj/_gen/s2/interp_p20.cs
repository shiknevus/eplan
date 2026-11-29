using System;
using System.IO;
using System.Text;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;

public class OpsInterp20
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
            string[] lines = File.ReadAllLines(@"D:\work\epprj\_gen\s2\ops_p20.txt", Encoding.UTF8);
            object pm = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ProjectManager"));
            object prj = null;
            foreach (object p in (IEnumerable)Get(pm,"OpenProjects")) { if (Get(p,"ProjectLinkFilePath").ToString().ToLower().EndsWith("zb26_try.elk")) prj = p; }
            if (prj == null) throw new Exception("project not open");
            object page = null;
            Dictionary<string,object> strips = new Dictionary<string,object>();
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
                        string nn=""; try{ nn=Get(f,"Name").ToString(); }catch{} log.Append("PLC " + nn + " " + Call(f,"ToStringIdentifier") + "; ");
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
                    case "PROP": {
                        object o = FromId(a[1]); if (o == null) throw new Exception("not found");
                        Call(o,"LockObject");
                        object props=null; foreach (PropertyInfo q in o.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0){ props=q.GetValue(o,null); break; }
                        object pv=null; foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==a[2] && r.GetIndexParameters().Length==0){ pv=r.GetValue(props,null); break; }
                        if (pv==null) throw new Exception("no prop "+a[2]);
                        Call(pv,"Set",a.Length>3?a[3]:"");
                        break; }
                    case "FT": {
                        object o = FromId(a[1]); Call(o,"LockObject"); SetFT(o,a[2]); break; }
                    case "RMTXT": {
                        int n=0; List<object> del=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="Text") continue;
                            string c=""; try{ c=Get(pl,"Contents").ToString(); }catch{}
                            if (c.Contains(a[1])) del.Add(pl);
                        }
                        foreach (object pl in del){ Call(pl,"LockObject"); Call(pl,"Remove"); n++; }
                        log.Append("RMTXT " + a[1] + " " + n + "; "); break; }
                    case "BPGLOBAL": {
                        int n=0;
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="InterruptionPoint") continue;
                            Call(pl,"LockObject"); Set(pl,"UseLocalPropertyPlacements",false); n++;
                        }
                        log.Append("BPGLOBAL " + n + "; "); break; }
                    case "BPSCHEMA": {
                        int n=0;
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="InterruptionPoint") continue;
                            Call(pl,"LockObject");
                            object sc=Get(pl,"PropertyPlacementsSchemas"); object hit=null;
                            foreach (object x in (IEnumerable)Get(sc,"All")) if (Get(x,"Name").ToString()==a[1]) hit=x;
                            if (hit==null) throw new Exception("no schema "+a[1]);
                            Set(sc,"Selected",hit); n++;
                        }
                        log.Append("BPSCHEMA " + n + "; "); break; }
                    case "BPVIS": {
                        int n=0;
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="InterruptionPoint") continue;
                            object vn=Get(pl,"VisibleName"); string nm=Get(pl,"Name").ToString();
                            if (vn!=null && vn.ToString().Length>0) continue;
                            Call(pl,"LockObject"); Set(pl,"VisibleName", nm.StartsWith("=A01-")? nm.Substring(5): nm); n++;
                        }
                        log.Append("BPVIS " + n + "; "); break; }
                    case "SCHEMACOPY": {
                        object src=FromId(a[1]); object dst=FromId(a[2]); Call(dst,"LockObject");
                        string want=Get(Get(Get(src,"PropertyPlacementsSchemas"),"Selected"),"Name").ToString();
                        object sc=Get(dst,"PropertyPlacementsSchemas"); object hit=null;
                        foreach (object x in (IEnumerable)Get(sc,"All")) if (Get(x,"Name").ToString()==want) hit=x;
                        Set(sc,"Selected",hit); log.Append("SCHEMA "+want+"; "); break; }
                    case "PLP": {
                        // PLP|Class(Plug|PlugStrip)|lib|sym|var|x|y|name|functext
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, a[2]});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, a[3]});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        Call(sv,"Initialize",sym,int.Parse(a[4]));
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.EObjects."+a[1]));
                        Call(f,"Create",page,sv);
                        Set(f,"Location",new PointD(D(a[5]),D(a[6])));
                        if (a.Length > 7 && a[7].Length > 0) Set(f,"Name",a[7]);
                        string ft="";
                        if (a.Length > 8 && a[8].Length > 0) { try { SetFT(f,a[8]); } catch (Exception ex2) { ft=" [FT failed: "+(ex2.InnerException??ex2).Message+"]"; } }
                        string nn=""; try{ nn=Get(f,"Name").ToString(); }catch{}
                        log.Append("PLP " + nn + " " + Call(f,"ToStringIdentifier") + ft + "; ");
                        break; }
                    case "RMPLUG": {
                        int n=0; List<object> del=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            string tn=pl.GetType().Name; if (tn!="Plug" && tn!="PlugStrip") continue;
                            string nm=""; try{ nm=Get(pl,"Name").ToString(); }catch{}
                            if (nm.Contains(a[1])) del.Add(pl);
                        }
                        foreach (object pl in del){ Call(pl,"LockObject"); Call(pl,"Remove"); n++; }
                        log.Append("RMPLUG " + a[1] + " " + n + "; "); break; }
                    case "FPROBE": {
                        object o = FromId(a[1]);
                        log.Append("FPROBE " + a[1] + " name=" + Get(o,"Name") + " ");
                        try { object fd = Get(o,"FunctionDefinition"); log.Append("fdef=" + (fd==null?"null":Get(fd,"Name")+"/"+fd.GetType().Name) + " "); } catch (Exception e1) { log.Append("fdef? " + e1.Message + " "); }
                        try { object fdn = Get(o,"FunctionDefinitionName"); log.Append("fdefname=" + fdn + " "); } catch {}
                        foreach (string pn in new string[]{"FUNC_TEXT","FUNC_TYPE","FUNC_CATEGORY","FUNC_PLCADDRESS","FUNC_DEFINITIONTEXT","FUNC_ALLPINS","FUNC_COMPNAME"}) {
                            try { object props=null; foreach (PropertyInfo q in o.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0){ props=q.GetValue(o,null); break; }
                                  foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==pn && r.GetIndexParameters().Length==0){ object pv=r.GetValue(props,null); log.Append(pn+"="+Call(pv,"ToString")+" "); break; } } catch {}
                        }
                        log.Append("; "); break; }
                    case "PLUGDEF": {
                        // PLUGDEF|nameSubstr|x|y|rotRad|Justification : FUNC_TEXT from aligned BP + pin-description placement (idx10) like page 23
                        int nf=0; List<object> fl = new List<object>(); List<object[]> bps = new List<object[]>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            string tn = pl.GetType().Name;
                            if (tn=="Plug") fl.Add(pl);
                            else if (tn=="InterruptionPoint") { try { object lc=Get(pl,"Location"); bps.Add(new object[]{ Get(lc,"X"), Get(lc,"Y"), Get(pl,"VisibleName") }); } catch {} }
                        }
                        foreach (object o in fl) {
                            if (!Get(o,"Name").ToString().Contains(a[1])) continue;
                            int vn=-1; try { vn=(int)Get(Get(o,"SymbolVariant"),"VariantNr"); } catch {}
                            object lc=Get(o,"Location"); double px=(double)Get(lc,"X"), py=(double)Get(lc,"Y");
                            string txt=null;
                            foreach (object[] b in bps) { double bx=(double)b[0], by=(double)b[1];
                                bool hit = (vn==1||vn==3||vn==5||vn==7) ? (Math.Abs(by-py)<0.2 && ((vn==3||vn==7) ? bx<px : bx>px)) : (Math.Abs(bx-px)<0.2 && by<py);
                                if (hit && b[2]!=null && b[2].ToString().Length>0) { txt=b[2].ToString(); break; } }
                            if (txt==null) continue;
                            Call(o,"LockObject"); SetFT(o,txt);
                            Set(o,"UseLocalPropertyPlacements",true);
                            int i=0;
                            foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) {
                                if (i++ != 10) continue;
                                Call(pp,"LockObject");
                                Set(pp,"Location",new PointD(D(a[2]),D(a[3]))); Set(pp,"Rotation",D(a[4]));
                                PropertyInfo pj=null; foreach(PropertyInfo q in pp.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;}
                                pj.SetValue(pp, Enum.Parse(pj.PropertyType,a[5]), null);
                                Set(pp,"IsVisible",true); break;
                            }
                            nf++;
                        }
                        log.Append("PLUGDEF " + a[1] + " " + nf + "; "); break; }
                    case "VN": {
                        object o = FromId(a[1]); Call(o,"LockObject"); Set(o,"VisibleName",a[2]); break; }
                    case "SETP": {
                        // SETP|handle|PROPNAME|string value
                        object o = FromId(a[1]); Call(o,"LockObject");
                        object props=null; foreach (PropertyInfo q in o.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0){ props=q.GetValue(o,null); break; }
                        object pv=null; foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name==a[2] && r.GetIndexParameters().Length==0){ pv=r.GetValue(props,null); break; }
                        if (pv==null) throw new Exception("no prop "+a[2]);
                        try { Call(pv,"Set",a[3]); } catch (Exception e1) { MultiLangString ml=new MultiLangString(); ml.AddString(ISOCode.Language.L___, a[3]); Call(pv,"Set",ml); }
                        break; }
                    case "DUMP": {
                        object o = FromId(a[1]);
                        log.Append("DUMP " + a[1] + ": ");
                        object props=null; foreach (PropertyInfo q in o.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0){ props=q.GetValue(o,null); break; }
                        foreach (PropertyInfo r in props.GetType().GetProperties()) {
                            if (r.GetIndexParameters().Length!=0) continue;
                            if (!r.Name.StartsWith("FUNC_")) continue;
                            try { object pv=r.GetValue(props,null); bool has=true; try{ has=(bool)Call(pv,"IsEmpty")==false; }catch{}
                                  string s=""; try{ s=Call(pv,"ToString").ToString(); }catch{}
                                  if (s.Length>0 && s.Length<60 && !s.StartsWith("Eplan")) log.Append(r.Name+"="+s+"; "); } catch {}
                        }
                        break; }
                    case "PPSET": {
                        // PPSET|handle|index|x|y|rotRad|justification|visible(0/1)  -> switches the symbol to local property placements first
                        object o = FromId(a[1]); Call(o,"LockObject");
                        Set(o,"UseLocalPropertyPlacements",true);
                        int idx = int.Parse(a[2]); int i=0; bool done=false;
                        foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) {
                            if (i++ != idx) continue;
                            Call(pp,"LockObject");
                            if (a[3].Length>0) Set(pp,"Location",new PointD(D(a[3]),D(a[4])));
                            if (a[5].Length>0) Set(pp,"Rotation",D(a[5]));
                            if (a[6].Length>0) { PropertyInfo pj=null; foreach(PropertyInfo q in pp.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;} pj.SetValue(pp, Enum.Parse(pj.PropertyType,a[6]), null); }
                            if (a[7].Length>0) Set(pp,"IsVisible",a[7]=="1");
                            done=true; break;
                        }
                        if (!done) throw new Exception("no placement "+idx);
                        break; }
                    case "PROBE": {
                        object o = FromId(a[1]);
                        log.Append("PROBE " + o.GetType().Name + " local=" + Get(o,"UseLocalPropertyPlacements") + "; ");
                        object sc = Get(o,"PropertyPlacementsSchemas");
                        string sel=""; try{ sel=Get(Get(sc,"Selected"),"Name").ToString(); }catch{}
                        log.Append("selected=" + sel + " all=[");
                        foreach (object x in (IEnumerable)Get(sc,"All")) log.Append(Get(x,"Name") + ",");
                        log.Append("]; ");
                        foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) {
                            string loc="", rot="", pid="", txt="";
                            try{ object lp=Get(pp,"Location"); loc=Get(lp,"X")+","+Get(lp,"Y"); }catch{}
                            try{ rot=Get(pp,"Rotation").ToString(); }catch{}
                            try{ object dpp=Get(pp,"DisplayedProperty"); object dfn=Get(dpp,"Definition"); pid="DEF["+Get(dfn,"Name")+"/"+Get(dpp,"Index")+"] vis="+Get(pp,"IsVisible")+" just="+Get(pp,"Justification")+" bp="+Get(pp,"BasePoint"); }catch(Exception e3){ pid="?"+e3.Message; }
                            try{ txt=Get(pp,"Contents").ToString(); }catch{}
                            log.Append("PP{"+pp.GetType().Name+" loc="+loc+" rot="+rot+" id="+pid+" txt="+txt+"} ");
                        }
                        break; }
                    case "DCPFMT": {
                        // DCPFMT|handle|tmplHandle|nx|ny|nJust|dx|dy|dJust|rotRad  -> p19-style: designation + definition (function text)
                        object o = FromId(a[1]); object tm = FromId(a[2]);
                        List<object> tp = new List<object>(); foreach (object pp in (IEnumerable)Get(tm,"PropertyPlacements")) tp.Add(pp);
                        object id1 = Get(tp[1],"DisplayedProperty"); object id2 = Get(tp[2],"DisplayedProperty");
                        Call(o,"LockObject");
                        Set(o,"UseLocalPropertyPlacements",true);
                        List<object> lp = new List<object>(); foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) lp.Add(pp);
                        if (lp.Count < 3) {
                            object npp = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ContextPropertyPlacement"));
                            Call(npp,"Create",o,id2);
                            lp.Clear(); foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) lp.Add(pp);
                        }
                        if (lp.Count < 3) throw new Exception("placements " + lp.Count);
                        double rot = D(a[9]);
                        for (int k=1;k<=2;k++) {
                            object pp = lp[k]; Call(pp,"LockObject");
                            if (k==2) Set(pp,"DisplayedProperty",id2);
                            Set(pp,"Location",new PointD(D(a[k==1?3:6]),D(a[k==1?4:7])));
                            Set(pp,"Rotation",rot);
                            PropertyInfo pj=null; foreach(PropertyInfo q in pp.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;}
                            pj.SetValue(pp, Enum.Parse(pj.PropertyType,a[k==1?5:8]), null);
                            Set(pp,"IsVisible",true);
                        }
                        Call(lp[0],"LockObject"); Set(lp[0],"IsVisible",false);
                        break; }
                    case "DCPFMTALL": {
                        // DCPFMTALL|tmplHandle  -> every DCP Function on the page that still has <3 placements gets name + definition text, laid out by variant
                        object tm = FromId(a[1]);
                        List<object> tp = new List<object>(); foreach (object pp in (IEnumerable)Get(tm,"PropertyPlacements")) tp.Add(pp);
                        object id2 = Get(tp[2],"DisplayedProperty");
                        int nf=0, nft=0; List<object> fl = new List<object>(); List<object[]> bps = new List<object[]>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            string tn = pl.GetType().Name;
                            if (tn=="Function") fl.Add(pl);
                            else if (tn=="InterruptionPoint") { try { object lc=Get(pl,"Location"); bps.Add(new object[]{ Get(lc,"X"), Get(lc,"Y"), Get(pl,"VisibleName") }); } catch {} }
                        }
                        foreach (object o in fl) {
                            string sn=""; int vn=-1;
                            try { object sv=Get(o,"SymbolVariant"); vn=(int)Get(sv,"VariantNr"); sn=Get(sv,"SymbolName").ToString(); } catch {}
                            if (sn!="DCP") continue;
                            { // visible designation "-XP08:1" (EPLAN hides the device tag for API-created pins) and definition from the aligned BP
                              string fnm = Get(o,"Name").ToString(); string vis = "-" + fnm.Substring(fnm.LastIndexOf('-')+1);
                              Call(o,"LockObject"); Set(o,"VisibleName",vis);
                              if (a.Length > 2 && a[2]=="FTBP") {
                                  string cur=""; try { object props=null; foreach (PropertyInfo q in o.GetType().GetProperties()) if (q.Name=="Properties" && q.GetIndexParameters().Length==0){ props=q.GetValue(o,null); break; }
                                      foreach (PropertyInfo r in props.GetType().GetProperties()) if (r.Name=="FUNC_TEXT" && r.GetIndexParameters().Length==0){ cur=Call(r.GetValue(props,null),"ToString").ToString(); break; } } catch {}
                                  if (cur.Replace("??_??@","").Replace(";","").Trim().Length==0) {
                                      object lc=Get(o,"Location"); double px=(double)Get(lc,"X"), py=(double)Get(lc,"Y");
                                      foreach (object[] b in bps) { double bx=(double)b[0], by=(double)b[1];
                                          bool hit = (vn==1||vn==3) ? (Math.Abs(by-py)<0.2 && ((vn==1 && bx<px)||(vn==3 && bx>px))) : (Math.Abs(bx-px)<0.2 && ((vn==0 && by>py)||(vn==2 && by<py)));
                                          if (hit && b[2]!=null && b[2].ToString().Length>0) { SetFT(o,b[2].ToString()); nft++; break; } }
                                  }
                              }
                            }
                            List<object> lp = new List<object>(); foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) lp.Add(pp);
                            if (lp.Count >= 3 && Get(o,"UseLocalPropertyPlacements").ToString()=="True") continue;
                            Call(o,"LockObject");
                            Set(o,"UseLocalPropertyPlacements",true);
                            lp.Clear(); foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) lp.Add(pp);
                            if (lp.Count < 3) { object npp = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ContextPropertyPlacement")); Call(npp,"Create",o,id2);
                                lp.Clear(); foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) lp.Add(pp); }
                            if (lp.Count < 3) throw new Exception("placements " + lp.Count);
                            double nx=0,ny=0,dx=0,dy=0,rot=0; string nj="MiddleLeft", dj="MiddleLeft";
                            if (vn==1) { nx=1.5; ny=0.9; dx=1.5; dy=-1.9; nj="MiddleLeft"; dj="MiddleLeft"; }
                            else if (vn==3) { nx=-1.5; ny=0.9; dx=-1.5; dy=-1.9; nj="MiddleRight"; dj="MiddleRight"; }
                            else if (vn==0) { rot=1.5707963267949; nx=0.9; ny=-1.5; dx=-1.9; dy=-1.5; nj="MiddleRight"; dj="MiddleRight"; }
                            else { rot=1.5707963267949; nx=0.9; ny=1.5; dx=-1.9; dy=1.5; nj="MiddleLeft"; dj="MiddleLeft"; }
                            for (int k=1;k<=2;k++) {
                                object pp = lp[k]; Call(pp,"LockObject");
                                if (k==2) Set(pp,"DisplayedProperty",id2);
                                Set(pp,"Location",new PointD(k==1?nx:dx, k==1?ny:dy));
                                Set(pp,"Rotation",rot);
                                PropertyInfo pj=null; foreach(PropertyInfo q in pp.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;}
                                pj.SetValue(pp, Enum.Parse(pj.PropertyType,k==1?nj:dj), null);
                                Set(pp,"IsVisible",true);
                            }
                            Call(lp[0],"LockObject"); Set(lp[0],"IsVisible",false);
                            nf++;
                        }
                        log.Append("DCPFMTALL " + nf + "; "); break; }
                    case "LN": {
                        // LN|x0|y0|x1|y1|width
                        object ln = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Line"));
                        Call(ln,"Create",page,new PointD(D(a[1]),D(a[2])),new PointD(D(a[3]),D(a[4])));
                        if (a.Length>5 && a[5].Length>0) Set(ln,"Width",D(a[5]));
                        break; }
                    case "RMTYPE": {
                        int n=0; List<object> del=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name==a[1]) del.Add(pl);
                        foreach (object pl in del){ Call(pl,"LockObject"); Call(pl,"Remove"); n++; }
                        log.Append("RMTYPE " + a[1] + " " + n + "; "); break; }
                    case "BPFIX": {
                        // a[1]=schema name for vertical BPs (variant 1/3). All BPs: global placements + visible name.
                        int n=0, nv=0;
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="InterruptionPoint") continue;
                            Call(pl,"LockObject");
                            object vn=Get(pl,"VisibleName"); string nm=Get(pl,"Name").ToString();
                            if (vn==null || vn.ToString().Length==0) Set(pl,"VisibleName", nm.StartsWith("=A01-")? nm.Substring(5): nm);
                            int v=-1; try{ v=(int)Get(Get(pl,"SymbolVariant"),"VariantNr"); }catch{}
                            if (v==1 || v==3) {
                                Set(pl,"UseLocalPropertyPlacements",false);
                                object sc=Get(pl,"PropertyPlacementsSchemas"); object hit=null;
                                foreach (object x in (IEnumerable)Get(sc,"All")) if (Get(x,"Name").ToString()==a[1]) hit=x;
                                if (hit==null) throw new Exception("no schema "+a[1]);
                                Set(sc,"Selected",hit); nv++;
                            }
                            n++;
                        }
                        log.Append("BPFIX " + n + " vertical " + nv + "; "); break; }
                    case "TXDUMP": {
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="Text") continue;
                            object lc=Get(pl,"Location"); string c=""; try{ c=Get(pl,"Contents").ToString(); }catch{}
                            double rt=0; try{ rt=(double)Get(pl,"Rotation"); }catch{}
                            log.Append("TX{"+Call(pl,"ToStringIdentifier")+" "+Get(lc,"X")+","+Get(lc,"Y")+" rot="+rt+" '"+c+"'} ");
                        }
                        break; }
                    case "RMTXTEQ": {
                        // RMTXTEQ|text : remove Text placements whose whole content equals text
                        int n=0; List<object> del=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="Text") continue;
                            string c=""; try{ c=Get(pl,"Contents").ToString(); }catch{}
                            if (c=="??_??@"+a[1]+";" || c==a[1]) del.Add(pl);
                        }
                        foreach (object pl in del){ Call(pl,"LockObject"); Call(pl,"Remove"); n++; }
                        log.Append("RMTXTEQ " + a[1] + " " + n + "; "); break; }
                    case "TXREPL": {
                        // TXREPL|old|new : replace substring in every Text on page
                        int n=0; List<object> todo=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="Text") continue;
                            string c=""; try{ c=Get(pl,"Contents").ToString(); }catch{}
                            if (c.Contains(a[1])) { todo.Add(pl); }
                        }
                        foreach (object pl in todo) {
                            string c=Get(pl,"Contents").ToString(); int ix=c.IndexOf('@'); if (c.StartsWith("??_??@") && ix>=0) c=c.Substring(ix+1); if (c.EndsWith(";")) c=c.Substring(0,c.Length-1);
                            object lc=Get(pl,"Location"); double h=(double)Get(pl,"Height"); double rt=(double)Get(pl,"Rotation");
                            Call(pl,"LockObject"); Call(pl,"Remove");
                            object t = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Graphics.Text"));
                            Call(t,"Create",page,c.Replace(a[1],a[2]),h);
                            Set(t,"Location",lc); Set(t,"Rotation",rt); n++;
                        }
                        log.Append("TXREPL " + a[1] + " " + n + "; "); break; }
                    case "FTCLR": {
                        // FTCLR : empty FUNC_TEXT of every DCP Function on the page
                        int n=0; List<object> fl=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name=="Function") fl.Add(pl);
                        foreach (object o in fl) {
                            string sn=""; try { sn=Get(Get(o,"SymbolVariant"),"SymbolName").ToString(); } catch {}
                            if (sn!="DCP") continue;
                            Call(o,"LockObject"); SetFT(o,""); n++;
                        }
                        log.Append("FTCLR " + n + "; "); break; }
                    case "BOXDEV": {
                        // BOXDEV|x0|y0|x1|y1|name : BoxedDevice (SPECIAL/DC var0) with logical area (lower-left, upper-right) and device name
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, "SPECIAL"});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, "DC"});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        Call(sv,"Initialize",sym,0);
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.BoxedDevice"));
                        Call(f,"Create",page,sv);
                        Call(f,"SetLogicalArea",new PointD(D(a[1]),D(a[2])),new PointD(D(a[3]),D(a[4])));
                        Set(f,"Name",a[5]);
                        log.Append("BOXDEV "+Get(f,"Name")+" "+Call(f,"ToStringIdentifier")+"; ");
                        break; }
                    case "DEVPIN": {
                        // DEVPIN|var|x|y|visible : DCP terminal on a device edge, designation placement only (var3: right edge, text left of the pin)
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, "SPECIAL"});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, "DCP"});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        int vv=int.Parse(a[1]);
                        Call(sv,"Initialize",sym,vv);
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Function"));
                        Call(f,"Create",page,sv);
                        Set(f,"Location",new PointD(D(a[2]),D(a[3])));
                        Set(f,"VisibleName",a[4]);
                        Set(f,"UseLocalPropertyPlacements",true);
                        List<object> lp = new List<object>(); foreach (object pp in (IEnumerable)Get(f,"PropertyPlacements")) lp.Add(pp);
                        if (lp.Count>=2) {
                            object pp=lp[1]; Call(pp,"LockObject");
                            Set(pp,"Location",new PointD(vv==3?-1.5:1.5,0.9)); Set(pp,"Rotation",0.0);
                            PropertyInfo pj=null; foreach(PropertyInfo q in pp.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;}
                            pj.SetValue(pp, Enum.Parse(pj.PropertyType, vv==3?"MiddleRight":"MiddleLeft"), null);
                            Set(pp,"IsVisible",true);
                            Call(lp[0],"LockObject"); Set(lp[0],"IsVisible",false);
                            for (int k=2;k<lp.Count;k++){ Call(lp[k],"LockObject"); Set(lp[k],"IsVisible",false); }
                        }
                        log.Append("DEVPIN "+Get(f,"Name")+" / "+Get(f,"VisibleName")+" "+Call(f,"ToStringIdentifier")+"; ");
                        break; }
                    case "RMBPAT": {
                        // RMBPAT|x|y : remove interruption points located at (x,y)
                        double qx=D(a[1]), qy=D(a[2]); int n=0; List<object> del=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            if (pl.GetType().Name!="InterruptionPoint") continue;
                            object lc=Get(pl,"Location");
                            if (Math.Abs((double)Get(lc,"X")-qx)<0.2 && Math.Abs((double)Get(lc,"Y")-qy)<0.2) del.Add(pl);
                        }
                        foreach (object pl in del) { Call(pl,"LockObject"); Call(pl,"Remove"); n++; }
                        log.Append("RMBPAT "+qx+","+qy+" "+n+"; "); break; }
                    case "BPNEW": {
                        // BPNEW|var|x|y|name|visible : interruption point (SPECIAL/BP) with Name "=A01-<name>" and VisibleName <visible>
                        object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, "SPECIAL"});
                        object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, "BP"});
                        object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                        Call(sv,"Initialize",sym,int.Parse(a[1]));
                        object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.InterruptionPoint"));
                        Call(f,"Create",page,sv);
                        Set(f,"Location",new PointD(D(a[2]),D(a[3])));
                        Set(f,"Name","=A01-"+a[4]);
                        Set(f,"VisibleName",a.Length>5 && a[5].Length>0 ? a[5] : a[4]);
                        break; }
                    case "SMANAME": {
                        // SMANAME|dx : move the designation placement (idx 1) of single-pin SMA DCPs outward by dx mm so it clears the coax ring
                        double dx=D(a[1]); int n=0; List<object> fl=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name=="Function") fl.Add(pl);
                        foreach (object o in fl) {
                            string sn=""; int vn=-1; try { object sv=Get(o,"SymbolVariant"); sn=Get(sv,"SymbolName").ToString(); vn=(int)Get(sv,"VariantNr"); } catch {}
                            if (sn!="DCP") continue;
                            string fnm=Get(o,"Name").ToString(); string last=fnm.Substring(fnm.LastIndexOf('-')+1);
                            if (last.Contains(":") || !last.StartsWith("XP")) continue;
                            List<object> lp=new List<object>(); foreach (object pp in (IEnumerable)Get(o,"PropertyPlacements")) lp.Add(pp);
                            if (lp.Count<2) continue;
                            Call(o,"LockObject");
                            object pq=lp[1]; Call(pq,"LockObject");
                            Set(pq,"Location",new PointD(vn==1?dx:-dx,0.9));
                            PropertyInfo pj=null; foreach(PropertyInfo q in pq.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;}
                            pj.SetValue(pq, Enum.Parse(pj.PropertyType, vn==1?"MiddleLeft":"MiddleRight"), null);
                            n++;
                        }
                        log.Append("SMANAME "+n+"; "); break; }
                    case "SMACDP": {
                        // SMACDP|variant : every DCP whose last name part has no ':' (single-pin SMA connectors) gets a coax connection-definition point (SPECIAL/CDPCPKOAX) at the same location, like page 18
                        int sv0=int.Parse(a[1]); int n=0; List<object> fl=new List<object>(); List<double[]> have=new List<double[]>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            string tn=pl.GetType().Name;
                            if (tn=="Function") fl.Add(pl);
                            else if (tn=="ConnectionDefinitionPoint") { object lc=Get(pl,"Location"); have.Add(new double[]{(double)Get(lc,"X"),(double)Get(lc,"Y")}); }
                        }
                        foreach (object o in fl) {
                            string sn=""; try { sn=Get(Get(o,"SymbolVariant"),"SymbolName").ToString(); } catch {}
                            if (sn!="DCP") continue;
                            string fnm=Get(o,"Name").ToString(); string last=fnm.Substring(fnm.LastIndexOf('-')+1);
                            if (last.Contains(":") || !last.StartsWith("XP")) continue;
                            object lc=Get(o,"Location"); double px=(double)Get(lc,"X"), py=(double)Get(lc,"Y");
                            bool dup=false; foreach (double[] h in have) if (Math.Abs(h[0]-px)<0.2 && Math.Abs(h[1]-py)<0.2) dup=true;
                            if (dup) continue;
                            object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, "SPECIAL"});
                            object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, "CDPCPKOAX"});
                            object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                            Call(sv,"Initialize",sym,sv0);
                            object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.ConnectionDefinitionPoint"));
                            Call(f,"Create",page,sv);
                            Set(f,"Location",new PointD(px,py));
                            log.Append("SMA "+last+"@"+px+","+py+" v"+Get(Get(o,"SymbolVariant"),"VariantNr")+"; "); n++;
                        }
                        log.Append("SMACDP "+n+"; "); break; }
                    case "PROPS": {
                        object o = FromId(a[1]);
                        if (a.Length>2) o = Get(o,a[2]);
                        StringBuilder sb2 = new StringBuilder();
                        foreach (PropertyInfo q in o.GetType().GetProperties()) {
                            if (q.GetIndexParameters().Length!=0) continue;
                            string v=""; try { object x=q.GetValue(o,null); v = x==null?"null":x.ToString(); } catch (Exception e2) { v="ERR"; }
                            if (v.Length>80) v=v.Substring(0,80);
                            sb2.Append(q.Name+"="+v+"; ");
                        }
                        log.Append("PROPS{"+o.GetType().Name+" "+sb2+"} "); break; }
                    case "NEAR": {
                        // NEAR|x|y|r : log every placement whose Location is within r mm
                        double qx=D(a[1]), qy=D(a[2]), qr=D(a[3]);
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            try {
                                object lc=Get(pl,"Location"); double px=(double)Get(lc,"X"), py=(double)Get(lc,"Y");
                                if (Math.Abs(px-qx)>qr || Math.Abs(py-qy)>qr) continue;
                                string sn=""; try { object sv=Get(pl,"SymbolVariant"); sn=Get(sv,"LibraryName")+"/"+Get(sv,"SymbolName")+"/"+Get(sv,"VariantNr"); } catch {}
                                string nm=""; try { nm=Get(pl,"Name").ToString(); } catch {}
                                log.Append("NEAR{"+pl.GetType().Name+" "+Call(pl,"ToStringIdentifier")+" "+px+","+py+" "+sn+" "+nm+"} ");
                            } catch {}
                        }
                        break; }
                    case "PINCONV": {
                        // PINCONV|tag|namePrefix|xDcp|yTop|pitch : replace Plug pins of strip <tag> by DCP terminals (var1, pin faces left) in ascending pin order,
                        // move the BP aligned with each old plug to the pin's new row
                        string tag=a[1]; string pre=a[2]; double xd=D(a[3]), yt=D(a[4]), pitch=D(a[5]);
                        List<object[]> plugs=new List<object[]>(); List<object> pstrips=new List<object>(); List<object[]> bps=new List<object[]>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) {
                            string tn=pl.GetType().Name;
                            if (tn=="InterruptionPoint") { object lc=Get(pl,"Location"); bps.Add(new object[]{ (double)Get(lc,"X"), (double)Get(lc,"Y"), pl }); }
                            else if (tn=="PlugStrip") { if (Get(pl,"Name").ToString().EndsWith("-"+tag)) pstrips.Add(pl); }
                            else if (tn=="Plug") {
                                string nm=Get(pl,"Name").ToString(); int ic=nm.LastIndexOf(':'); if (ic<0) continue;
                                if (!nm.Substring(0,ic).EndsWith("-"+tag)) continue;
                                object lc=Get(pl,"Location"); plugs.Add(new object[]{ int.Parse(nm.Substring(ic+1)), (double)Get(lc,"X"), (double)Get(lc,"Y"), pl });
                            }
                        }
                        if (plugs.Count==0) throw new Exception("no plugs for "+tag);
                        // BP per old plug
                        Dictionary<int,object> bpOf=new Dictionary<int,object>();
                        foreach (object[] pg in plugs) { foreach (object[] b in bps) { if (Math.Abs((double)b[1]-(double)pg[2])<0.2 && (double)b[0]<(double)pg[1]) { bpOf[(int)pg[0]]=b[2]; break; } } }
                        foreach (object[] pg in plugs) { Call(pg[3],"LockObject"); Call(pg[3],"Remove"); }
                        foreach (object s in pstrips) { Call(s,"LockObject"); Call(s,"Remove"); }
                        int n=0, nb=0; string first="";
                        List<int> pins=new List<int>(); foreach (object[] pg in plugs) pins.Add((int)pg[0]); pins.Sort();
                        foreach (int m in pins) {
                            double ny = yt-(m-1)*pitch;
                            object lib = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolLibrary"), new object[]{prj, "SPECIAL"});
                            object sym = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.Symbol"), new object[]{lib, "DCP"});
                            object sv = Activator.CreateInstance(T("Eplan.EplApi.DataModel.MasterData.SymbolVariant"));
                            Call(sv,"Initialize",sym,1);
                            object f = Activator.CreateInstance(T("Eplan.EplApi.DataModel.Function"));
                            Call(f,"Create",page,sv);
                            Set(f,"Location",new PointD(xd,ny));
                            Set(f,"Name",pre+tag+":"+m);
                            Set(f,"VisibleName","-"+tag+":"+m);
                            Set(f,"UseLocalPropertyPlacements",true);
                            List<object> lp = new List<object>(); foreach (object pp in (IEnumerable)Get(f,"PropertyPlacements")) lp.Add(pp);
                            if (lp.Count>=2) {
                                object pp=lp[1]; Call(pp,"LockObject");
                                Set(pp,"Location",new PointD(1.5,0.9)); Set(pp,"Rotation",0.0);
                                PropertyInfo pj=null; foreach(PropertyInfo q in pp.GetType().GetProperties()) if(q.Name=="Justification"){pj=q;break;}
                                pj.SetValue(pp, Enum.Parse(pj.PropertyType,"MiddleLeft"), null);
                                Set(pp,"IsVisible",true);
                                Call(lp[0],"LockObject"); Set(lp[0],"IsVisible",false);
                                for (int k=2;k<lp.Count;k++){ Call(lp[k],"LockObject"); Set(lp[k],"IsVisible",false); }
                            }
                            if (n==0) first=Get(f,"Name")+" / "+Get(f,"VisibleName")+" lp="+lp.Count;
                            n++;
                            object bp; if (bpOf.TryGetValue(m,out bp)) { Call(bp,"LockObject"); object bl=Get(bp,"Location"); Set(bp,"Location",new PointD((double)Get(bl,"X"),ny)); nb++; }
                        }
                        log.Append("PINCONV "+tag+" plugs="+plugs.Count+" dcp="+n+" bpMoved="+nb+" first="+first+"; "); break; }
                    case "PINFIX2": {
                        // PINFIX2|map  e.g. "1:1,2:2,3:3,4:5,5:6,6:7" : DCP "-XS0n:m" -> "-AP0c:m<mark>"; mark by symbol variant: var1 (left) odd +/even -, var3 (right) odd 入/even 出
                        Dictionary<int,int> mp = new Dictionary<int,int>();
                        foreach (string kv in a[1].Split(',')) { string[] q=kv.Split(':'); mp[int.Parse(q[0])]=int.Parse(q[1]); }
                        int n=0; List<object> fl=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name=="Function") fl.Add(pl);
                        foreach (object o in fl) {
                            string fnm=Get(o,"Name").ToString(); int ia=fnm.LastIndexOf("-XS0"); if (ia<0) continue;
                            string tail=fnm.Substring(ia+1); int ic=tail.IndexOf(':'); if (ic<0) continue;
                            int cn=int.Parse(tail.Substring(2,ic-2)); int pn=int.Parse(tail.Substring(ic+1));
                            int vn=(int)Get(Get(o,"SymbolVariant"),"VariantNr");
                            bool left = (vn==1);
                            string mk = left ? (pn%2==1?"+":"-") : (pn%2==1?"入":"出");
                            string nn = fnm.Substring(0,ia)+"-AP0"+mp[cn]+":"+pn+mk;
                            Call(o,"LockObject"); Set(o,"Name",nn); Set(o,"VisibleName","-AP0"+mp[cn]+":"+pn+mk); n++;
                        }
                        log.Append("PINFIX2 " + n + "; "); break; }
                    case "PINFIX": {
                        // PINFIX : rebuild p20 DCP identifiers from location: block y0 271/217/163/109 -> AP01-04 (x=150) / AP05-08 (x=250); pin=(y0-y)/6+1; name+visible "-AP0c:<pin><mark>"
                        int n=0; List<object> fl=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name=="Function") fl.Add(pl);
                        double[] y0s = new double[]{271,217,163,109};
                        foreach (object o in fl) {
                            string sn=""; try { sn=Get(Get(o,"SymbolVariant"),"SymbolName").ToString(); } catch {}
                            if (sn!="DCP") continue;
                            object lc=Get(o,"Location"); double px=(double)Get(lc,"X"), py=(double)Get(lc,"Y");
                            int bi=-1; int pn=-1;
                            for (int i=0;i<4;i++) { double k=(y0s[i]-py)/6.0; if (k>-0.01 && k<7.01 && Math.Abs(k-Math.Round(k))<0.01) { bi=i; pn=(int)Math.Round(k)+1; } }
                            if (bi<0) throw new Exception("no block for "+px+","+py);
                            bool left = px<200; int cn = bi+1+(left?0:4);
                            string mk = left ? (pn%2==1?"+":"-") : (pn%2==1?"入":"出");
                            string vis = "-AP0"+cn+":"+pn+mk;
                            Call(o,"LockObject"); Set(o,"VisibleName",vis); n++;
                        }
                        log.Append("PINFIX " + n + "; "); break; }
                    case "VNMARK": {
                        // VNMARK : DCP "-AP0n:m" -> VisibleName "-AP0n:<mark>" (n<=4: odd +, even -; n>=5: odd 入, even 出). Name stays unique.
                        int n=0; List<object> fl=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name=="Function") fl.Add(pl);
                        foreach (object o in fl) {
                            string fnm=Get(o,"Name").ToString(); int ia=fnm.LastIndexOf("-AP0"); if (ia<0) continue;
                            string tail=fnm.Substring(ia+1); int ic=tail.IndexOf(':'); if (ic<0) continue;
                            int cn=int.Parse(tail.Substring(2,ic-2)); int pn=int.Parse(tail.Substring(ic+1));
                            string mk = cn<=4 ? (pn%2==1?"+":"-") : (pn%2==1?"入":"出");
                            Call(o,"LockObject"); Set(o,"VisibleName","-"+tail.Substring(0,ic)+":"+pn+mk); n++;
                        }
                        log.Append("VNMARK " + n + "; "); break; }
                    case "XSAP": {
                        // XSAP|from|to : rename every Function whose name contains "-from" -> "-to" (Name + VisibleName "-AP01:1")
                        int n=0; List<object> fl=new List<object>();
                        foreach (object pl in (IEnumerable)Get(page,"AllPlacements")) if (pl.GetType().Name=="Function") fl.Add(pl);
                        foreach (object o in fl) {
                            string fnm=Get(o,"Name").ToString(); if (!fnm.Contains("-"+a[1])) continue;
                            string nn=fnm.Replace("-"+a[1],"-"+a[2]);
                            Call(o,"LockObject"); Set(o,"Name",nn);
                            Set(o,"VisibleName","-"+nn.Substring(nn.LastIndexOf('-')+1));
                            n++;
                        }
                        log.Append("XSAP " + n + "; "); break; }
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
