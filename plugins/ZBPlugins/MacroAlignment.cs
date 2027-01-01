using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using Eplan.EplApi.DataModel.E3D;

namespace ZBPlugins {
    internal static class MacroAlignment {
        internal const string Id="ZBAlignMacros",Title="校准宏路径";
        internal sealed class Change {
            internal string Kind,Key,Location,Desired="",Current="",Details="",Issue="",Identity,Signature="";
            internal System.Action Set;
            internal bool Undefined;
            internal MacroMapping Draft;
            internal bool Ready{get{return Issue=="" && Set!=null;}}
            internal string[] Cells(){
                return new[]{Kind,Key,Location,Details,Current,Desired,Ready?"可更新":Issue};
            }
        }
        internal static int SpaceVariant(InstallationSpace sp) {
            string raw=ToolUi.Value(()=>sp.Properties.INSTALLATIONSPACE_MACRO_VARIANT);
            return raw==""?0:Int32.Parse(raw,CultureInfo.InvariantCulture);
        }
        internal static string Pair(int representation,int variant) {
            if(representation<0 || variant<0)return "";
            return representation.ToString(CultureInfo.InvariantCulture)+"_"+variant.ToString(CultureInfo.InvariantCulture);
        }
        sealed class Scan {
            readonly MacroLibrary library;
            readonly Dictionary<string,MacroMapping> rules;
            readonly Dictionary<string,string> signatures=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal readonly List<Change> Rows=new List<Change>();
            internal Scan(string folder,string file) {
                rules=MacroMapping.Load(file);
                library=new MacroLibrary(PackageExport.MacroFolder,folder);
            }
            string Variants(string path) {
                string value;
                if(!signatures.TryGetValue(path,out value))signatures[path]=value=EdzArchive.Variants(path);
                return value;
            }
            void Add(string kind,Change row,string variant,string pair,Func<MacroMapping,string> check,Action<bool> apply) {
                row.Identity=MacroMapping.Id(kind,row.Key,row.Location,variant);
                MacroMapping rule=null;
                if(rules!=null) {
                    if(!rules.TryGetValue(row.Identity,out rule))return;
                    rules.Remove(row.Identity);
                } else if(String.IsNullOrWhiteSpace(row.Current))return;
                Rows.Add(row);
                bool define=row.Undefined && rule!=null && rule.Usage=="Undefined";
                try {
                    string target=library.Find(row.Current,rule==null?null:rule.Desired,out row.Issue);
                    if(target==null)return;
                    row.Desired=kind=="Article"?LibraryPaths.MacroPrefix+target:target;
                    if(row.Draft!=null)row.Draft.Desired=row.Desired;
                    row.Issue=check(rule);
                    if(row.Issue!="")return;
                    if(rule!=null && row.Current!=rule.Old && row.Current!=row.Desired) {
                        row.Issue="原值与清单不同，保留现值";return;
                    }
                    string file=LibraryPaths.Under(library.Root,target);
                    row.Signature=Variants(file);
                    string[] pairs=row.Signature.Split(',');
                    if(kind=="Article" ? !pairs.Any(s=>s.StartsWith("10_",StringComparison.Ordinal)==(row.Location=="22010"))
                                      : !pairs.Contains(pair)) {
                        row.Issue="目标宏不含所需表达类型或变体";return;
                    }
                    if(LibraryPaths.SamePath(row.Current,row.Desired) && !define) {
                        row.Issue="已一致";return;
                    }
                    row.Set=()=>apply(define);
                } catch(Exception e){row.Issue="无法核对目标宏　"+e.Message;}
            }
            internal void Read(Project p) {
                foreach(var box in Layout.PagesWith<MacroBox>(p,p.Pages).SelectMany(pg=>pg.AllPlacements.OfType<MacroBox>())) {
                    CommandHost.Checkpoint();
                    var b=box;
                    string usage=b.TypeOfUsage.ToString(),type=b.RepresentationType.ToString(),variant=b.Variant.ToString();
                    string count=b.ReferencedPlacements.Length.ToString(CultureInfo.InvariantCulture);
                    var row=new Change{Kind="宏框",Undefined=usage=="Undefined",Key=b.ObjectIdentifier.ToString(),Location=b.Page.Name,Current=b.MacroName??"",
                        Details=ToolUi.Caption(usage,type+" / "+variant,count+" 图元")};
                    if(count!="0")row.Draft=new MacroMapping{Kind="Box",Key=row.Key,Location=row.Location,Old=row.Current,
                        Usage=usage,Representation=type,Variant=variant,Count=count};
                    Add("Box",row,variant,Pair((int)b.RepresentationType,b.Variant),rule=>{
                        if(count=="0")return "空宏框";
                        if(rule!=null && (rule.Location!=row.Location || rule.Representation!=type || rule.Variant!=variant ||
                            rule.Count!=count || (rule.Usage!=usage && !(usage=="Definition" && rule.Usage=="Undefined" && row.Current==row.Desired))))
                            return "页、用途、类型、变体或图元数量变化";
                        if(usage=="Undefined" && rule==null)return "用途未定义，请先在宏导航器确认";
                        if(usage=="Undefined")row.Details+=" - 设为定义";
                        return "";
                    },define=>{
                        b.MacroName=row.Desired;
                        if(define)b.TypeOfUsage=MacroBox.Enums.TypeOfUsage.Definition;
                        ToolUi.Require(b.MacroName==row.Desired && b.TypeOfUsage.ToString()==(define?"Definition":usage),
                            "宏框回读不一致 "+row.Key);
                    });
                }
                foreach(var space in p.InstallationSpaces) {
                    CommandHost.Checkpoint();
                    var sp=space;
                    int variant=SpaceVariant(sp);
                    var row=new Change{Kind="布局空间",Key=sp.ObjectIdentifier.ToString(),Location=sp.VisibleName,
                        Current=ToolUi.Value(()=>sp.Properties.INSTALLATIONSPACE_MACRO_NAME),Details="3D / "+variant};
                    row.Draft=new MacroMapping{Kind="Space",Key=row.Key,Location=row.Location,Old=row.Current};
                    Add("Space",row,"",Pair(10,variant),rule=>rule!=null && rule.Location!=row.Location?"空间名称已变化":"",
                        define=>{
                            sp.Properties.INSTALLATIONSPACE_MACRO_NAME=row.Desired;
                            ToolUi.Require(ToolUi.Value(()=>sp.Properties.INSTALLATIONSPACE_MACRO_NAME)==row.Desired,
                                "布局空间回读不一致 "+row.Key);
                        });
                }
                foreach(var article in p.Articles)foreach(int property in new[]{22145,22010}) {
                    CommandHost.Checkpoint();
                    var a=article;int key=property;
                    string order=ToolUi.Value(()=>a.Properties.ARTICLE_ORDERNR);
                    var row=new Change{Kind="工程部件",Key=a.PartNr,Location=key.ToString(),Current=ToolUi.Value(()=>a.Properties[key]),
                        Details=ToolUi.Caption("变型 "+a.VariantNr,key==22145?"2D":"3D",order)};
                    row.Draft=new MacroMapping{Kind="Article",Key=row.Key,Location=row.Location,Old=row.Current,
                        Order=order,Variant=a.VariantNr};
                    Add("Article",row,a.VariantNr,"",rule=>rule!=null && rule.Order!=order?"订货号已变化":"",
                        define=>{
                            a.Properties[key]=row.Desired;
                            ToolUi.Require(ToolUi.Value(()=>a.Properties[key])==row.Desired,"部件路径回读不一致 "+row.Key);
                        });
                }
                if(rules!=null)foreach(var m in rules.Values)
                    Rows.Add(new Change{Kind=m.Kind,Identity=m.Identity,Key=m.Key,Location=m.Location,Desired=m.Desired,
                        Details=m.Variant,Issue="工程中未找到清单对象或变型"});
            }
        }
        internal static List<Change> Inspect(Project p,string folder,string mapping) {
            var scan=new Scan(folder,mapping);
            scan.Read(p);
            return scan.Rows.OrderByDescending(r=>r.Ready).ThenBy(r=>r.Kind).ThenBy(r=>r.Key).ToList();
        }
        internal static void Apply(Project p,IList<Change> rows,string folder,string mapping) {
            ToolUi.Writable(p);
            ToolUi.Require(rows.Count>0 && rows.All(c=>c.Ready) && rows.Select(c=>c.Identity).Distinct().Count()==rows.Count,
                "没有可校准的唯一记录。");
            var fresh=Inspect(p,folder,mapping).ToDictionary(c=>c.Identity);
            foreach(var c in rows) {
                Change now;
                ToolUi.Require(fresh.TryGetValue(c.Identity,out now) && now.Ready && now.Signature==c.Signature &&
                    now.Cells().SequenceEqual(c.Cells()),"预览后发生变化，请重新核对 "+c.Key);
            }
            foreach(var c in rows){CommandHost.Checkpoint();fresh[c.Identity].Set();}
        }
        internal static string SaveDraft(Project p,IEnumerable<Change> selected) {
            string dir=PdfOutput.DirectoryFor(p.ProjectLinkFilePath);
            Directory.CreateDirectory(dir);
            string file=ToolRules.NewPath(dir,p.ProjectName+"_宏改名草稿")+".tsv";
            MacroMapping.WriteDraft(file,selected.Where(r=>r.Draft!=null).Select(r=>r.Draft));
            return file;
        }
        internal static string Run(Project p,SelectionSet ss) {
            var options=ToolUi.Options(ToolUi.Caption(p.ProjectName,Title),
                "在当前 EPLAN 宏库或子目录中按原相对路径、唯一同名文件核对工程引用。重名时请缩小目录。\r\n"+
                "需要改名时可指定 UTF-8 TSV 清单，仅处理清单内身份和原值匹配的记录。系统部件库和宏文件保持原状。",
                new ToolUi.Input("目标宏目录",PackageExport.MacroFolder,"folder"),
                new ToolUi.Input("改名清单（可选）","","宏路径清单 (*.tsv)|*.tsv"));
            if(options==null)return null;
            var list=CommandHost.Read(Title,()=>Inspect(p,options[0],options[1]));
            if(list.Count==0)return "工程中没有已填写路径的宏框、布局空间或部件宏。";
            string text="可校准 "+list.Count(r=>r.Ready)+" 项。请核对目标文件、类型和变体，仅改动勾选的工程引用。\r\n"+
                "目标目录　"+options[0];
            var ids=ToolUi.Preview(p,Title,text,new[]{"对象","编号","页／空间／属性","变体与用途","现有路径","拟用路径","状态"},
                list.Select(r=>r.Cells()).ToList(),i=>!p.IsReadOnly&&list[i].Ready,"校准选中项",false,
                draft:visible=>SaveDraft(p,visible.Select(i=>list[i])));
            if(ids.Length==0)return null;
            ToolUi.CommitWithProgress(p,Title,()=>Apply(p,ids.Select(i=>list[i]).ToList(),options[0],options[1]));
            return "已校准 "+ids.Length+" 项工程内的宏定义或部件路径。";
        }
    }
    public sealed class MacroAlignmentAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=MacroAlignment.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(MacroAlignment.Title,MacroAlignment.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
