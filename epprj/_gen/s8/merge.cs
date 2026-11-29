using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.Graphics;

// Ports changes from another copy into the target project (s7/target.txt); ops in s8/merge_ops.txt.
// Objects are found by page + position (+ name), so no session ids are needed.
//   PGDESC|page|rawMultiLang            page description (PAGE_NOMINATIOMN)
//   FNAME|page|x|y|oldName|newName      rename the placed function at x/y
//   BPSET|page|x|y|oldName|newName|visible|star(0/1)|sortCode(-1 = leave)
//   BPDEL|page|x|y|name                 delete an interruption point
//   JDEL|page|x|y|symbolName            delete a plain symbol reference (e.g. a T junction) at x/y
//   TEXT|page|x|y|height|rawMultiLang   new graphical text
//   ARTDESC|partNr|descr1|orderNr|manufacturer   project article data (created from master data / by hand if missing)
//   ARTREF|function|oldPartNr|newPartNr
//   FPROP|function|FUNC_TECHNICAL_CHARACTERISTIC|value
//   JBAR|terminal|value                 FUNC_TERMINAL_JUMPERBAR
//   CPROP|endA|endB|designation|wirenumber|crosssection   connection between two pins ("Func:Pin" names as in CONNECTION_SOURCE)
public class Merge
{
    static string Esc(string s){ return (s??"").Replace("\\","/").Replace("\"","'").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }
    static bool Near(PointD p, string x, string y){ return Math.Abs(p.X-double.Parse(x))<0.06 && Math.Abs(p.Y-double.Parse(y))<0.06; }
    static MultiLangString ML(string raw){ var m=new MultiLangString(); m.SetAsString(raw); return m; }
    static string V(object o){ try { return o==null?"":o.ToString(); } catch { return ""; } }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}";
        StringBuilder log = new StringBuilder(); int ok=0, fail=0;
        using (new LockingStep())
        {
            try {
                string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim();
                Project prj = new ProjectManager().OpenProjects.FirstOrDefault(p=>string.Equals(p.ProjectLinkFilePath,tgt,StringComparison.OrdinalIgnoreCase));
                if (prj==null) throw new Exception("target project not open: "+tgt);
                var pages = prj.Pages.ToDictionary(p=>p.Name);
                var finder = new DMObjectsFinder(prj);
                Function[] funcs = finder.GetFunctions(null);
                InterruptionPoint[] bps = finder.GetInterruptionPoints(null);
                foreach (string raw in File.ReadAllLines(@"D:\work\epprj\_gen\s8\merge_ops.txt", Encoding.UTF8)) {
                    if (raw.Trim().Length==0 || raw.StartsWith("#")) continue;
                    string[] a = raw.Split('|');
                    try {
                        switch (a[0]) {
                        case "PGDESC": { Page pg=pages[a[1]]; pg.LockObject(); pg.Properties.PAGE_NOMINATIOMN=ML(a[2]); ok++; break; }
                        case "FNAME": {
                            var m = funcs.Where(f=>f.IsPlaced && f.Page!=null && f.Page.Name==a[1] && f.Name==a[4] && Near(f.Location,a[2],a[3])).ToArray();
                            if (m.Length!=1) throw new Exception("matches "+m.Length);
                            m[0].LockObject(); m[0].Name=a[5];
                            if (m[0].Name!=a[5]) throw new Exception("name now "+m[0].Name);
                            ok++; break; }
                        case "BPSET": {
                            var m = bps.Where(b=>b.IsValid && b.Page!=null && b.Page.Name==a[1] && b.Name==a[4] && Near(b.Location,a[2],a[3])).ToArray();
                            if (m.Length!=1) throw new Exception("matches "+m.Length);
                            var bp=m[0]; bp.LockObject();
                            if (bp.Name!=a[5]) { bp.Name=a[5]; bp.VisibleName=a[6]; }
                            bp.IsStarSource = a[7]=="1";
                            if (a[8]!="-1" && a[8].Length>0) bp.Properties.INTERRUPTIONPOINT_SORT_CODE=int.Parse(a[8]);
                            ok++; break; }
                        case "BPDEL": {
                            var m = bps.Where(b=>b.IsValid && b.Page!=null && b.Page.Name==a[1] && b.Name==a[4] && Near(b.Location,a[2],a[3])).ToArray();
                            if (m.Length!=1) throw new Exception("matches "+m.Length);
                            log.Append("BPDEL "+a[1]+" "+a[4]+" gc="+m[0].GraphicalConnections.Length+"; ");
                            m[0].LockObject(); m[0].Remove(); ok++; break; }
                        case "JDEL": {
                            var m = pages[a[1]].AllPlacements.OfType<SymbolReference>().Where(s=>s.GetType()==typeof(SymbolReference) && s.SymbolVariant!=null
                                      && s.SymbolVariant.SymbolName==a[4] && Near(s.Location,a[2],a[3])).ToArray();
                            if (m.Length!=1) throw new Exception("matches "+m.Length);
                            log.Append("JDEL gc="+m[0].GraphicalConnections.Length+"; ");
                            m[0].LockObject(); m[0].Remove(); ok++; break; }
                        case "SYM": {      // SYM|page|x|y|symbolName|variant : copy of a plain symbol reference already on the page (corner, T node)
                            var model = pages[a[1]].AllPlacements.OfType<SymbolReference>().FirstOrDefault(s=>s.GetType()==typeof(SymbolReference) && s.SymbolVariant!=null
                                      && s.SymbolVariant.SymbolName==a[4]);
                            if (model==null) throw new Exception("no model symbol on page");
                            var sv = new Eplan.EplApi.DataModel.MasterData.SymbolVariant(model.SymbolVariant.Parent, int.Parse(a[5]));
                            var sr = new SymbolReference(); sr.Create(pages[a[1]], sv);
                            sr.Location = new PointD(double.Parse(a[2]), double.Parse(a[3])); ok++; break; }
                        case "TEXT": {
                            var t = new Text(); t.Create(pages[a[1]], ML(a[5]), double.Parse(a[4]));
                            t.Location = new PointD(double.Parse(a[2]), double.Parse(a[3])); ok++; break; }
                        case "ARTDESC": {
                            Article art = null;
                            foreach (var f in funcs) foreach (var ar in f.ArticleReferences) if (ar.PartNr==a[1] && art==null) art=ar.Article;
                            if (art==null) { art=new Article(prj,a[1],"1"); bool md=art.LoadFromMasterdata(); log.Append("new article "+a[1]+" from masterdata="+md+"; "); }
                            art.LockObject();
                            art.Properties.ARTICLE_DESCR1=ML("??_??@"+a[2]+";");
                            art.Properties.ARTICLE_ORDERNR=a[3];
                            if (a.Length>4 && a[4].Length>0) art.Properties.ARTICLE_MANUFACTURER=a[4];
                            ok++; break; }
                        case "ARTREF": {
                            var f = funcs.Single(x=>x.IsMainFunction && x.IsPlaced && x.Name==a[1]);
                            var refs = f.ArticleReferences;
                            if (refs.Length!=1 || refs[0].PartNr!=a[2]) throw new Exception("refs "+refs.Length+" "+(refs.Length>0?refs[0].PartNr:""));
                            f.LockObject(); refs[0].PartNr=a[3]; refs[0].StoreToObject(); ok++; break; }
                        case "FPROP": {
                            var f = funcs.Single(x=>x.IsMainFunction && x.IsPlaced && x.Name==a[1]);
                            f.LockObject();
                            if (a[2]=="FUNC_TECHNICAL_CHARACTERISTIC") f.Properties.FUNC_TECHNICAL_CHARACTERISTIC=a[3]; else throw new Exception("prop not supported");
                            ok++; break; }
                        case "JBAR": {
                            var m = finder.GetTerminals(null).Where(t=>t.Name==a[1] && t.IsMainTerminal).ToArray();
                            if (m.Length!=1) throw new Exception("matches "+m.Length);
                            m[0].LockObject(); m[0].Properties.FUNC_TERMINAL_JUMPERBAR=int.Parse(a[2]); ok++; break; }
                        case "CPROP": {
                            var m = finder.GetConnections(null).Where(c=>{ string s=V(c.Properties.CONNECTION_SOURCE), d=V(c.Properties.CONNECTION_DESTINATION);
                                        return (s==a[1]&&d==a[2])||(s==a[2]&&d==a[1]); }).ToArray();
                            if (m.Length!=1) throw new Exception("matches "+m.Length);
                            var c0=m[0]; c0.LockObject();
                            c0.Properties.CONNECTION_DESIGNATION=a[3]; c0.Properties.CONNECTION_WIRENUMBER=a[4]; c0.Properties.CONNECTION_WIRECROSSSECTION=a[5];
                            ok++; break; }
                        default: throw new Exception("unknown op");
                        }
                    } catch (Exception ex) { fail++; log.Append("FAIL "+raw.Substring(0,Math.Min(raw.Length,90))+": "+(ex.InnerException??ex).Message+"; "); }
                }
            } catch (Exception ex) { fail++; log.Append("ERR "+(ex.InnerException??ex).Message); }
        }
        File.WriteAllText(rp, "{\"ok\":"+ok+",\"fail\":"+fail+",\"log\":\""+Esc(log.ToString())+"\"}", new UTF8Encoding(false));
    }
}
