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
        readonly List<string> findings = new List<string>();
        readonly StringBuilder summary = new StringBuilder();
        readonly List<PartRow> mx = new List<PartRow>(), dl = new List<PartRow>();
        readonly List<WireRow> jl = new List<WireRow>();
        readonly HashSet<string> incomplete = new HashSet<string>();
        readonly HashSet<string> incompleteWires = new HashSet<string>();
        readonly bool y044;

        ProjectAudit(Project project) {
            y044 = String.Equals(Path.GetFileNameWithoutExtension(project.ProjectLinkFilePath),
                                 "Y044", StringComparison.OrdinalIgnoreCase);
            summary.AppendLine(project.ProjectLinkFilePath);
        }

        internal static string Read(Project project, Action<string> show = null) {
            if (project == null) throw new InvalidOperationException("请先在页导航器中激活要核查的工程。");
            var audit = new ProjectAudit(project);
            var pages = project.Pages;
            if (pages.Length == 0) audit.findings.Add("当前工程没有可导出的页面。");
            if (show != null) show("正在核对分册和目录");
            audit.ReadBooks(project, pages);
            if (show != null) show("正在检查模型视图");
            audit.ReadViews(pages);
            if (show != null) show("正在核对报表和物料用量");
            audit.ReadReports(pages);
            if (show != null) show("正在核对多线、三维连接及共缆备注");
            audit.ReadConnections(new DMObjectsFinder(project).GetConnections(null),project);
            audit.ReadCablePath(project);
            return audit.summary.AppendLine().AppendLine("需核对的项目（未执行更新、布线或重编号）")
                .AppendLine(audit.findings.Count == 0 ? "已检查的项目中未发现差异。" : String.Join("\r\n", audit.findings))
                .AppendLine().Append("本命令只比较当前数据。电气检查请在 EPLAN 中执行项目检查并查看消息管理。").ToString();
        }

        static string Value(Func<object> get) {
            try { return Convert.ToString(get(), CultureInfo.InvariantCulture).Trim(); }
            catch (EmptyPropertyException) { return ""; }
            catch (PropertyNotFoundException) { return ""; }
        }
        static string PageNo(Page p) { return p.Name.Split('/').Last(); }
        static string Join(IEnumerable<string> text) { return String.Join("、", text); }
        static decimal? Number(string text) {
            decimal n;
            return Decimal.TryParse(text.Replace(',','.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)
                ? n : (decimal?)null;
        }

        void ReadBooks(Project project, Page[] pages) {
            var books = pages.GroupBy(PageBooks.Key).ToArray();
            summary.AppendLine("页与目录　" + pages.Length + " 页，按高层代号和位置代号导出 " + books.Length + " 册");
            var settings = new ProjectSettings(project);
            string counter = settings.ExistSetting("PageBrowserGui.UseAutomaticPagePropCalculation")
                && settings.ExistSetting("PageBrowserGui.PageCounterProperty")
                && settings.GetBoolSetting("PageBrowserGui.UseAutomaticPagePropCalculation",0)
                ? settings.GetStringSetting("PageBrowserGui.PageCounterProperty",0) : "";
            var totals = books.GroupBy(b => counter == "1200.0" ? b.Key.Location : b.Key.Plant)
                .ToDictionary(g => g.Key, g => g.Sum(b => b.Count()));
            if (y044) {
                foreach (var expected in new[]{"Prod","Buy","Sch"}.Except(books.Select(b => b.Key.Location)))
                    findings.Add("缺少分册　" + expected);
            }
            foreach (var book in books) {
                var group = book.ToArray();
                string label = book.Key.Code == "" ? "无代号（以工程名导出）" : book.Key.ToString();
                var contents = group.Where(g => g.PageType == DT.TableOfContents).ToArray();
                summary.AppendLine("  " + label + "　" + group.Length + " 页，目录页 " + contents.Length);
                var nums = group.Select(PageNo).ToArray();
                bool standard = contents.Any(g => g.ReportBlock != null && g.ReportBlock.FormName.StartsWith("ZB_INDEX_"));
                if (y044 && !standard) findings.Add(label + "　请核对该册的目录和表格。");
                // Numbering may restart per substructure and cover sheets are optional in other projects.
                if (standard || y044) {
                    if (!Enumerable.Range(1,group.Length).Select(i=>i.ToString()).SequenceEqual(nums))
                        findings.Add(label + "　按工程顺序页号不连续或顺序有异，请查看页导航器。");
                    if (group.Length < 2 || group[0].PageType != DT.TitlePage || group[1].PageType != DT.TableOfContents)
                        findings.Add(label + "　核对首页、目录及其位置。");
                } else if (nums.Length > 1 && nums.Distinct().Count() == nums.Length && nums.All(n => Regex.IsMatch(n,@"^[0-9]{1,8}$"))) {
                    for (int i = 1; i < nums.Length; i++)
                        if (Int32.Parse(nums[i]) != Int32.Parse(nums[i-1])+1)
                            findings.Add(label + "　页号 " + nums[i-1] + " → " + nums[i] + "，请核对是否有意跳号。");
                }
                if (counter == "1200.0" || counter == "1100.0") {
                    int total = totals[counter == "1200.0" ? book.Key.Location : book.Key.Plant];
                    foreach (var g in group) {
                        string actual = Value(() => g.Properties.PAGE_NUMBERPAGES_WITH_PROPERTY);
                        if (actual != "" && actual != total.ToString())
                            findings.Add(g.Name + "　按属性统计页数为 " + actual + "，实际 " + total + "。");
                    }
                }
                if (contents.Length == 0) continue;
                var entries = contents.SelectMany(g => g.AllPlacements.OfType<PlaceHolderText>()
                    .Where(t => t.PropDescr.AsInt == 11064).OrderByDescending(t => t.Location.Y)).ToArray();
                if (entries.Length == 0) {
                    if (standard) findings.Add(label + "　目录未找到页号列，请核对表格。");
                    else summary.AppendLine("    目录未使用页号属性 11064，未核对目录行。");
                    continue;
                }
                summary.AppendLine("    目录 " + entries.Length + " 行");
                if (standard && entries.Length != group.Length) findings.Add(label + "　目录行数和页数不符，请核对筛选和页号列。");
                for (int i = 0; i < entries.Length; i++) {
                    var source = entries[i].SourceObject as Page;
                    if (source == null || !source.IsValid ||
                        (standard && (i >= group.Length || source.ObjectIdentifier != group[i].ObjectIdentifier)) ||
                        Module.SavedText(entries[i]) != PageNo(source))
                        findings.Add(label + "　目录第 " + (i + 1) + " 行页号或源页不符" +
                            (standard && i < group.Length ? "，预期 " + group[i].Name : "。"));
                }
            }
        }

        void ReadViews(Page[] pages) {
            int count = 0, stale = 0, leaders = 0;
            foreach (var page in pages.Where(g => g.PageType == DT.PanelLayout)) {
                foreach (var v in page.AllFirstLevelPlacements.OfType<ViewPlacement>()) {
                    count++;
                    if (!v.IsUpToDate) {
                        stale++;
                        findings.Add(page.Name + "　模型视图 " + v.ObjectIdentifier + " " + v.ViewDirection +
                            " 已过期，请先在 EPLAN 更新该视图，再复核位号。");
                    }
                    leaders += v.SubPlacements.OfType<ViewPart>().SelectMany(b => b.PropertyPlacements)
                        .Count(a => a.DisplayedProperty.AsInt == 20215 && a.IsVisible && a.IsLeaderLineActivated);
                }
            }
            summary.AppendLine("布局图　" + count + " 个模型视图，过期 " + stale + " 个，带原生引线的 20215 位号 " + leaders + " 个");
        }

        // The column anchors below are specific to the supported company forms, in mm.
        // Unknown forms and incomplete rows must not turn into zero demand.
        sealed class PartRow {
            public string Unit, Code, Model, Qty, Uom, Page;
            public string Key { get { return String.Join(" | ", Unit, Code, Model, Qty, Uom); } }
        }
        sealed class WireRow {
            public string Unit, No, Code, Length, Page, Source, Model;
        }
        // Read a placeholder's position once. Each row can have dozens of native objects.
        sealed class Cell {
            public readonly PlaceHolderText Text;
            public readonly double X, Y;
            public Cell(PlaceHolderText text) {
                Text = text;
                var p = text.Location;
                X = p.X;
                Y = Math.Round(p.Y, 2);
            }
        }
        // Units repeat down one form column. Never reuse a rendered translation
        // across pages, language modes or project checks.
        readonly Dictionary<Tuple<double,string>,string> unitText = new Dictionary<Tuple<double,string>,string>();
        string Column(IEnumerable<Cell> row, double x) {
            var matches = row.Where(c => Math.Abs(c.X-x)<0.01).Take(2).ToArray();
            if (matches.Length != 1) return "";
            var text = matches[0].Text;
            if ((x != 259 && x != 262) || text.LanguageMode != TextBase.TextLanguageMode.LangModeAll)
                return Module.SavedText(text).Trim();
            var key = Tuple.Create(x,text.Contents.GetAsString());
            string unit;
            if (!unitText.TryGetValue(key,out unit)) unitText[key] = unit = Module.SavedText(text).Trim();
            return unit;
        }

        // Even a custom connection form can expose the actual connection number.
        // Its other columns may have entirely different meanings and units.
        int ReadWireNumbers(Page page, string unit) {
            int count = 0;
            foreach (var cell in page.AllPlacements.OfType<PlaceHolderText>().Where(t => t.PropDescr.AsInt == 31011)) {
                var source = cell.SourceObject as Connection;
                string number = Module.SavedText(cell).Trim();
                if (number == "") continue;
                jl.Add(new WireRow { Unit=unit, No=number, Page=page.Name, Source=source==null ? "" : source.ObjectIdentifier.ToString() });
                count++;
            }
            return count;
        }

        void ReadReports(Page[] pages) {
            var skipped = new Dictionary<string,int>();
            int count = 0, numberOnly = 0;
            foreach (var g in pages.Where(x => x.PageType == DT.PartsSumList || x.PageType == DT.ConnectionList)) {
                count++;
                var block = g.ReportBlock;
                string form = block == null ? "" : block.FormName;
                var match = Regex.Match(g.Name, @"\.(\d{3}\.[^./]+?)(MX|DL|JL)/[^/]+$");
                var kind = match.Groups[2].Value;
                var unit = match.Groups[1].Value;
                if (!y044 && match.Success) unit = (PageBooks.Key(g).Plant + " " + unit).TrimStart();
                bool jl2 = form == "ZB_Y011_JL2";
                bool known = kind == "JL" ? form == "ZB_JL_WIRE_V2" || jl2 :
                             form == "ZB_" + kind + "_V2" || form == "ZB_Y011_" + kind || form == "ZB_" + kind + "_REF";
                if (!match.Success || !known) {
                    if (g.PageType == DT.ConnectionList) numberOnly += ReadWireNumbers(g,unit);
                    string name = String.IsNullOrEmpty(form) ? "无报表块" : form;
                    if (!skipped.ContainsKey(name)) skipped[name] = 0;
                    skipped[name]++;
                    if (match.Success) (kind == "JL" ? incompleteWires : incomplete).Add(unit);
                    continue;
                }
                unitText.Clear();
                var rows = g.AllPlacements.OfType<PlaceHolderText>().Select(t => new Cell(t)).GroupBy(t => t.Y).ToArray();
                bool valid = rows.Length != 0;
                int withoutCode = 0, incompleteRows = 0;
                foreach (var row in rows) {
                    if (kind == "JL") {
                        double numX = jl2 ? 20 : 27;
                        var wire = new WireRow { Unit=unit, No=Column(row,numX), Code=Column(row,jl2 ? 291.5 : 300),
                            Length=Column(row,jl2 ? 178 : 177), Model=Column(row,jl2 ? 229.5 : 234), Page=g.Name };
                        var tag = row.FirstOrDefault(t => Math.Abs(t.X - numX) < 0.01);
                        var source = tag == null ? null : tag.Text.SourceObject as Connection;
                        wire.Source = source == null ? "" : source.ObjectIdentifier.ToString();
                        if (wire.No == "" || wire.Model == "") valid = false;
                        if (wire.Code == "") withoutCode++;
                        jl.Add(wire);
                    } else {
                        bool isMx = kind == "MX";
                        var code = Column(row, isMx ? 55 : 117.2);
                        if (isMx && code.StartsWith("ZB",StringComparison.Ordinal) && code.EndsWith("MX",StringComparison.Ordinal))
                            code = code.Substring(0,code.Length - 2);
                        var item = new PartRow { Unit=unit, Code=code, Page=g.Name, Model=Column(row,isMx ? 158 : 187.2),
                            Qty=Column(row,isMx ? 241 : 254.8), Uom=Column(row,isMx ? 259 : 262) };
                        if (code == "" && form.EndsWith("_REF",StringComparison.Ordinal)) {
                            // Earlier reference forms allow parts without an order number.
                            var name = Column(row,isMx ? 102 : 147.2);
                            if (name != "" || item.Model != "") {
                                item.Code = "无代号：" + name;
                                withoutCode++;
                            }
                        }
                        if (item.Code == "" || item.Qty == "" || item.Uom == "") {
                            incompleteRows++;
                            incomplete.Add(unit);
                        }
                        (isMx ? mx : dl).Add(item);
                    }
                }
                if (withoutCode > 0) {
                    if (kind == "JL") {
                        summary.AppendLine("  " + g.Name + "　" + withoutCode + " 行无线材代号，只查线号、来源和空线长。");
                        if (y044) findings.Add(g.Name + "　请核对缺少线材代号的 " + withoutCode + " 行。");
                    } else summary.AppendLine("  " + g.Name + "　" + withoutCode + " 行无代号，按名称及规格等字段对照。");
                }
                if (incompleteRows > 0) findings.Add(g.Name + "　" + incompleteRows + " 行缺少代号、数量或单位，已排除，未作完整用量比较。");
                if (!valid) {
                    (kind == "JL" ? incompleteWires : incomplete).Add(unit);
                    findings.Add(g.Name + "　空表、必填列为空或列位置改变，未作完整用量比较。");
                }
            }
            if (count == 0 && !y044) {
                summary.AppendLine("报表　无部件汇总表或连接表，跳过物料对照。");
                return;
            }
            foreach (var item in skipped)
                summary.AppendLine("  " + item.Key + "　" + item.Value + " 页，未匹配图号或表格，跳过列对照。");
            if (numberOnly > 0) summary.AppendLine("  其中 " + numberOnly + " 行仅按线号属性 31011 核对来源。");
            if (count == skipped.Values.Sum() && !y044) return;
            summary.AppendLine("报表行数　MX " + mx.Count + "，DL " + dl.Count + "，JL " + jl.Count);
            var expectedUnits = y044 ? new[] { "622.027", "624.145", "624.147", "624.144" } : new string[0];
            var byMx = mx.ToLookup(x => x.Unit);
            var byDl = dl.ToLookup(x => x.Unit);
            var byJl = jl.Where(x=>x.Unit!="").ToLookup(x => x.Unit);
            int unassigned = jl.Count(x => x.Unit == "");
            if (unassigned > 0) summary.AppendLine("  未按分机归组的接线表　JL " + unassigned + " 行");
            foreach (var unit in expectedUnits.Concat(byMx.Select(g=>g.Key)).Concat(byDl.Select(g=>g.Key)).Concat(byJl.Select(g=>g.Key)).Distinct()) {
                int a = byMx[unit].Count(), b = byDl[unit].Count(), c = byJl[unit].Count();
                summary.AppendLine("  " + unit + "　MX " + a + "，DL " + b + "，JL " + c);
                if (y044 && (a == 0 || b == 0 || c == 0)) {
                    if (a == 0 || b == 0) incomplete.Add(unit);
                    if (c == 0) incompleteWires.Add(unit);
                    findings.Add(unit + "　缺少一类报表，未核对全部用量。");
                }
            }
            var left = mx.Where(Complete).ToLookup(p => p.Key);
            var right = dl.Where(Complete).ToLookup(p => p.Key);
            int same = 0;
            foreach (var part in mx.Concat(dl).Where(Complete).Where(p => byMx.Contains(p.Unit) && byDl.Contains(p.Unit)).GroupBy(p => p.Key)) {
                int m = left[part.Key].Count(), d = right[part.Key].Count();
                same += Math.Min(m,d);
                if (m != d && !incomplete.Contains(part.First().Unit))
                    findings.Add("MX/DL 行不同　" + part.Key + "　" + Join(part.Select(x => x.Page)));
            }
            summary.AppendLine("  MX 与 DL 的分机、代号或名称、规格、数量、单位相符 " + same + " 行");
            CompareMaterials();
        }

        static bool Complete(PartRow part) {
            return part.Code != "" && part.Qty != "" && part.Uom != "";
        }

        void CompareMaterials() {
            var available = new HashSet<string>(dl.Select(p => p.Unit));
            var byCode = dl.ToLookup(p => p.Code);
            var eligible = jl.Where(w => !String.IsNullOrEmpty(w.Code) && !incomplete.Contains(w.Unit) &&
                !incompleteWires.Contains(w.Unit) && available.Contains(w.Unit));
            foreach (var rows in eligible.GroupBy(w => new { w.Unit, w.Code })) {
                string label = rows.Key.Unit + "　" + rows.Key.Code;
                bool cable = rows.Any(w => w.Model.Contains("同轴") || w.Model.Contains("电缆") ||
                    w.Model.Contains("线缆") || w.Model.Contains("同缆"));
                var parts = byCode[rows.Key.Code].Where(p => p.Unit == rows.Key.Unit).ToArray();
                if (parts.Length == 0) {
                    var other = byCode[rows.Key.Code].Select(p => p.Unit + " " + p.Qty + p.Uom).ToArray();
                    string found = other.Length == 0 ? "其他 DL 也未见此代号" : "其他 DL 列有 " + Join(other);
                    string demand = !cable && rows.All(w => Number(w.Length).HasValue)
                        ? "，合计 " + rows.Sum(w => Number(w.Length).Value) + " m" : "";
                    findings.Add(label + "　JL 线号 " + Join(rows.Select(w => w.No)) + demand + "，本分机 DL 未列。" + found + "，核对供料范围。");
                    continue;
                }
                if (!parts.All(p => p.Uom == "米" || p.Uom == "m")) continue;
                if (cable) {
                    findings.Add(label + "　可能共缆，JL " + rows.Count() + " 行不能直接累加为采购米数。请按实际电缆核对。");
                    continue;
                }
                if (rows.Any(w => !Number(w.Length).HasValue) || parts.Any(p => !Number(p.Qty).HasValue)) {
                    findings.Add(label + "　长度或数量不完整，未合计。");
                    continue;
                }
                decimal used = rows.Sum(w => Number(w.Length).Value), listed = parts.Sum(p => Number(p.Qty).Value);
                if (used > listed) findings.Add(label + "　" + rows.First().Model + "，JL 合计 " + used + " m，DL " + listed + " m，相差 " + (used-listed) + " m。");
            }
        }

        sealed class Wire {
            public readonly string Id, No;
            public string Model, Size, Color, Parts, Length;
            public string[] PartNumbers;
            readonly Connection connection;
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
                if (!Regex.IsMatch(name,@"-(?:XT?\d+|PE):[^:]+$") ||
                    (display.Length > name.Length + 1 && display.StartsWith(name + ":", StringComparison.Ordinal))) return display;
                var pin = start ? route.StartConnectionPointPosition : route.EndConnectionPointPosition;
                return pin == null || String.IsNullOrEmpty(pin.Name) ? display : name + ":" + pin.Name;
            }
            public string[] NormalizedEnds(bool y044) {
                return Ends.Select(s => Regex.Replace(y044 ? s.Replace("=Y044+Sch.Y044.","=Y044+")
                    .Replace("=Y044+A4.A1-","=Y044+A4-") : s, @"(-[^:\-]+)\1(?=:)", "$1"))
                    .OrderBy(s => s,StringComparer.Ordinal).ToArray();
            }
        }
        static string Field(string name, string a, string b) {
            return a == b ? "" : name + "　" + (a == "" ? "空" : a) + " → " + (b == "" ? "空" : b);
        }
        static string Difference(Wire a, Wire b) {
            var fields = new[] { Field("线长",a.Length,b.Length), Field("型号",a.Model,b.Model),
                Field("截面/直径",a.Size,b.Size), Field("颜色/编号",a.Color,b.Color), Field("部件",a.Parts,b.Parts) };
            return String.Join("，",fields.Where(s => s != ""));
        }
        void ReadConnections(Connection[] connections, Project project) {
            var schematic = connections.Where(c => !(c is Connection3D) && c.RepresentationType == DT.Circuit)
                .Select(c => new Wire(c)).ToArray();
            var routes = connections.OfType<Connection3D>().ToArray();
            var single = connections.Where(c => c.RepresentationType == DT.CircuitSingleLine && c.IsPlaced).ToArray();
            if (single.Length > 0) {
                var missingEnds = single.Where(c => c.StartSymbolReference == null || c.EndSymbolReference == null).ToArray();
                summary.AppendLine("已放置单线　" + single.Length + " 条，缺少起点或终点对象 " + missingEnds.Length + " 条。");
                foreach (var c in missingEnds)
                    findings.Add("单线连接 " + c.ObjectIdentifier + "　" + (c.Page == null ? "" : c.Page.Name) + "　请核对两端符号。");
            }
            if (schematic.Length == 0 && routes.Length == 0 && jl.Count == 0) {
                summary.AppendLine("连接　无多线、三维或已识别的接线表数据，跳过配对。");
                return;
            }
            var placed = routes.Select(c => new Wire(c)).ToArray();
            var source = schematic.Where(w => w.No != "").ToLookup(w => w.No);
            var target = placed.Where(w => w.No != "").ToLookup(w => w.No);
            var printed = jl.Where(w => w.No != "").ToLookup(w => w.No);
            bool compareRoutes = source.Count > 0 && target.Count > 0;
            if (!compareRoutes) summary.AppendLine("连接　缺少带号的多线或三维连接，跳过多线与三维配对。");
            if (source.Count == 0 && printed.Count > 0)
                summary.AppendLine("  没有带号的多线连接，未核对接线表与多线的对应关系。");
            var missing = new List<string>();
            var unknownEnds = new List<string>();
            var otherEnds = new List<string>();
            var different = new Dictionary<string,string>();
            var blank = jl.Where(w => w.Length == "").ToArray();
            int compared = 0;
            foreach (string n in source.Select(g => g.Key).Union(target.Select(g => g.Key)).Union(printed.Select(g => g.Key))) {
                var c = source[n].ToArray();
                var d = target[n].ToArray();
                var line = printed[n].ToArray();
                if (source.Count > 0 && (line.Length != 0 || (y044 && jl.Count != 0)) &&
                    (c.Length != 1 || line.Length != 1 || line[0].Source != c[0].Id))
                    findings.Add("线号 " + n + "　多线 " + c.Length + " 条，JL " + line.Length + " 行，请核对重复、筛选或来源。");
                if (!compareRoutes) {
                    if (c.Length > 1 && line.Length == 0) findings.Add("多线线号 " + n + " 出现 " + c.Length + " 次，请核对编号范围。");
                    if (d.Length > 1) findings.Add("三维线号 " + n + " 出现 " + d.Length + " 次，请核对编号范围。");
                    continue;
                }
                if (d.Length == 0) {
                    if (c.Length > 0) missing.Add(n);
                    if (c.Length > 1 && line.Length == 0) findings.Add("多线线号 " + n + " 出现 " + c.Length + " 次，请核对编号范围。");
                    continue;
                }
                if (c.Length != 1 || d.Length != 1) {
                    findings.Add("线号 " + n + "　无法唯一配对，多线 " + c.Length + " 条，三维 " + d.Length + " 条。");
                    continue;
                }
                compared++;
                c[0].ReadPairDetails();
                d[0].ReadPairDetails();
                if (c[0].Ends.Concat(d[0].Ends).Any(s => s == "" || s.StartsWith("=+-",StringComparison.Ordinal)))
                    unknownEnds.Add(n);
                else if (!c[0].NormalizedEnds(y044).SequenceEqual(d[0].NormalizedEnds(y044))) otherEnds.Add(n);
                string diff = Difference(c[0],d[0]);
                if (diff != "") different.Add(n,diff);
            }
            summary.AppendLine("多线　" + schematic.Length + " 条，其中带号 " + schematic.Count(w => w.No != "") +
                " 条。三维 " + routes.Length + " 条，已布线 " + routes.Count(d => d.IsRouted) + " 条，无号 " + placed.Count(w => w.No == ""));
            if (compareRoutes) {
                summary.AppendLine("  按唯一线号比对 " + compared + " 对，型号、截面、颜色、部件或原始长度不同 " + different.Count +
                    " 对。");
                summary.AppendLine("  归一后两端地址一致 " + (compared - unknownEnds.Count - otherEnds.Count) +
                    " 对，地址不同 " + otherEnds.Count + " 对，缺少位置或端点 " + unknownEnds.Count + " 对。地址比较仅供定位。");
            }
            if (otherEnds.Count > 0) findings.Add("同号两端地址不同，核对结构及管脚　" + Join(otherEnds.OrderBy(Number)));
            if (unknownEnds.Count > 0) findings.Add("位置或端点不完整，未判定端点对应关系　" + Join(unknownEnds.OrderBy(Number)));
            var bn = schematic.Where(w => w.Color == "BN" && w.Model.Contains("（红）")).ToArray();
            if (bn.Length > 0)
                findings.Add("多线颜色为 BN 但型号写红色，共 " + bn.Length + " 条　" + Join(bn.Select(w => w.No).OrderBy(Number)));
            if (missing.Count > 0) findings.Add("无同号三维记录（含可能的柜间线）　" + Join(missing.OrderBy(Number)));
            if (blank.Length > 0) findings.Add("JL 长度空白　" + Join(blank.Select(w => w.No + "（" + w.Page + "）")));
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
                var models = group.Select(p => p.Model).Where(s => s != "").Distinct().ToArray();
                if (models.Length > 1) findings.Add(group.Key + "　连接引用的项目部件同代号多规格，核对采购合并规则　" + Join(models));
            }
            foreach (var item in parts.Where(p => p.Note.Contains("同缆"))) {
                var match = Regex.Match(item.Note,@"(?<!\d)(\d+(?:[、,，]\s*\d+)+)\s*同缆");
                if (!match.Success) continue;
                var noted = Regex.Split(match.Groups[1].Value,@"[、,，]\s*");
                var actual = used[item.Part].Distinct().OrderBy(Number).ToArray();
                if (noted.Except(actual).Any()) findings.Add(item.Part + "　部件 22006 写有 " + match.Value +
                    "，当前多线引用线号为 " + Join(actual) + "，请核对旧备注。");
            }
        }

        void ReadCablePath(Project p) {
            string path = Value(() => p.Properties[59998]);
            if (path == "") {
                if (y044) findings.Add("未设置 Cable proD 项目路径。");
                return;
            }
            if (!y044 && !path.EndsWith(".hxproj",StringComparison.OrdinalIgnoreCase)) return;
            if (path.StartsWith(@".\",StringComparison.Ordinal) && !File.Exists(Path.Combine(p.ProjectDirectoryPath,path)))
                findings.Add("Cable proD　按工程 .edb 目录解析未找到 " + path + "，请核对关联。");
            else if (!path.StartsWith(@".\",StringComparison.Ordinal))
                summary.AppendLine("Cable proD　路径 " + path + "（未自动验证）");
        }
    }
}
