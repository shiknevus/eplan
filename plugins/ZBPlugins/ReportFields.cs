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
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins {
    // Native report templates keep forms, filters and starts, but rebuilding a page
    // drops its supplementary fields. Match the complete report identity before filling a blank.
    internal static class ReportFields {
        internal const string Id="ZBReportFields", Title="报表页属性";
        const string PathKey="ZBPlugins.ReportPages.FieldsV1";
        internal sealed class Entry {
            internal string PageName, Form, Filter, Text, State, Current;
            internal int Index, Property=11901;
            internal Page Target;
            internal string Identity { get {return String.Join("\t",PageName,Form,Filter,Property,Index); } }
            internal string[] Cells() {
                return new[]{PageName,Form,Filter,Property+" ["+Index+"]",Current??"",Text,State};
            }
        }
        static string Read(Page g,int index,int property=11901) {
            return ToolUi.Value(()=>g.Properties[property,index].ToString());
        }
        internal static List<Entry> Capture(Project project) {
            var list=new List<Entry>();
            foreach(var g in project.Pages.Where(g=>g.ReportBlock!=null)) {
                CommandHost.Checkpoint();
                var b=g.ReportBlock;
                foreach(int property in new[]{11901,11091}) {
                    foreach(int index in g.Properties[property].Indexes) {
                        string value=Read(g,index,property);
                        if(!ToolRules.ReportField(property,index,value))continue;
                        list.Add(new Entry{PageName=g.Name,Form=b.FormName??"",Filter=b.FilterSchemaName??"",
                            Property=property,Index=index,Text=value,Target=g,Current=value,
                            State=property==11901?"补充字段":"块属性格式"});
                    }
                }
            }
            return list;
        }
        static string Serialize(IEnumerable<Entry> entries) {
            return new XElement("pages",entries.OrderBy(r=>r.Identity,StringComparer.Ordinal).Select(r=>
                new XElement("f",new XAttribute("page",r.PageName),new XAttribute("form",r.Form),
                    new XAttribute("filter",r.Filter),new XAttribute("i",r.Index),new XAttribute("k",r.Property),r.Text))).ToString(SaveOptions.DisableFormatting);
        }
        static string LoadXml(Project project) {
            using(var ps=new ProjectSettings(project))
                return ps.ExistSetting(PathKey)?ps.GetStringSetting(PathKey,0):"";
        }
        internal static List<Entry> Stored(Project project) {
            var xml=LoadXml(project);
            if(String.IsNullOrEmpty(xml))return new List<Entry>();
            using(var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4*1024*1024})) {
                var root=XElement.Load(reader);
                ToolUi.Require(root.Name=="pages","工程报表页属性格式不符。");
                var rows=root.Elements("f").Select(n=>new Entry {
                    PageName=(string)n.Attribute("page"), Form=(string)n.Attribute("form"),
                    Filter=(string)n.Attribute("filter"), Index=(int)n.Attribute("i"), Property=(int?)n.Attribute("k")??11901, Text=n.Value }).ToList();
                ToolUi.Require(rows.All(e=>ToolRules.ReportField(e.Property,e.Index,e.Text) && !String.IsNullOrEmpty(e.PageName) &&
                    !String.IsNullOrEmpty(e.Text) && e.Form!=null && e.Filter!=null) &&
                    rows.Select(e=>e.Identity).Distinct().Count()==rows.Count,"工程报表页属性索引错误或有重复。");
                return rows;
            }
        }
        // Merge by identity, keeping fields for temporarily absent pages.
        internal static void Save(Project p,IEnumerable<Entry> selected) {
            ToolUi.Writable(p);
            var old=Stored(p).ToDictionary(r=>r.Identity);
            var latest=Capture(p).ToDictionary(r=>r.Identity);
            foreach(var row in selected) {
                Entry now;
                ToolUi.Require(latest.TryGetValue(row.Identity,out now)&&row.Text==now.Text,
                    "页属性在确认前已变化，请重新预览 "+row.PageName);
                old[row.Identity]=now;
            }
            ToolUi.Require(old.Count>0,"没有需要登记的补充字段。");
            string xml=Serialize(old.Values);
            ToolUi.Require(xml.Length<4*1024*1024,"报表页属性过多，请按工程拆分。");
            CommandHost.Checkpoint();
            using(var ps=new ProjectSettings(p)) {
                if(!ps.ExistSetting(PathKey))
                    ps.AddStringSetting(PathKey,new[]{xml},new string[0],ISettings.CreationFlag.Insert);
                else ps.SetStringSetting(PathKey,xml,0);
            }
            ToolUi.Require(Serialize(Stored(p))==xml,"登记的页属性未能完整回读。");
        }
        internal static List<Entry> Inspect(Project p,IEnumerable<Entry> rows) {
            var pages=p.Pages.Where(g=>g.ReportBlock!=null).ToDictionary(g=>g.Name);
            var result=rows.ToList();
            foreach(var e in result) {
                CommandHost.Checkpoint();
                Page g;e.Target=null;e.Current="";
                if(!pages.TryGetValue(e.PageName,out g)) {e.State="缺少报表页";continue;}
                var b=g.ReportBlock;
                if((b.FormName??"")!=e.Form||(b.FilterSchemaName??"")!=e.Filter) {e.State="表格或筛选已变";continue;}
                e.Current=Read(g,e.Index,e.Property);
                if(e.Current.Length!=0) {e.State=e.Current==e.Text?"已一致":"保留现有值";continue;}
                e.Target=g;e.State="可补齐";
            }
            return result.OrderByDescending(r=>r.Target!=null).ThenBy(r=>r.PageName).ThenBy(r=>r.Index).ToList();
        }
        internal static void Fill(Project project,IList<Entry> rows) {
            ToolUi.Writable(project);
            var current=Inspect(project,Stored(project)).ToDictionary(r=>r.Identity);
            foreach(var g in rows.Select(e=>e.Target).Distinct()) {
                ToolUi.Require(g!=null&&g.IsValid&&g.Project.Equals(project),"目标报表页不可用。");
            }
            foreach(var e in rows) {
                CommandHost.Checkpoint();
                Entry now;
                ToolUi.Require(current.TryGetValue(e.Identity,out now) && now.Target!=null &&
                    now.Target.Equals(e.Target) && now.Text==e.Text && Read(e.Target,e.Index,e.Property)=="",
                    "预览后页属性已变化，请重新检查 "+e.PageName);
                if(e.Property==11091) {
                    ToolUi.Require(ToolRules.ReportField(e.Property,e.Index,e.Text),"无法识别块属性格式。");
                    e.Target.Properties[11091,e.Index]=e.Text;
                } else {
                    var m=new MultiLangString();m.SetAsString(e.Text);
                    e.Target.Properties[11901,e.Index]=m;
                }
                ToolUi.Require(Read(e.Target,e.Index,e.Property)==e.Text,"页属性回读不一致 "+e.PageName);
            }
        }
        internal static string Run(Project p,SelectionSet ss) {
            var stored=Stored(p);
            bool capture=stored.Count==0;
            if(!capture) {
                var choice=ToolUi.Choice(Title,"核对登记值并补齐空白",
                    "按页名、表格和筛选方案匹配已登记字段。只补齐空值，保留已有内容。",
                    "登记当前报表页属性","查看工程中实际使用的补充字段和块属性格式。可选择新字段或更新已登记的内容。",
                    "此操作不会生成、删除或刷新报表页。");
                if(choice!=DialogResult.Yes && choice!=DialogResult.No)return null;
                capture=choice==DialogResult.No;
            }
            var data=CommandHost.Read(Title,()=>capture?Capture(p):Inspect(p,stored));
            if(data.Count==0)return "报表页中没有可登记的非空补充字段 11901 或可识别的块属性格式 11091。";
            if(capture) {
                var prev=stored.ToDictionary(r=>r.Identity);
                foreach(var e in data) {
                    Entry record;
                    e.Current=prev.TryGetValue(e.Identity,out record)?record.Text:"";
                    e.State=e.Current==e.Text?"已一致":e.Current.Length==0?"待登记":"更新登记值";
                }
            }
            var ids=ToolUi.Preview(p,Title,capture?
                "登记当前报表页的分册、图号等补充字段，用于页被重新生成后恢复。只登记勾选项，已有其他记录保留。\r\n登记值写入工程设置。若需要更新登记值，请先核对新旧内容。":
                "按完整页名、表格和筛选方案核对已登记值。只允许补齐空白字段，保留手工改过的内容。\r\n缺页时，请先用“工具 → 报表 → 生成项目报表”。",
                new[]{"页名","表格","筛选方案","属性与索引",capture?"原登记值":"现值",capture?"拟登记值":"登记值","状态"},
                data.Select(r=>r.Cells()).ToList(),i=>!p.IsReadOnly && (capture?data[i].State!="已一致":data[i].Target!=null),
                capture?"登记选中属性":"补齐选中字段",true);
            if(ids.Length==0)return null;
            var items=ids.Select(i=>data[i]).ToList();
            if(capture)CommandHost.Run(Title,job=>{Save(p,items);return true;});
            else ToolUi.CommitWithProgress(p,Title,()=>Fill(p,items));
            return (capture?"已登记 ":"已补齐 ")+items.Count+" 项报表页属性。";
        }
    }
    public sealed class ReportFieldsAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=ReportFields.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(ReportFields.Title,ReportFields.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
