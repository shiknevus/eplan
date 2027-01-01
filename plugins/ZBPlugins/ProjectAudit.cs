using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.Graphics;
using DT = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace ZBPlugins {
    internal sealed class ProjectAudit {
        readonly AuditReport report;
        readonly System.Action check;
        // Keep the text format returned to callers of ZBProjectCheck /SILENT:1.
        readonly List<string> findings = new List<string>();
        readonly StringBuilder summary = new StringBuilder();
        readonly List<PartRow> mx = new List<PartRow>(), dl = new List<PartRow>();
        readonly List<WireRow> jl = new List<WireRow>();
        readonly HashSet<string> incomplete = new HashSet<string>();
        readonly HashSet<string> incompleteWires = new HashSet<string>();
        readonly AuditRules rules;

        ProjectAudit(Project project,System.Action cancellation) {
            check=cancellation??delegate{};
            report=new AuditReport(project.ProjectName,project.ProjectLinkFilePath);
            summary.AppendLine(project.ProjectLinkFilePath);
            string path=Path.ChangeExtension(project.ProjectLinkFilePath,".ZBPlugins.xml");
            try {
                rules=AuditRules.Load(path);
                if(File.Exists(path)) {
                    summary.AppendLine("附加核查规则　"+path);
                    report.Summary("工程","附加核查规则","工程配置","已加载","按当前工程的配置执行附加核查。","规则文件").Add(path);
                }
            } catch(Exception e) {
                rules=new AuditRules();
                Flag("工程","附加规则未生效",path,e.Message,"本次已使用通用核查。请检查规则文件。","附加规则未生效，已使用通用核查　"+e.Message);
            }
        }

        AuditGroup Flag(string area,string title,string subject,string problem,string advice,string text=null) {
            findings.Add(text??(subject.Length==0?"":subject+"　")+problem);
            return report.Review(area,title,"当前工程","项",advice,"对象","详情").Add(subject,problem);
        }

        internal static string Read(Project project, Action<string> show = null) {
            return Collect(project,show).PlainText;
        }

        internal static AuditReport Collect(Project project, Action<string> show = null,System.Action cancellation=null) {
            if (project == null) throw new InvalidOperationException("请先在页导航器中激活要核查的工程。");
            var audit = new ProjectAudit(project,cancellation);
            var pages = project.Pages;
            if (pages.Length == 0) audit.Flag("页与目录","工程没有页面",project.ProjectName,"当前工程没有可导出的页面。","请在页导航器中确认工程和页面。","当前工程没有可导出的页面。");
            if (show != null) show("正在核对分册和目录");
            audit.ReadBooks(project, pages);
            if (show != null) show("正在检查模型视图");
            audit.ReadViews(Layout.PagesWith<ViewPlacement>(project,pages,audit.check));
            if (show != null) show("正在核对报表和物料用量");
            audit.ReadReports(pages);
            if (show != null) show("正在核对多线、三维连接及共缆备注");
            audit.ReadConnections(new DMObjectsFinder(project).GetConnections(null),project);
            audit.ReadCablePath(project);
            audit.check();
            audit.report.PlainText=audit.summary.AppendLine().AppendLine("需核对的项目（未执行更新、布线或重编号）")
                .AppendLine(audit.findings.Count == 0 ? "已检查的项目中未发现差异。" : String.Join("\r\n", audit.findings))
                .AppendLine().Append("本命令只比较当前数据。电气检查请在 EPLAN 中执行项目检查并查看消息管理。").ToString();
            return audit.report;
        }

        static string Value(Func<object> get) {
            try { return Convert.ToString(get(), CultureInfo.InvariantCulture).Trim(); }
            catch (EmptyPropertyException) { return ""; }
            catch (PropertyNotFoundException) { return ""; }
        }
        static string PageNo(Page p) { return ToolRules.PageNumber(p.Name); }
        static string Join(IEnumerable<string> text) { return String.Join("、", text); }
        static decimal? Number(string text) {
            decimal n;
            return Decimal.TryParse(text.Replace(',','.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)
                ? n : (decimal?)null;
        }

        void ReadBooks(Project project, Page[] pages) {
            var books = pages.GroupBy(PageBooks.Key).ToArray();
            summary.AppendLine("页与目录　" + pages.Length + " 页，按高层代号和位置代号导出 " + books.Length + " 册");
            report.Pages=pages.Length;
            report.Books=books.Length;
            string counter;
            using(var settings=new ProjectSettings(project))counter=settings.ExistSetting("PageBrowserGui.UseAutomaticPagePropCalculation")
                && settings.ExistSetting("PageBrowserGui.PageCounterProperty")
                && settings.GetBoolSetting("PageBrowserGui.UseAutomaticPagePropCalculation",0)
                ? settings.GetStringSetting("PageBrowserGui.PageCounterProperty",0) : "";
            var totals = books.GroupBy(b => counter == "1200.0" ? b.Key.Location : b.Key.Plant)
                .ToDictionary(g => g.Key, g => g.Sum(b => b.Count()));
            foreach(var expected in rules.RequiredBooks.Except(books.Select(b=>b.Key.Location)))
                Flag("页与目录","缺少分册",expected,"未找到指定分册","请核对位置代号和工程分册规则。","缺少分册　"+expected);
            foreach (var book in books) {
                check();
                var group = book.ToArray();
                string label = book.Key.Code == "" ? "无代号（以工程名导出）" : book.Key.ToString();
                var contents = group.Where(g => g.PageType == DT.TableOfContents).ToArray();
                summary.AppendLine("  " + label + "　" + group.Length + " 页，目录页 " + contents.Length);
                var bookInfo=report.Summary("页与目录","分册与目录","按高层代号和位置代号",pages.Length+" 页",
                    "按当前工程页序统计分册。未识别目录页号列时，目录行数显示为横杠。","分册","页数","目录页","目录行数");
                var nums = group.Select(PageNo).ToArray();
                // Title pages, a per-book index and numbering from 1 are project conventions.
                bool standard=rules.StrictBooks;
                if(standard) {
                    if (!Enumerable.Range(1,group.Length).Select(i=>i.ToString()).SequenceEqual(nums))
                        Flag("页与目录","页号顺序异常",label,"按工程顺序页号不连续或顺序有异，请查看页导航器。","请按工程顺序核对页号。")
                            .At(Navigation.Pages(group.Where((p,i)=>nums[i]!=(i+1).ToString())));
                    if (group.Length < 2 || group[0].PageType != DT.TitlePage || group[1].PageType != DT.TableOfContents)
                        Flag("页与目录","首页或目录位置异常",label,"核对首页、目录及其位置。","请核对分册的首页和目录页顺序。")
                            .At(Navigation.Pages(group.Take(2).Concat(contents)));
                } else if (nums.Length > 1 && nums.Distinct().Count() == nums.Length && nums.All(n => Regex.IsMatch(n,@"^[0-9]{1,8}$"))) {
                    for (int i = 1; i < nums.Length; i++)
                        if (Int32.Parse(nums[i]) != Int32.Parse(nums[i-1])+1)
                            Flag("页与目录","页号不连续",label,"页号 " + nums[i-1] + " → " + nums[i] + "，请核对是否有意跳号。","请在页导航器中核对是否有意跳号。")
                                .At(Navigation.Point(group[i],"跳号后"),Navigation.Point(group[i-1],"跳号前"));
                }
                if (counter == "1200.0" || counter == "1100.0") {
                    int total = totals[counter == "1200.0" ? book.Key.Location : book.Key.Plant];
                    foreach (var g in group) {
                        string actual = Value(() => g.Properties.PAGE_NUMBERPAGES_WITH_PROPERTY);
                        if (actual != "" && actual != total.ToString())
                            Flag("页与目录","统计页数不一致",g.Name,"按属性统计页数为 " + actual + "，实际 " + total + "。","请核对工程的页数统计属性。").At(Navigation.Point(g,"页面"));
                    }
                }
                if (contents.Length == 0) {bookInfo.Add(label,group.Length,0,"—").At(Navigation.Point(group[0],"分册首页"));continue;}
                var entries = contents.SelectMany(g => g.AllPlacements.OfType<PlaceHolderText>()
                    .Where(t => t.PropDescr.AsInt == 11064).OrderByDescending(t => t.Location.Y)).ToArray();
                bookInfo.Add(label,group.Length,contents.Length,entries.Length==0?"—":entries.Length.ToString()).At(Navigation.Pages(contents));
                if (entries.Length == 0) {
                    if (standard) Flag("页与目录","目录缺少页号",label,"目录未找到页号列，请核对表格。","请核对目录的页号列。").At(Navigation.Pages(contents));
                    else {
                        summary.AppendLine("    目录未使用页号属性 11064，未核对目录行。");
                        report.Limited("页与目录","目录行",label,contents.Length+" 页","目录未使用页号属性 11064。","请确认目录表格的页号列。").At(Navigation.Pages(contents));
                    }
                    continue;
                }
                summary.AppendLine("    目录 " + entries.Length + " 行");
                if (standard && entries.Length != group.Length) Flag("页与目录","目录行数和页数不符",label,entries.Length+" 行目录，"+group.Length+" 页","请核对筛选条件和页号列。",label + "　目录行数和页数不符，请核对筛选和页号列。").At(Navigation.Pages(contents));
                for (int i = 0; i < entries.Length; i++) {
                    check();
                    var source = entries[i].SourceObject as Page;
                    if (source == null || !source.IsValid ||
                        (standard && (i >= group.Length || source.ObjectIdentifier != group[i].ObjectIdentifier)) ||
                        Module.SavedText(entries[i]) != PageNo(source))
                        Flag("页与目录","目录页号或源页不符",label,"目录第 " + (i + 1) + " 行页号或源页不符" +
                            (standard && i < group.Length ? "，预期 " + group[i].Name : "。"),"请核对目录行的页号和源页。")
                            .At(Navigation.Point(entries[i],"目录页号","第 "+(i+1)+" 行"));
                }
            }
        }

        internal static string Direction(ViewDirectionType value) {
            switch(value){
                case ViewDirectionType.FromFront:return "正视";
                case ViewDirectionType.FromBack:return "后视";
                case ViewDirectionType.FromLeft:return "左视";
                case ViewDirectionType.FromRight:return "右视";
                case ViewDirectionType.FromTop:return "俯视";
                case ViewDirectionType.FromBelow:return "仰视";
                case ViewDirectionType.IsoNorthEast:return "东北等轴测";
                case ViewDirectionType.IsoNorthWest:return "西北等轴测";
                case ViewDirectionType.IsoSouthEast:return "东南等轴测";
                case ViewDirectionType.IsoSouthWest:return "西南等轴测";
                case ViewDirectionType.Default:return "默认方向";
                default:return value.ToString();
            }
        }

        void ReadViews(Page[] pages) {
            int count = 0, stale = 0, leaders = 0;
            foreach (var page in pages) {
                check();
                int start=count,old=stale,withLeader=leaders;
                foreach (var v in page.AllFirstLevelPlacements.OfType<ViewPlacement>()) {
                    count++;
                    if (!v.IsUpToDate) {
                        stale++;
                        report.Review("布局图","模型视图已过期",page.Name,"个",
                            "先在 EPLAN 中更新该页的模型视图，再复核设备位号。","视图编号","投影方向","比例")
                            .Add(v.ObjectIdentifier,Direction(v.ViewDirection),v.Scale>0?"1∶"+v.Scale.ToString("0.###",CultureInfo.InvariantCulture):"—")
                            .At(Navigation.Point(v,"模型视图",Direction(v.ViewDirection)));
                        findings.Add(page.Name + "　模型视图 " + v.ObjectIdentifier + " " + v.ViewDirection +
                            " 已过期，请先在 EPLAN 更新该视图，再复核位号。");
                    }
                    leaders += v.SubPlacements.OfType<ViewPart>().SelectMany(b => b.PropertyPlacements)
                        .Count(a => a.IsLeaderLineActivated && PageLabels.IsNativeTag(a));
                }
                if(count>start)report.Summary("布局图","模型视图","全部布局页",count+" 个",
                    "原生引线只统计可见的位号属性。","布局页","视图数","已过期","原生引线")
                    .Add(page.Name,count-start,stale-old,leaders-withLeader).At(Navigation.Point(page,"布局页"));
            }
            report.Views=count;
            summary.AppendLine("布局图　" + count + " 个模型视图，过期 " + stale + " 个，带原生引线的位号 " + leaders + " 个");
        }

        sealed class PartRow {
            public string Unit,Code,Description,Model,Qty,Uom,Page;
            public JumpTarget Point;
            public bool Complete {get{return (Code!="" || Description!="") && Qty!="" && Uom!="";}}
            public string Key(bool byName) {
                return String.Join(" | ",Unit,byName?Description:Code,Model,Qty,Uom);
            }
        }
        sealed class WireRow {
            public string Unit,No,Code,Length,Page,Source,Model;
            public JumpTarget Point;
            public decimal? Metres;
        }
        sealed class Cell {
            internal readonly PlaceHolderText Text;
            internal readonly double X,Y;
            internal readonly int Property;
            internal Cell(PlaceHolderText text) {
                Text=text;
                var point=text.Location;
                X=point.X;Y=Math.Round(point.Y,2);
                Property=text.PropDescr.AsInt;
            }
            string saved;
            internal string Value {get{return saved??(saved=Module.SavedText(Text).Trim());}}
        }
        // A property may appear more than once on the same line (e.g. two printed
        // columns of connections). Do not pair ambiguous values by screen position.
        sealed class Row {
            readonly Cell[] cells;
            readonly AuditRules.Form form;
            internal Row(IEnumerable<Cell> source,AuditRules.Form form){cells=source.ToArray();this.form=form;}
            internal Cell[] Find(string field,params int[] properties) {
                AuditRules.Column custom;
                if(form.Columns.TryGetValue(field,out custom))
                    return cells.Where(c=>(custom.Property==0 || c.Property==custom.Property) &&
                        (!custom.X.HasValue || Math.Abs(c.X-custom.X.Value)<0.02)).ToArray();
                foreach(int id in properties) {
                    var matches=cells.Where(c=>c.Property==id).ToArray();
                    if(matches.Length!=0)return matches;
                }
                return new Cell[0];
            }
            internal string Get(string field,params int[] properties) {
                var values=Find(field,properties);
                return values.Length==1?values[0].Value:"";
            }
        }
        static string SourceOf(Cell number) {
            try {
                var connection=number.Text.SourceObject as Connection;
                return connection==null || !connection.IsValid?"":connection.ObjectIdentifier.ToString();
            }catch(InvalidHandleException){return "";}
        }
        void ReadReports(Page[] pages) {
            int count=0,unassigned=0,partsOnly=0,numberOnly=0;
            var skipped=new Dictionary<string,int>();
            var bad=new Dictionary<string,int>();
            var totals=new Dictionary<string,int>();
            foreach(var g in pages.Where(x=>x.PageType==DT.PartsList || x.PageType==DT.PartsSumList || x.PageType==DT.ConnectionList)) {
                check();
                count++;
                bool wire=g.PageType==DT.ConnectionList;
                var block=g.ReportBlock;
                string form=block==null?"":block.FormName??"";
                string label=form==""?"无报表块":form;
                var filter=block==null?"":block.FilterSchemaName;
                AuditRules.Form map;
                try {map=rules.Resolve(form,filter,PageBooks.Key(g).Plant,g.Name,wire);}
                catch(InvalidDataException e){Flag("报表","报表规则冲突",g.Name,e.Message,"请核对报表的匹配规则。").At(Navigation.Point(g,"报表页"));continue;}
                string unit=map.Group;
                int recognized=0,invalid=0;
                var rows=g.AllPlacements.OfType<PlaceHolderText>().Select(t=>new Cell(t)).GroupBy(c=>c.Y);
                foreach(var line in rows) {
                    check();
                    var row=new Row(line,map);
                    if(wire) {
                        var numbers=row.Find("number",31011);
                        if(numbers.Length==0)continue;
                        foreach(var item in numbers) {
                            var w=new WireRow{Unit=unit,No=item.Value,Page=g.Name,Source=SourceOf(item),Model="",Code="",
                                Point=Navigation.Point(item.Text,"接线表","线号 "+item.Value)};
                            if(numbers.Length==1) {
                                w.Code=row.Get("code",20919,22003);
                                w.Model=row.Get("model",31048,22002);
                                var lengths=row.Find("length",31003,31090,31000);
                                if(lengths.Length==1) {
                                    w.Length=lengths[0].Value;
                                    if(w.Length=="")w.Point=Navigation.Point(lengths[0].Text,"接线表长度","线号 "+item.Value)??w.Point;
                                    w.Metres=AuditRules.Metres(w.Length,map.LengthUnit);
                                }
                            }
                            if(w.No==""){invalid++;continue;}
                            if(w.Length==null || w.Code=="")numberOnly++;
                            if(w.Code=="" || !w.Metres.HasValue)incompleteWires.Add(unit);
                            recognized++;jl.Add(w);
                        }
                    } else {
                        var qty=row.Find("qty",20499,13063);
                        if(qty.Length==0)continue;
                        var part=new PartRow{Unit=unit,Page=g.Name,Code=row.Get("code",22003,22001),
                            Description=row.Get("name",22004),Model=row.Get("model",22002),
                            Qty=qty.Length==1?qty[0].Value:"",Uom=row.Get("unit",22042)};
                        if(part.Code=="" && part.Description=="" && part.Model==""){invalid++;continue;}
                        recognized++;
                        if(map.Role=="parts"){partsOnly++;continue;}
                        part.Point=qty.Length==1 ? Navigation.Point(qty[0].Text,map.Role=="materials"?"明细表":"供料表",part.Code)
                            : Navigation.Point(g,"报表页");
                        if(!part.Complete)invalid++;
                        (map.Role=="materials"?mx:dl).Add(part);
                    }
                }
                if(!totals.ContainsKey(label))totals[label]=0;
                totals[label]+=recognized;
                if(recognized==0) {
                    if(!skipped.ContainsKey(label))skipped[label]=0;
                    skipped[label]++;
                }
                if(invalid>0) {
                    if(!bad.ContainsKey(label))bad[label]=0;
                    bad[label]+=invalid;
                }
                if((recognized==0 || invalid>0) && map.Role!="parts") (wire?incompleteWires:incomplete).Add(unit);
            }
            if(count==0) {
                summary.AppendLine("报表　无部件或连接报表，跳过物料对照。");
                report.Limited("报表","物料对照","当前工程","无报表","未找到部件或连接报表。","需要报表时，请确认工程页面类型。");
                if(rules.RequiredGroups.Count==0)return;
            }
            foreach(var item in totals)
                report.Summary("报表","表格识别","按占位符属性",totals.Count+" 种",
                    "按表格名称汇总已识别的数据行。","表格","已识别行数").Add(item.Key,item.Value);
            foreach(var item in skipped)
                report.Limited("报表","报表行对照",item.Key,item.Value+" 页","未找到可识别的数量或线号列。","请检查表格列和属性配置。");
            foreach(var item in bad)
                report.Limited("报表","用量对照",item.Key,item.Value+" 行","必需值缺失、分行或列不唯一。","请检查表格列和属性配置。");
            if(partsOnly>0)report.Limited("报表","普通部件行对照","普通部件表",partsOnly+" 行","未指定成对报表用途，仅统计已识别行。","需要跨表核对时，请指定报表用途。");
            foreach(var item in totals)summary.AppendLine("  "+item.Key+"　按属性识别 "+item.Value+" 行");
            foreach(var item in skipped)summary.AppendLine("  "+item.Key+"　"+item.Value+" 页未找到可识别的数量或线号列，跳过行对照。");
            foreach(var item in bad)summary.AppendLine("  "+item.Key+"　"+item.Value+" 行缺少必需值、分行或列不唯一，跳过完整用量比较。");
            if(partsOnly>0)summary.AppendLine("  "+partsOnly+" 行普通部件数据未指定成对报表用途，仅统计已识别行。");
            if(numberOnly>0)summary.AppendLine("  "+numberOnly+" 行未唯一识别用量列，保留线号和来源核对。");
            summary.AppendLine("报表行数　明细 "+mx.Count+"，供料 "+dl.Count+"，接线 "+jl.Count);
            var byMx=mx.ToLookup(x=>x.Unit);
            var byDl=dl.ToLookup(x=>x.Unit);
            var byJl=jl.ToLookup(x=>x.Unit);
            var units=rules.RequiredGroups.Concat(byMx.Select(g=>g.Key)).Concat(byDl.Select(g=>g.Key))
                .Concat(byJl.Select(g=>g.Key)).Distinct().ToArray();
            int same=0;
            AuditGroup matching=null;
            foreach(var unit in units) {
                check();
                int a=byMx[unit].Count(),b=byDl[unit].Count(),c=byJl[unit].Count();
                if(unit==""){unassigned+=a+b+c;continue;}
                summary.AppendLine("  "+unit+"　明细 "+a+"，供料 "+b+"，接线 "+c);
                report.Summary("报表","报表行数","按报表分组",mx.Count+dl.Count+jl.Count+" 行",
                    "按同一分组对照明细、供料和接线数据。","分组","明细","供料","接线").Add(unit,a,b,c);
                if(rules.RequiredGroups.Contains(unit) && (a==0 || b==0 || c==0))
                    Flag("报表","缺少指定报表",unit,"缺少指定的报表，未核对全部用量。","请对照工程规则核对该组报表。");
                if(a==0 || b==0 || incomplete.Contains(unit))continue;
                var all=byMx[unit].Concat(byDl[unit]).ToArray();
                bool byName=all.Any(r=>r.Code=="");
                if(byName && all.Any(r=>r.Description=="")) {
                    report.Limited("报表","明细与供料对照",unit,"缺少列","缺少双方共有的代号或名称。","请确认两张表使用的部件标识。");
                    summary.AppendLine("    缺少双方共有的代号或名称，未做行比较。");continue;
                }
                if(byName)summary.AppendLine("    无统一代号列，按名称、规格、数量及单位对照。");
                matching=report.Summary("报表","明细与供料匹配","可对照的分组","",
                    "按各组共有的标识、规格、数量和单位逐行核对。","分组","匹配依据","明细行数","供料行数","相符行数");
                int before=same;
                var left=byMx[unit].ToLookup(x=>x.Key(byName));
                var right=byDl[unit].ToLookup(x=>x.Key(byName));
                foreach(var part in all.GroupBy(x=>x.Key(byName))) {
                    int m=left[part.Key].Count(),d=right[part.Key].Count();
                    same+=Math.Min(m,d);
                    if(m!=d){
                        findings.Add("明细与供料行不同　"+part.Key+"　"+Join(part.Select(x=>x.Page)));
                        report.Review("报表","明细与供料行数不同",unit,"项","请核对物料规格、数量及来源页。","物料及规格","明细行数","供料行数","来源页")
                            .Add(part.Key,m,d,Join(part.Select(x=>x.Page).Distinct())).At(part.Select(x=>x.Point));
                    }
                }
                matching.Add(unit,byName?"名称、规格、数量及单位":"代号、规格、数量及单位",a,b,same-before);
            }
            if(matching!=null)matching.Result=same+" 行相符";
            if(unassigned!=0)summary.AppendLine("  缺少共同分组的报表 "+unassigned+" 行，未跨表对照。");
            if(mx.Count+dl.Count>0)summary.AppendLine("  明细和供料表相符 "+same+" 行");
            if(incompleteWires.Count!=0)summary.AppendLine("  接线表未识别完整的长度、单位或物料代号，相关分组未累加米数。");
            if(unassigned>0)report.Limited("报表","跨表对照","无共同分组",unassigned+" 行","报表没有共同的分组。","请确认筛选方案或工程分组配置。");
            if(incompleteWires.Count!=0) {
                var group=report.Group(AuditSection.Limited,"报表","接线用量汇总","接线表","组",
                    "长度、单位或物料代号不完整，未合计米数。仍核对可用的线号和来源。","报表分组","接线行数","缺少用量信息的行数");
                foreach(var unit in incompleteWires.OrderBy(s=>s))
                    group.Add(unit==""?"未分组":unit,byJl[unit].Count(),byJl[unit].Count(w=>w.Code=="" || !w.Metres.HasValue))
                        .At(byJl[unit].Where(w=>w.Code=="" || !w.Metres.HasValue).Select(w=>w.Point));
                if(numberOnly>0)group.Result=numberOnly+" 行";
            }
            CompareMaterials();
        }

        void CompareMaterials() {
            var available = new HashSet<string>(dl.Where(p=>p.Unit!="").Select(p => p.Unit));
            var byCode = dl.ToLookup(p => p.Code);
            var eligible = jl.Where(w => !String.IsNullOrEmpty(w.Code) && !incomplete.Contains(w.Unit) &&
                !incompleteWires.Contains(w.Unit) && available.Contains(w.Unit));
            foreach (var rows in eligible.GroupBy(w => new { w.Unit, w.Code })) {
                check();
                string label = rows.Key.Unit + "　" + rows.Key.Code;
                bool cable = rows.Any(w => w.Model.Contains("同轴") || w.Model.Contains("电缆") ||
                    w.Model.Contains("线缆") || w.Model.Contains("同缆"));
                var parts = byCode[rows.Key.Code].Where(p => p.Unit == rows.Key.Unit).ToArray();
                if (parts.Length == 0) {
                    var other = byCode[rows.Key.Code].Select(p => p.Unit + " " + p.Qty + p.Uom).ToArray();
                    string found = other.Length == 0 ? "其他供料表 也未见此代号" : "其他供料表 列有 " + Join(other);
                    string demand = !cable && rows.All(w => w.Metres.HasValue)
                        ? "，合计 " + rows.Sum(w => w.Metres.Value) + " m" : "";
                    foreach(var w in rows)report.Review("物料","供料表未列出物料",label,"条",
                        "请核对供料范围和其他分组的物料记录。","线号","接线表","用量","其他供料表")
                        .Add(w.No,w.Page,w.Length,found).At(w.Point);
                    findings.Add(label + "　接线表线号 " + Join(rows.Select(w => w.No)) + demand + "，本组供料表 未列。" + found + "，核对供料范围。");
                    continue;
                }
                if(!parts.All(p=>AuditRules.Metres(p.Qty+p.Uom,"").HasValue))continue;
                if (cable) {
                    foreach(var w in rows)report.Review("物料","可能共缆",label,"条",
                        "同一电缆的芯线长度不能直接累加为采购米数，请按电缆核对。","线号","型号","接线表")
                        .Add(w.No,w.Model,w.Page).At(w.Point);
                    findings.Add(label + "　可能共缆，接线表 " + rows.Count() + " 行不能直接累加为采购米数。请按实际电缆核对。");
                    continue;
                }
                if (rows.Any(w => !w.Metres.HasValue)) {
                    Flag("物料","长度或数量不完整",label,"长度或数量不完整，未合计。","请核对长度、数量及单位。")
                        .At(rows.Where(w=>!w.Metres.HasValue).Select(w=>w.Point));
                    continue;
                }
                decimal used = rows.Sum(w => w.Metres.Value), listed = parts.Sum(p => AuditRules.Metres(p.Qty+p.Uom,"").Value);
                if (used > listed) report.Review("物料","接线用量超过供料","接线与供料表","项",
                    "请核对各组的接线长度和供料数量。","分组及物料","型号","接线合计","供料","差额")
                    .Add(label,rows.First().Model,used+" m",listed+" m",(used-listed)+" m")
                    .At(parts.Select(p=>p.Point).Concat(rows.Select(w=>w.Point)));
                if (used > listed) findings.Add(label + "　" + rows.First().Model + "，接线表 合计 " + used + " m，供料表 " + listed + " m，相差 " + (used-listed) + " m。");
            }
        }

        sealed class Wire {
            public readonly string Id, No;
            public string Model, Size, Color, Parts, Length;
            public string[] PartNumbers;
            readonly Connection connection;
            JumpTarget[] points;
            internal JumpTarget[] Points { get { return points??(points=Navigation.ConnectionPoints(connection,No)); } }
            public string[] Ends;
            public Wire(Connection c) {
                Id = c.ObjectIdentifier.ToString();
                var x = c.Properties;
                No = Value(() => x.CONNECTION_DESIGNATION);
                connection = c;
                if (No == "" || c is Connection3D) return;
                Model = Value(() => x.CONNECTION_WIRETYPE);
                Color = Value(() => x.CONNECTION_WIRENUMBER);
                ReadParts();
            }
            void ReadParts() {
                var refs = connection.ArticleReferences;
                PartNumbers = refs.Select(r => r.PartNr).ToArray();
                Parts = Join(refs.Select(r => r.PartNr + "/" + r.VariantNr + "*" + r.Count).OrderBy(s => s));
            }
            public void ReadPairDetails() {
                var x = connection.Properties;
                Length = Value(() => x.CONNECTION_WIRELENGTH_FULL);
                Size = Value(() => x.CONNECTION_WIRECROSSSECTION_WITH_UNIT);
                Ends = new[] { Value(() => x.CONNECTION_SOURCE), Value(() => x.CONNECTION_DESTINATION) };
                var route = connection as Connection3D;
                if (route != null) {
                    Model = Value(() => x.CONNECTION_WIRETYPE);
                    Color = Value(() => x.CONNECTION_WIRENUMBER);
                    ReadParts();
                    Ends[0] = WithTerminal(route, true, Ends[0]);
                    Ends[1] = WithTerminal(route, false, Ends[1]);
                }
            }
            static string WithTerminal(Connection3D route, bool start, string display) {
                // Resolving a 3D pin is expensive. Only a terminal missing its full
                // address needs the placed function's connection point.
                var device = (start ? route.StartObject : route.EndObject) as Function3D;
                if (device == null) return display;
                var name = device.Name;
                if (!Regex.IsMatch(name,@"-[^:]+:[^:]+$") ||
                    (display.Length > name.Length + 1 && display.StartsWith(name + ":", StringComparison.Ordinal))) return display;
                var pin = start ? route.StartConnectionPointPosition : route.EndConnectionPointPosition;
                return pin == null || String.IsNullOrEmpty(pin.Name) ? display : name + ":" + pin.Name;
            }
            public string[] NormalizedEnds(AuditRules rules) {
                return Ends.Select(rules.NormalizeAddress).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
            }
        }
        static string Field(string name, string a, string b) {
            return a == b ? "" : name + "　" + (a == "" ? "空" : a) + " → " + (b == "" ? "空" : b);
        }
        void CompareField(Wire a,Wire b,string name,string left,string right) {
            if(left==right)return;
            if(name=="线长"){
                report.Review("连接","线长不一致","多线与三维","对",
                    "差值为三维长度减去多线长度。请核对实际布线路径和长度属性。","线号","多线长度","三维长度","差值")
                    .Add(a.No,left==""?"空":left,right==""?"空":right,AuditReport.LengthDelta(left,right)).At(a.Points.Concat(b.Points));
            }else{
                report.Review("连接","同号字段不一致","多线与三维","处",
                    "请核对连接属性。三维单独填写外径时，截面或直径的差异可能合理。","线号","字段","多线","三维")
                    .Add(a.No,name,left==""?"空":left,right==""?"空":right).At(a.Points.Concat(b.Points));
            }
        }
        string Difference(Wire a, Wire b) {
            Func<string,string,string,string> check=(name,left,right)=>{
                CompareField(a,b,name,left,right);
                return Field(name,left,right);
            };
            var fields = new[] { check("线长",a.Length,b.Length), check("型号",a.Model,b.Model),
                check("截面/直径",a.Size,b.Size), check("颜色/编号",a.Color,b.Color), check("部件",a.Parts,b.Parts) };
            return String.Join("，",fields.Where(s => s != ""));
        }
        void Repeated(string kind,string number,Wire[] matches) {
            findings.Add(kind+"线号 " + number + " 出现 " + matches.Length + " 次，请核对编号范围。");
            report.Review("连接",kind+"线号重复",kind+"连接","个线号",
                "请核对编号范围。相同线号可能属于不同的连接。","线号","出现次数","连接对象编号")
                .Add(number,matches.Length,Join(matches.Select(w=>w.Id))).At(matches.SelectMany(w=>w.Points));
        }

        void ReadConnections(Connection[] connections, Project project) {
            var schematic = connections.Where(c => !(c is Connection3D) && c.RepresentationType == DT.Circuit)
                .Select(c => {check();return new Wire(c);}).ToArray();
            var routes = connections.OfType<Connection3D>().ToArray();
            var single = connections.Where(c => c.RepresentationType == DT.CircuitSingleLine && c.IsPlaced).ToArray();
            if (single.Length > 0) {
                var missingEnds = single.Where(c => c.StartSymbolReference == null || c.EndSymbolReference == null).ToArray();
                summary.AppendLine("已放置单线　" + single.Length + " 条，缺少起点或终点对象 " + missingEnds.Length + " 条。");
                report.Summary("连接","已放置单线","单线图",single.Length+" 条",
                    "检查已放置连接的起点与终点对象。","已放置","缺少端点","端点齐全")
                    .Add(single.Length,missingEnds.Length,single.Length-missingEnds.Length);
                foreach (var c in missingEnds) {
                    findings.Add("单线连接 " + c.ObjectIdentifier + "　" + (c.Page == null ? "" : c.Page.Name) + "　请核对两端符号。");
                    report.Review("连接","单线缺少端点","单线图","条","请核对两端符号。","连接对象编号","所在页")
                        .Add(c.ObjectIdentifier,c.Page==null?"—":c.Page.Name).At(Navigation.ConnectionPoints(c,""));
                }
            }
            if (schematic.Length == 0 && routes.Length == 0 && jl.Count == 0) {
                report.Limited("连接","连接配对","当前工程","无数据","未找到多线、三维或已识别的接线表数据。","请确认当前工程包含要核查的连接。");
                summary.AppendLine("连接　无多线、三维或已识别的接线表数据，跳过配对。");
                return;
            }
            var placed = routes.Select(c => {check();return new Wire(c);}).ToArray();
            var source = schematic.Where(w => w.No != "").ToLookup(w => w.No);
            var target = placed.Where(w => w.No != "").ToLookup(w => w.No);
            var printed = jl.Where(w => w.No != "").ToLookup(w => w.No);
            bool compareRoutes = source.Count > 0 && target.Count > 0;
            if (!compareRoutes) report.Limited("连接","多线与三维配对","多线与三维","缺少数据",
                "缺少带号的多线或三维连接。","请检查连接是否已编号。");
            if (!compareRoutes) summary.AppendLine("连接　缺少带号的多线或三维连接，跳过多线与三维配对。");
            if (source.Count == 0 && printed.Count > 0) {
                report.Limited("连接","接线表来源核对","接线表与多线","缺少数据","没有带号的多线连接。","请检查多线连接是否已编号。");
                summary.AppendLine("  没有带号的多线连接，未核对接线表与多线的对应关系。");
            }
            var missing = new List<string>();
            var unknownEnds = new List<string>();
            var otherEnds = new List<string>();
            var different = new Dictionary<string,string>();
            var blank = jl.Where(w => w.Length == "").ToArray();
            int compared = 0;
            foreach (string n in source.Select(g => g.Key).Union(target.Select(g => g.Key)).Union(printed.Select(g => g.Key))) {
                check();
                var c = source[n].ToArray();
                var d = target[n].ToArray();
                var line = printed[n].ToArray();
                if (source.Count > 0 && (line.Length != 0 || (rules.AllWires && c.Length!=0)) &&
                    (c.Length != 1 || line.Length != 1 || line[0].Source != c[0].Id)) {
                    findings.Add("线号 " + n + "　多线 " + c.Length + " 条，接线表 " + line.Length + " 行，请核对重复、筛选或来源。");
                    report.Review("连接","接线表与多线不对应","接线表与多线","个线号",
                        "请核对重复编号、表格筛选和来源。","线号","多线条数","接线行数","接线表页")
                        .Add(n,c.Length,line.Length,Join(line.Select(w=>w.Page).Distinct()))
                        .At(line.Select(w=>w.Point).Concat(c.SelectMany(w=>w.Points)));
                }
                if (!compareRoutes) {
                    if (c.Length > 1 && line.Length == 0) Repeated("多线",n,c);
                    if (d.Length > 1) Repeated("三维",n,d);
                    continue;
                }
                if (d.Length == 0) {
                    if (c.Length > 0) missing.Add(n);
                    if (c.Length > 1 && line.Length == 0) Repeated("多线",n,c);
                    continue;
                }
                if (c.Length != 1 || d.Length != 1) {
                    report.Review("连接","线号无法唯一配对","多线与三维","个线号",
                        "核对多线和三维记录的线号及编号范围。","线号","多线条数","三维条数").Add(n,c.Length,d.Length)
                        .At(c.Concat(d).SelectMany(w=>w.Points));
                    findings.Add("线号 " + n + "　无法唯一配对，多线 " + c.Length + " 条，三维 " + d.Length + " 条。");
                    continue;
                }
                compared++;
                c[0].ReadPairDetails();
                d[0].ReadPairDetails();
                if (c[0].Ends.Concat(d[0].Ends).Any(s => s == "" || s.StartsWith("=+-",StringComparison.Ordinal)))
                    unknownEnds.Add(n);
                else if (!c[0].NormalizedEnds(rules).SequenceEqual(d[0].NormalizedEnds(rules))) otherEnds.Add(n);
                string diff = Difference(c[0],d[0]);
                if (diff != "") different.Add(n,diff);
            }
            summary.AppendLine("多线　" + schematic.Length + " 条，其中带号 " + schematic.Count(w => w.No != "") +
                " 条。三维 " + routes.Length + " 条，已布线 " + routes.Count(d => d.IsRouted) + " 条，无号 " + placed.Count(w => w.No == ""));
            report.Pairs=compared;
            report.Summary("连接","连接数量","多线与三维",schematic.Length+routes.Length+" 条",
                "逐类统计连接和线号，布线状态仅适用于三维连接。","类别","总数","带号","无号","已布线")
                .Add("多线",schematic.Length,schematic.Count(w=>w.No!=""),schematic.Count(w=>w.No==""),"—")
                .Add("三维",placed.Length,placed.Count(w=>w.No!=""),placed.Count(w=>w.No==""),routes.Count(d=>d.IsRouted));
            if (compareRoutes) {
                report.Summary("连接","同号配对","多线与三维",compared+" 对",
                    "按唯一线号比对。地址归一后只用于定位，电气检查请查看 EPLAN 消息管理。","检查项","一致","不同","无法判定")
                    .Add("型号、截面、颜色、部件和原始长度",compared-different.Count,different.Count,0)
                    .Add("两端地址",compared-unknownEnds.Count-otherEnds.Count,otherEnds.Count,unknownEnds.Count);
                summary.AppendLine("  按唯一线号比对 " + compared + " 对，型号、截面、颜色、部件或原始长度不同 " + different.Count +
                    " 对。");
                summary.AppendLine("  归一后两端地址一致 " + (compared - unknownEnds.Count - otherEnds.Count) +
                    " 对，地址不同 " + otherEnds.Count + " 对，缺少位置或端点 " + unknownEnds.Count + " 对。地址比较仅供定位。");
            }
            foreach(var n in otherEnds.OrderBy(Number))report.Review("连接","两端地址不同","多线与三维","对",
                "请核对设备结构和管脚。","线号","多线两端","三维两端")
                .Add(n,String.Join(" → ",source[n].First().Ends),String.Join(" → ",target[n].First().Ends))
                .At(source[n].Concat(target[n]).SelectMany(w=>w.Points));
            foreach(var n in unknownEnds.OrderBy(Number))report.Review("连接","位置或端点不完整","多线与三维","对",
                "请检查缺失的位置或端点，当前无法判定两端是否对应。","线号","多线两端","三维两端")
                .Add(n,String.Join(" → ",source[n].First().Ends),String.Join(" → ",target[n].First().Ends))
                .At(source[n].Concat(target[n]).SelectMany(w=>w.Points));
            foreach(var n in missing.OrderBy(Number))report.Review("连接","无同号三维记录","多线与三维","个线号",
                "可能包含柜间线。请先确认是否需要在三维中布线，再核对编号。","线号","多线条数","多线连接对象编号")
                .Add(n,source[n].Count(),Join(source[n].Select(w=>w.Id))).At(source[n].SelectMany(w=>w.Points));
            foreach(var w in blank)report.Review("报表","接线表长度空白","接线表","行",
                "请核对接线表的长度列及数据来源。","线号","来源页").Add(w.No,w.Page).At(w.Point);
            if (otherEnds.Count > 0) findings.Add("同号两端地址不同，核对结构及管脚　" + Join(otherEnds.OrderBy(Number)));
            if (unknownEnds.Count > 0) findings.Add("位置或端点不完整，未判定端点对应关系　" + Join(unknownEnds.OrderBy(Number)));
            var colors=schematic.Where(w=>AuditRules.DifferentColor(w.Color,w.Model)).ToArray();
            foreach(var w in colors)report.Review("连接","颜色与型号不符","多线连接","条",
                "请核对颜色代码和型号括号中的颜色。","线号","颜色代码","型号").Add(w.No,w.Color,w.Model).At(w.Points);
            if(colors.Length>0)findings.Add("颜色代码与型号括号中的颜色不符，共 "+colors.Length+" 条　"+
                Join(colors.Select(w=>w.No+" ("+w.Color+")")));
            if (missing.Count > 0) findings.Add("无同号三维记录（含可能的柜间线）　" + Join(missing.OrderBy(Number)));
            if (blank.Length > 0) findings.Add("接线表长度空白　" + Join(blank.Select(w => w.No + "（" + w.Page + "）")));
            if (source.Count > 0) CheckWireArticles(project,schematic);
            if (different.Count > 0) {
                findings.Add("\r\n同号字段差异（多线 → 三维，三维单独填写外径不一定有误）");
                foreach (var group in different.GroupBy(k => k.Value).OrderBy(k => k.Key,StringComparer.Ordinal))
                    findings.Add(group.Key + "　线号 " + Join(group.Select(x => x.Key).OrderBy(Number)));
            }
        }

        void CheckWireArticles(Project project, Wire[] wires) {
            var used = wires.Where(w => w.No != "").SelectMany(w => w.PartNumbers, (w, part) => new { w.No, Part=part })
                .ToLookup(x => x.Part,x => x.No);
            var parts = project.Articles.Where(a => used.Contains(a.PartNr))
                .Select(a => new { Part=a.PartNr, Code=Value(() => a.Properties[22003]),
                    Model=Value(() => a.Properties[22002]), Note=Value(() => a.Properties[22006]) }).ToArray();
            foreach (var group in parts.Where(p => p.Code != "").GroupBy(p => p.Code)) {
                check();
                var models = group.Select(p => p.Model).Where(s => s != "").Distinct().ToArray();
                if (models.Length > 1)report.Review("物料","同代号多规格","连接引用的部件","个代号",
                    "请核对采购合并规则。","代号","规格").Add(group.Key,Join(models))
                    .At(wires.Where(w=>w.No!="" && group.Any(p=>w.PartNumbers.Contains(p.Part))).SelectMany(w=>w.Points));
                if (models.Length > 1) findings.Add(group.Key + "　连接引用的项目部件同代号多规格，核对采购合并规则　" + Join(models));
            }
            foreach (var item in parts.Where(p => p.Note.Contains("同缆"))) {
                var match = Regex.Match(item.Note,@"(?<!\d)(\d+(?:[、,，]\s*\d+)+)\s*同缆");
                if (!match.Success) continue;
                var noted = Regex.Split(match.Groups[1].Value,@"[、,，]\s*");
                var actual = used[item.Part].Distinct().OrderBy(Number).ToArray();
                if (noted.Except(actual).Any())report.Review("物料","同缆备注不符","连接引用的部件","个部件",
                    "请核对部件属性 22006 的同缆备注。","部件","备注","多线引用线号").Add(item.Part,match.Value,Join(actual))
                    .At(wires.Where(w=>w.No!="" && w.PartNumbers.Contains(item.Part)).SelectMany(w=>w.Points));
                if (noted.Except(actual).Any()) findings.Add(item.Part + "　部件 22006 写有 " + match.Value +
                    "，当前多线引用线号为 " + Join(actual) + "，请核对旧备注。");
            }
        }

        void ReadCablePath(Project p) {
            string path = Value(() => p.Properties[59998]);
            if (path == "") {
                if (rules.CableProject) Flag("工程","未设置关联路径","","未设置 Cable proD 项目路径。","请检查工程的 Cable proD 关联。");
                return;
            }
            if (!path.EndsWith(".hxproj",StringComparison.OrdinalIgnoreCase)) {
                if(rules.CableProject)Flag("工程","关联路径格式异常",path,"路径后缀与 .hxproj 不符。","请核对 Cable proD 工程路径。","请核对 Cable proD 项目路径 "+path);
                return;
            }
            if (path.StartsWith(@".\",StringComparison.Ordinal) && !File.Exists(Path.Combine(p.ProjectDirectoryPath,path)))
                Flag("工程","找不到关联工程",path,"按当前工程的 .edb 目录解析后未找到文件。","请核对 Cable proD 工程路径。","Cable proD　按工程 .edb 目录解析未找到 " + path + "，请核对关联。");
            else if (!path.StartsWith(@".\",StringComparison.Ordinal)) {
                report.Limited("工程","关联路径","Cable proD","未验证",path,"请手动核对 Cable proD 工程路径。");
                summary.AppendLine("Cable proD　路径 " + path + "（未自动验证）");
            }
        }
    }
}
