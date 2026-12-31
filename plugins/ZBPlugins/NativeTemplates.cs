using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using System.Xml.Linq;

namespace ZBPlugins {
    // The setting layout comes from an export made in P8 2026.0.3.
    // Only rebuild from intact consecutive report pages, never from a guessed page range.
    internal static class NativeTemplates {
        internal const string Id="ZBReportTemplates",Title="补建报表模板";
        const string Root="FormGeneratorGui.Templates.";
        const string Available="可安装";
        static string Key(XElement n){return (string)n.Attribute("name");}
        static string Prefix(XElement n){return Root+Key(n.Parent)+"."+Key(n)+".";}
        static string Get(XElement n,string name){return n.Elements("Setting").Single(x=>Key(x)==name).Value;}
        static void Set(XElement n,string name,string value){
            n.Elements("Setting").Single(x=>Key(x)==name).Element("Val").Value=value??"";
        }
        static string Parent(Page page) {return ToolRules.PageParent(page.Name);}
        static XElement Entry(XElement sample,Page page,int i,ISet<string> names) {
            var b=page.ReportBlock;
            ToolUi.Require(!String.IsNullOrWhiteSpace(b.FormName) && String.IsNullOrEmpty(b.Action),
                "缺少表格或含附加动作，请用原生报表对话框核对 "+page.Name);
            string name=b.FilterSchemaName;
            if(String.IsNullOrWhiteSpace(name))name=ToolRules.FileName(b.Type+"_"+page.Name);
            string basis=name;
            for(int suffix=2;!names.Add(name);suffix++)name=basis+"_"+suffix;
            var n=new XElement(sample);
            n.SetAttributeValue("name",i);
            Set(n,"Order",i.ToString(CultureInfo.InvariantCulture));
            Set(n,"Name",name);Set(n,"StartPage",page.Name);Set(n,"FormName",b.FormName);
            Set(n,"AutoDescribe",b.IsAutomaticPageDescription?"1":"0");
            Set(n,"PageDescription",b.ManualPageDescription.ToString());Set(n,"Action",b.Action);
            Set(n,"FilterSchemeName",b.FilterSchemaName);Set(n,"FilterSchemeData",b.FilterSchemaData);
            Set(n,"SortSchemeName",b.SortSchemaName);Set(n,"SortSchemeData",b.SortSchemaData);
            Set(n,"SubFilterSchemeName",b.FunctionFilterSchemaName);Set(n,"SubFilterSchemeData",b.FunctionFilterSchemaData);
            Set(n,"SubSortSchemeName",b.FunctionSortSchemaName);Set(n,"SubSortSchemeData",b.FunctionSortSchemaData);
            return n;
        }
        static string Fingerprint(Page page) {
            var b=page.ReportBlock;
            return String.Join("\t",Parent(page),b.Type,b.FormName,b.ManualPageDescription.ToString(),
                b.IsAutomaticPageDescription,b.FilterSchemaName,b.FilterSchemaData,b.SortSchemaName,b.SortSchemaData,
                b.FunctionFilterSchemaName,b.FunctionFilterSchemaData,b.FunctionSortSchemaName,b.FunctionSortSchemaData,b.Action);
        }
        internal sealed class Plan {
            internal XDocument Xml;
            internal List<string[]> Rows=new List<string[]>();
            internal List<ReportFields.Entry> Fields;
            internal int Pages;
            internal string Issue="";
            internal string OnlyType;
            internal int Pending {get{return Rows.Count(r=>r.Last()==Available);}}
            internal bool Ready {get{return Issue=="" && Pending>0;}}
        }
        static bool Equal(ProjectSettings s,XElement e) {
            foreach(var a in e.Elements("Setting")) {
                string k=Prefix(e)+Key(a);
                if(!s.ExistSetting(k))return false;
                string v;
                switch((string)a.Attribute("type")){
                    case "mlstring":v=s.GetMultiLangStringSetting(k,0).ToString();break;
                    case "bool":v=s.GetBoolSetting(k,0)?"1":"0";break;
                    case "string":v=s.GetStringSetting(k,0);break;
                    default:v=s.GetNumericSetting(k,0).ToString(CultureInfo.InvariantCulture);break;
                }
                if((v??"")!=a.Value)return false;
            }
            return true;
        }
        static string Existing(ProjectSettings s,XDocument doc) {
            int present=0;
            var nodes=doc.Descendants("LEV3").ToDictionary(Prefix);
            foreach(var group in doc.Descendants("LEV2")) {
                int limit=Math.Max(256,group.Elements("LEV3").Count());
                for(int i=1;i<=limit;i++) {
                    string pre=Root+Key(group)+"."+i+".";
                    if(!s.ExistSetting(pre+"StartPage")&&!s.ExistSetting(pre+"Name"))continue;
                    XElement node;
                    if(!nodes.TryGetValue(pre,out node)||!Equal(s,node))return "已有其他模板，请在原生报表对话框核对。";
                    present++;
                }
            }
            return present==0?"":present==nodes.Count?"模板已齐全，无需重复写入。":"只发现部分模板，请在原生报表对话框核对。";
        }
        internal static Plan Inspect(Project p,string onlyType=null) {
            var result=new Plan{OnlyType=onlyType};
            var groups=new XElement("LEV1",new XAttribute("name","Templates"));
            result.Xml=new XDocument(new XElement("Settings",new XAttribute("format","2"),
                new XElement("CAT",new XAttribute("name","PROJECT"),
                    new XElement("MOD",new XAttribute("name","FormGeneratorGui"),groups))));
            XElement sample;
            using(var src=ToolRules.Resource("ReportDefaults.xml"))sample=XElement.Load(src);
            var reports=p.Pages.Where(g=>g.ReportBlock!=null && DocumentTypeManager.IsEvaluationPage(g.ReportBlock.Type) &&
                (onlyType==null || g.ReportBlock.Type.ToString()==onlyType)).ToArray();
            result.Pages=reports.Length;
            if(reports.Length==0) {
                result.Issue="未找到带原生报表块的报表页。";return result;
            }
            var eligible=new HashSet<string>();
            using(var settings=new ProjectSettings(p)) {
                foreach(var category in reports.GroupBy(g=>g.ReportBlock.Type).OrderBy(c=>c.Key.ToString())) {
                    string type=category.Key.ToString();
                    var level=new XElement("LEV2",new XAttribute("name","PxfForm_"+type.ToUpperInvariant()));
                    var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var rows=new List<string[]>();
                    string issue="";
                    foreach(var match in category.GroupBy(Fingerprint)) {
                        CommandHost.Checkpoint();
                        // An ambiguous run protects its whole native type, not other types.
                        var pages=match.ToList();
                        var first=pages[0];var block=first.ReportBlock;
                        string name=block.FilterSchemaName??"";
                        for(int j=1;j<pages.Count;j++) {
                            if(!ToolRules.NextPage(pages[j-1].Name,pages[j].Name))
                                issue="同类模板页号不连续 "+pages[j-1].Name+" → "+pages[j].Name;
                        }
                        if(String.IsNullOrWhiteSpace(block.FormName) || block.FormName.Contains(";") || !String.IsNullOrEmpty(block.Action))
                            issue="同类报表缺少表格、含多张子表或附加动作，请在原生报表中核对";
                        if(issue=="") {
                            var entry=Entry(sample,first,rows.Count+1,names);
                            level.Add(entry);name=Get(entry,"Name");
                        }
                        rows.Add(new[]{type,name,first.Name,pages.Count.ToString(),block.FormName??"",
                            block.FilterSchemaName??"",block.SortSchemaName??""});
                    }
                    if(issue=="")issue=Existing(settings,new XDocument(new XElement(level)));
                    if(issue=="") {
                        groups.Add(level);
                        foreach(var page in category)eligible.Add(page.Name);
                    }
                    foreach(var row in rows)result.Rows.Add(row.Concat(new[]{issue==""?Available:issue}).ToArray());
                }
            }
            if(result.Pending==0)result.Issue="没有可安全补建的模板，已有模板和无法确认的类型均已保留。";
            var before=ReportFields.Stored(p).ToDictionary(e=>e.Identity);
            result.Fields=ReportFields.Capture(p).Where(f=>!before.ContainsKey(f.Identity) && eligible.Contains(f.PageName)).ToList();
            return result;
        }

        internal static void Install(Project p,Plan plan) {
            ToolUi.Writable(p);
            var fresh=Inspect(p,plan.OnlyType);
            ToolUi.Require(plan.Ready && fresh.Ready && plan.Pages==fresh.Pages &&
                plan.Rows.Select(r=>String.Join("\t",r)).SequenceEqual(fresh.Rows.Select(r=>String.Join("\t",r))) &&
                XNode.DeepEquals(fresh.Xml.Root,plan.Xml.Root) &&
                plan.Fields.Select(f=>f.Identity+"\t"+f.Text).SequenceEqual(fresh.Fields.Select(f=>f.Identity+"\t"+f.Text)),
                "模板或页属性已变化，请重新预览。");
            CommandHost.FinishSettings(()=>Persist(p,fresh));
        }
        static void Persist(Project p,Plan fresh) {
            string dir=PdfOutput.DirectoryFor(p.ProjectLinkFilePath);
            Directory.CreateDirectory(dir);
            string file=ToolRules.NewPath(dir,p.ProjectName+"_报表模板")+".xml";
            using(var target=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))fresh.Xml.Save(target);
            // ProjectSettings is not part of the page undo buffer. Do not replace user templates.
            using(var s=new ProjectSettings(p)) {
                ToolUi.Require(Existing(s,fresh.Xml)=="","请重新核对已有模板。");
                using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    ToolUi.Require(XNode.DeepEquals(XDocument.Load(input).Root,fresh.Xml.Root),"输出的模板内容有变。");
                    s.ReadSettings(file);
                }
                ToolUi.Require(fresh.Xml.Descendants("LEV3").All(n=>Equal(s,n)),
                    "模板写入后有字段未通过核对，请在报表对话框检查。");
            }
            if(fresh.Fields.Count!=0)ReportFields.Save(p,fresh.Fields);
            Module.Log("模板已回读 "+file);
        }
        internal static string Run(Project p,SelectionSet ss) {
            var plan=CommandHost.Read(Title,()=>Inspect(p));
            if(plan.Rows.Count==0)return plan.Issue;
            var choices=plan.Rows.Where(r=>r.Last()==Available).Select(r=>r[0]).Distinct().ToArray();
            if(choices.Length>1 && !p.IsReadOnly) {
                const string all="全部可安装的类型";
                var options=ToolUi.Options(ToolUi.Caption(p.ProjectName,Title),
                    "可以按报表类型分批补建。每类模板一起安装，已存在或有歧义的类型保持原样。下一步可核对模板与起始页。",
                    new ToolUi.Input("报表类型",all,choices:new[]{all}.Concat(choices).ToArray()));
                if(options==null)return null;
                if(options[0]!=all)plan=CommandHost.Read(Title,()=>Inspect(p,options[0]));
            }
            string msg="从 "+plan.Pages+" 页读取 "+plan.Rows.Count+" 组，"+plan.Pending+" 组可安装。";
            if(plan.Ready)msg+="登记 "+plan.Fields.Count+" 项新页属性。仅写入可安装的类型，XML 保存至 doc\\output。\r\n"+
                "不重建报表页。请先核对起始页和筛选方案。工程设置无法用页面撤销恢复。";
            else msg+=plan.Issue+"\r\n需要维护补充字段时使用“报表页属性”。";
            var ids=ToolUi.Preview(p,Title,msg,new[]{"类型","模板名","起始页","页数","表格","筛选方案","排序方案","状态"},
                plan.Rows,i=>plan.Ready && plan.Rows[i].Last()==Available && !p.IsReadOnly,"安装模板并登记",true,true);
            if(ids.Length==0)return null;
            CommandHost.Run(Title,job=>{
                job.Report("正在复核并安装报表模板");
                Install(p,plan);
                return true;
            });
            return "已核对 "+plan.Pending+" 个原生报表模板，新增登记 "+plan.Fields.Count+" 项页属性。"+
                "\r\n现有报表页未刷新。输出目录\r\n"+PdfOutput.DirectoryFor(p.ProjectLinkFilePath);
        }
    }
    public sealed class NativeTemplatesAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=NativeTemplates.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(NativeTemplates.Title,NativeTemplates.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
