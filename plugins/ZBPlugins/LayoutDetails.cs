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
using System.Drawing;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.Graphics;
using Text = Eplan.EplApi.DataModel.Graphics.Text;
using Field = ZBPlugins.DetailGrid.Field;
using PointD = Eplan.EplApi.Base.PointD;

namespace ZBPlugins {
    internal static class LayoutDetails {
        internal const string Id="ZBLayoutDetails", Title="布局明细";
        static readonly string[] ModelHeader={"布局空间","设备标识","部件编号","变型","订货号","元件名称","用量","引用对象"};
        static readonly string[] PrintHeader={"安装位置","设备标识","元件名称"};
        internal sealed class Item {
            internal string Space,Device,Part,Variant,Order,Description,Quantity,Source;
            internal Function3D Model;
            internal readonly List<ViewPart> Projections=new List<ViewPart>();
            internal IEnumerable<JumpTarget> Locations(bool model) {
                if(model) {
                    yield return Navigation.Point(Model,"三维元件",Device);
                    yield break;
                }
                foreach(var part in Projections) {
                    var view=part.Group as ViewPlacement;
                    string kind=view==null?"视图部件":ProjectAudit.Direction(view.ViewDirection)+" - "+view.ObjectIdentifier;
                    yield return Navigation.Point(part,kind,Device);
                }
            }
            internal string[] Cells() {return new[]{Space,Device,Part,Variant,Order,Description,Quantity,Source};}
            internal string[] PrintCells(Field[] fields) {
                string tag=Device.Substring(Device.IndexOf('-')+1);
                if(String.IsNullOrEmpty(tag))tag=Device;
                return fields.Select(f=>{
                    switch(f) {
                        case Field.Location:return Space;
                        case Field.Tag:return tag;
                        case Field.Description:return Description+(Quantity=="1" || fields.Contains(Field.Quantity)?"":" × "+Quantity);
                        case Field.Part:return Part;
                        case Field.Variant:return Variant;
                        case Field.Order:return Order;
                        case Field.Quantity:return Quantity;
                        default:return "";
                    }
                }).ToArray();
            }
        }
        internal sealed class Existing {
            internal Text[] Objects;
            internal string[] Values;
            internal DetailGrid Geometry;
            internal string[] Headers;
            internal Field[] Fields;
            internal int Row;
        }
        internal sealed class Sheet {
            internal Page Page;
            internal List<Item> Parts=new List<Item>();
            internal List<Existing> Grid=new List<Existing>();
            internal ReportBlockReference[] Native;
            internal int Views,Stale;
            internal string Warning;
            internal long? Header;
        }
        static string Description(Article a) {
            if(a==null)return "";
            var cn=ToolUi.Value(()=>a.Properties[22004].ToMultiLangString().GetString(ISOCode.Language.L_zh_CN));
            if(cn.Length==0)cn=ToolUi.Value(()=>a.Properties[22004].ToMultiLangString().GetString(ISOCode.Language.L___));
            if(cn.Length==0)cn=ToolUi.Value(()=>{
                var value=a.Properties[22004].ToMultiLangString();
                var langs=new LanguageList();
                return value.GetLanguageList(ref langs)>0?value.GetString(langs.get_Language(0)):"";
            });
            if(cn.Length==0)cn=ToolUi.Value(()=>a.Properties[22002]);
            return cn;
        }
        static List<Existing> FindTable(Placement[] objects,long? selectedHeader=null) {
            var texts=objects.OfType<Text>().Select(t=>new{Text=t,Point=t.Location}).ToArray();
            var segments=objects.OfType<Line>().Select(l=>{
                var a=l.StartPoint;var b=l.EndPoint;return new[]{a.X,a.Y,b.X,b.Y};
            });
            var results=new List<Existing>();
            foreach(var grid in DetailGrid.Detect(segments)) {
                Func<int,int,Text[]> cell=(col,row)=>texts.Where(t=>grid.Contains(col,row,t.Point.X,t.Point.Y))
                    .Select(t=>t.Text).ToArray();
                var headings=Enumerable.Range(0,grid.Columns).Select(j=>cell(j,0)).ToArray();
                if(!headings.All(a=>a.Length==1))continue;
                var titles=headings.Select(a=>a[0]).ToArray();
                if(selectedHeader.HasValue && !titles.Any(t=>t.ObjectIdentifier==selectedHeader.Value))continue;
                var headers=titles.Select(Module.SavedText).ToArray();
                var fields=DetailGrid.HeaderFields(headers,selectedHeader.HasValue);
                if(fields==null)continue;
                ToolUi.Require(results.Count==0,"检测到多个明细表，请在图上选中目标表的一格表头后重试。");
                for(int i=1;i<=grid.Count;i++) {
                    var cells=Enumerable.Range(0,grid.Columns).Select(j=>cell(j,i)).ToArray();
                    ToolUi.Require(cells.All(r=>r.Length==1),"存在缺失或重复的单元格，请在图上核对第 "+i+" 行。");
                    var row=cells.Select(r=>r[0]).ToArray();
                    results.Add(new Existing{Objects=row,Values=row.Select(Module.SavedText).ToArray(),Geometry=grid,Headers=headers,Fields=fields,Row=i});
                }
            }
            if(selectedHeader.HasValue && results.Count==0)
                throw new InvalidOperationException("所选文字未匹配完整表头。请核对列名是否重复、表格边界是否完整，或清空选择。");
            return results;
        }
        internal static Sheet Read(Page page,long? selectedHeader=null,JobStatus job=null) {
            var objects=page.AllFirstLevelPlacements;
            var views=objects.OfType<ViewPlacement>().ToArray();
            var result=new Sheet { Page=page,Views=views.Length,Stale=views.Count(v=>!v.IsUpToDate),
                Native=objects.OfType<ReportBlockReference>().Where(r=>r.ReportBlock!=null &&
                    DocumentTypeManager.IsEvaluationPage(r.ReportBlock.Type)).ToArray() };
            var used=new Dictionary<string,Item>();
            foreach(var view in views) {
                if(job!=null)job.Check();
                string space=view.InstallationSpace==null?"":view.InstallationSpace.VisibleName;
                foreach(var part in view.SubPlacements.OfType<ViewPart>()) {
                    if(job!=null)job.Check();
                    var source=Layout.Source(part);
                    if(source==null)continue;
                    foreach(var a in source.ArticleReferences) {
                        string key=source.ObjectIdentifier+"/"+a.ObjectIdentifier;
                        Item item;
                        if(used.TryGetValue(key,out item)) {
                            item.Projections.Add(part);
                            continue;
                        }
                        var art=a.Article;var desc=Description(art);
                        item=new Item { Model=source,Space=space,Device=source.Name??"",Part=a.PartNr,Variant=a.VariantNr,
                            Order=art==null?"":ToolUi.Value(()=>art.Properties[22003]),
                            Description=desc.Length==0?a.PartNr:desc,Quantity=Convert.ToString(a.Count,CultureInfo.InvariantCulture),Source=key };
                        item.Projections.Add(part);
                        used.Add(key,item);result.Parts.Add(item);
                    }
                }
            }
            result.Parts=result.Parts.OrderBy(r=>r.Space).ThenBy(r=>r.Device).ThenBy(r=>r.Part).ThenBy(r=>r.Source).ToList();
            result.Header=selectedHeader;
            try {result.Grid=FindTable(objects,selectedHeader);} catch(InvalidOperationException e){result.Warning=e.Message;}
            return result;
        }
        static void CheckCell(Text text,DetailGrid grid,int row,int col) {
            var box=text.GetBoundingBox();
            ToolUi.Require(box.Length>=2 && Math.Min(box[0].X,box[1].X)>=grid.X[col]+0.1 &&
                Math.Max(box[0].X,box[1].X)<=grid.X[col+1]-0.1 && Math.Min(box[0].Y,box[1].Y)>=grid.Y[row+1]-0.08 &&
                Math.Max(box[0].Y,box[1].Y)<=grid.Y[row]+0.08,
                "文字超出表格边界，请缩短内容后重试。  "+Module.SavedText(text));
        }
        static string Clean(string s) {
            ToolUi.Require(!String.IsNullOrWhiteSpace(s)&&s.IndexOfAny(new[]{'\r','\n','\t'})<0,"明细单元格必须是单行非空文字。");
            return s.Trim();
        }
        internal static int Edit(Sheet sheet,IList<string[]> rows) {
            ToolUi.Writable(sheet.Page.Project);
            var grid=FindTable(sheet.Page.AllFirstLevelPlacements,sheet.Header);
            ToolUi.Require(grid.Count>0 && grid.Count==rows.Count && rows.Count==sheet.Grid.Count,"表格行数已变化。");
            int count=0;
            int columns=grid[0].Headers.Length;
            ToolUi.Require(grid[0].Headers.SequenceEqual(sheet.Grid[0].Headers) && rows.All(r=>r.Length==columns),
                "表头或列数已变化，请重新预览。");
            for(int i=0;i<grid.Count;i++)for(int j=0;j<columns;j++) {
                CommandHost.Checkpoint();
                var old=sheet.Grid[i];var cell=grid[i].Objects[j];
                if(rows[i][j]==old.Values[j])continue;
                ToolUi.Require(old.Objects[j].Equals(cell) && old.Values[j]==Module.SavedText(cell),
                    "第 "+(i+1)+" 行已修改，请重新预览。");
                var value=Clean(rows[i][j]);
                if(value==old.Values[j])continue;
                var ml=cell.Contents;
                var languages=new LanguageList();
                ToolUi.Require(ml.GetLanguageList(ref languages)==1,"保留含多种语言的文字。");
                var lang=languages.get_Language(0);
                ToolUi.Require(ml.GetString(lang)==old.Values[j],"保留含特殊格式的文字。");
                var next=new MultiLangString();next.AddString(lang,value);cell.Contents=next;
                ToolUi.Require(Module.SavedText(cell)==value,"表格内容回读不一致。");
                CheckCell(cell,grid[i].Geometry,grid[i].Row,j);count++;
            }
            return count;
        }
        internal static void Refresh(Sheet sheet,int[] indices) {
            ToolUi.Writable(sheet.Page.Project);
            var reports=new Reports();
            foreach(int i in indices) {
                CommandHost.Checkpoint();
                var r=sheet.Native[i];
                ToolUi.Require(r.IsValid && r.Page.Equals(sheet.Page) &&
                    sheet.Page.AllFirstLevelPlacements.Any(o=>o.Equals(r)),"明细表对象已变化，请重新选择。");
                reports.Update(r);
            }
            ToolUi.Require(sheet.Page.AllFirstLevelPlacements.OfType<ReportBlockReference>().Count()>=sheet.Native.Length,
                "更新后缺少嵌入报表，已中止。");
        }
        static Line DrawLine(Page p,double x,double y,double xx,double yy) {
            var l=new Line();l.Create(p,new PointD(x,y),new PointD(xx,yy));
            var pen=l.Pen;pen.Width=0.13;pen.ColorId=0;l.Pen=pen;return l;
        }
        internal static void Draw(Page p,IList<string[]> rows,double x,double bottom,double[] widths,double pitch,string[] headers=null) {
            ToolUi.Writable(p.Project);
            headers=headers??PrintHeader;
            ToolUi.Require(DetailGrid.HeaderFields(headers)!=null && widths.Length==headers.Length &&
                rows.All(r=>r.Length==headers.Length),"请核对列宽、表头与明细的列数和内容。");
            var grid=DetailGrid.Create(x,bottom,widths,pitch,rows.Count);
            double top=grid.Y[0];
            ToolUi.Require(x>=0 && bottom>=0 && p.Size.X>=grid.X.Last() && top<=p.Size.Y,
                "表格超出页面，请调整起点、列宽或行数。");
            var first=p.AllFirstLevelPlacements;
            ToolUi.Require(FindTable(first).Count==0,"图上已有可编辑明细，请使用右侧表格修改。");
            foreach(var o in first) {
                var vp=o as ViewPlacement;
                var box=vp==null?o.GetBoundingBox():new[]{vp.Rectangle.LowerLeftCorner,vp.Rectangle.UpperRightCorner};
                ToolUi.Require(box.Length>=2 && (Math.Max(box[0].X,box[1].X)<x-0.5 ||
                    Math.Min(box[0].X,box[1].X)>grid.X.Last()+0.5 || Math.Max(box[0].Y,box[1].Y)<bottom-0.5 ||
                    Math.Min(box[0].Y,box[1].Y)>top+0.5),"该区域已被占用，请调整起点。对象 "+o.ObjectIdentifier);
            }
            // A transaction does not publish new placements to Page.AllFirstLevelPlacements
            // until commit. Re-read their EPLAN handles and geometry before accepting it.
            var added=new List<Placement>();
            foreach(double border in grid.X)added.Add(DrawLine(p,border,bottom,border,top));
            foreach(double border in grid.Y)added.Add(DrawLine(p,x,border,grid.X.Last(),border));
            for(int i=0;i<=rows.Count;i++)for(int j=0;j<grid.Columns;j++) {
                CommandHost.Checkpoint();
                string value=i==0?Clean(headers[j]):Clean(rows[i-1][j]);
                var t=new Text();t.Create(p,value,Math.Min(2.5,Math.Floor(pitch*0.575*100)/100));
                t.TextColorId=(short)(i==0?5:0);t.Justification=TextBase.JustificationType.MiddleCenter;
                t.Location=new PointD(grid.MidX(j),grid.MidY(i));
                CheckCell(t,grid,i,j);added.Add(t);
            }
            var actual=FindTable(added.ToArray());
            ToolUi.Require(added.All(t=>t.IsValid && t.Page.Equals(p)) && actual.Count==rows.Count &&
                actual[0].Headers.SequenceEqual(headers.Select(Clean)) &&
                actual.Select((row,i)=>row.Values.SequenceEqual(rows[i].Select(Clean))).All(match=>match),"新表格无法完整回读。");
        }

        static NumericUpDown Coordinate(decimal value) {
            return new NumericUpDown { DecimalPlaces=2,Minimum=0,Maximum=100000,Value=Math.Max(0,Math.Min(value,100000)),Width=78,Increment=0.5M };
        }
        static void BindNative(Project p,Sheet s) {
            var rows=s.Native.Select(r=>new[]{r.ReportBlock.Type.ToString(),r.ReportBlock.FormName,
                r.ReportBlock.FilterSchemaName,r.ReportBlock.SortSchemaName,r.ObjectIdentifier.ToString()}).ToList();
            var ids=ToolUi.Preview(p,"更新嵌入明细",s.Page.Name+"\r\n按该页的原生表格、筛选和排序重新计算。其他页面、手绘文字和接线数据不参与更新。",
                new[]{"报表类型","表格","筛选","排序","对象"},rows,i=>!p.IsReadOnly,"更新勾选表格",false);
            if(ids.Length==0)return;
            ToolUi.CommitWithProgress(p,"更新布局嵌入报表",()=>Refresh(s,ids),managedUpdate:true);
            ToolUi.Notice("已更新 "+ids.Length+" 张嵌入报表。",Title);
        }
        internal static string Run(Project p,SelectionSet ss) {
            var page=Layout.Choose(p,ss.CurrentlyEdited as Page,"查看明细");if(page==null)return null;
            var chosen=(ss.Selection??new StorableObject[0]).OfType<Text>().Where(t=>page.Equals(t.Page)).ToArray();
            var sheet=CommandHost.Run(Title,job=>{
                job.Report("正在读取布局明细 - "+page.Name);
                var snapshot=Read(page,chosen.Length==1?(long?)chosen[0].ObjectIdentifier:null,job);
                job.Check();
                return snapshot;
            });
            return Show(p,sheet,t=>Navigation.Open(p,t));
        }
        internal static string Show(Project p,Sheet sheet,Action<JumpTarget> open) {
            var page=sheet.Page;
            bool hasGrid=sheet.Grid.Count!=0;
            bool canAdd=!hasGrid && sheet.Native.Length==0 && sheet.Warning==null;
            bool canWrite=!p.IsReadOnly && sheet.Stale==0;
            using(var dlg=ToolUi.Dialog(ToolUi.Caption(page.Name,"布局明细"),1280,780)) {
                var vs=ToolUi.Table(ModelHeader,false);
                vs.Columns[1].FillWeight=155;vs.Columns[2].FillWeight=150;vs.Columns[5].FillWeight=170;
                vs.Columns[0].MinimumWidth=74;vs.Columns[1].MinimumWidth=150;
                vs.Columns[3].MinimumWidth=vs.Columns[6].MinimumWidth=56;
                vs.Columns[7].MinimumWidth=84;
                foreach(var item in sheet.Parts)vs.Rows[vs.Rows.Add(item.Cells())].Tag=item;
                string[] headers=hasGrid?sheet.Grid[0].Headers:PrintHeader;
                Field[] fields=hasGrid?sheet.Grid[0].Fields:DetailGrid.HeaderFields(headers);
                var edits=ToolUi.Table(headers,true);
                edits.MultiSelect=false;
                if(hasGrid)edits.SelectionMode=DataGridViewSelectionMode.CellSelect;
                foreach(var r in sheet.Grid)edits.Rows.Add((object[])r.Values.Clone());
                var split=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,Height=550,SplitterDistance=280};
                split.Panel1.Controls.Add(vs);split.Panel2.Controls.Add(edits);
                split.Panel2Collapsed=!hasGrid && !canAdd;
                var widths=new[]{25.0,30.0,50.0};
                var x=Coordinate((decimal)(page.Size.X-widths.Sum()-10));var y=Coordinate(Math.Min(37,(decimal)page.Size.Y/5));
                var pitch=Coordinate(3.5M);
                var cmd=ToolUi.Buttons();var cancel=ToolUi.Btn("关闭");cancel.DialogResult=DialogResult.Cancel;
                var save=ToolUi.Btn("导出模型明细");var refresh=ToolUi.Btn("更新嵌入明细");
                var copy=ToolUi.Btn(hasGrid?"置入选中行":"选中项加入下表");
                var clear=ToolUi.Btn("清空草稿");var apply=ToolUi.Btn(hasGrid?"写入改动":"生成图上明细");
                bool printed=hasGrid || canAdd;
                copy.Visible=apply.Visible=printed;clear.Visible=canAdd;
                copy.Enabled=canWrite && fields.Any(f=>f!=Field.Unknown && f!=Field.Location);
                apply.Enabled=hasGrid?!p.IsReadOnly:canWrite;
                refresh.Visible=sheet.Native.Length>0;refresh.Enabled=!p.IsReadOnly;
                cmd.Controls.AddRange(new Control[]{cancel,apply,refresh,save,copy,clear});
                var info=ToolUi.Buttons();info.FlowDirection=FlowDirection.LeftToRight;info.Height=37;
                Func<bool> canLeave=()=>{
                    if(!edits.EndEdit())return false;
                    bool dirty=hasGrid ? edits.Rows.Cast<DataGridViewRow>().Any(row=>row.Cells.Cast<DataGridViewCell>()
                        .Any(cell=>Convert.ToString(cell.Value)!=sheet.Grid[row.Index].Values[cell.ColumnIndex])) : edits.Rows.Count>0;
                    return !dirty || ToolUi.Confirm("下表有未写入的内容。定位将关闭窗口并放弃这些改动，是否继续？",Title);
                };
                if(hasGrid) {
                    var cellButton=ToolUi.Btn("定位单元格");
                    info.Controls.Add(cellButton);
                    cellButton.Click+=(s,e)=>{
                        var cell=edits.CurrentCell;
                        if(cell==null)return;
                        var text=sheet.Grid[cell.RowIndex].Objects[cell.ColumnIndex];
                        Navigation.Go(dlg,new[]{Navigation.Point(text,"图上明细")},open,canLeave);
                    };
                }
                info.Controls.Add(new System.Windows.Forms.Label { AutoSize=true, Padding=new Padding(2,5,2,0),
                    Text=hasGrid?"图上明细　双击编辑。置入时仅填已识别的非空模型值，保留安装位置和自定义列。":
                        "新表左下角（mm）　X" });
                if(canAdd) {
                    info.Controls.Add(x);
                    info.Controls.Add(new System.Windows.Forms.Label{Text="Y",Width=24,Padding=new Padding(3,5,0,0)});
                    info.Controls.Add(y);
                    info.Controls.Add(new System.Windows.Forms.Label { AutoSize=true,Padding=new Padding(8,5,0,0),Text="行高"} );
                    info.Controls.Add(pitch);
                    var configure=ToolUi.Btn("设置列与宽度");
                    var dimensions=new System.Windows.Forms.Label{AutoSize=true,Padding=new Padding(4,6,0,0)};
                    System.Action size=()=>dimensions.Text=headers.Length+" 列　总宽 "+widths.Sum().ToString("0.##")+" mm";
                    size();info.Height=46;info.Controls.Add(configure);info.Controls.Add(dimensions);
                    configure.Click+=(s,e)=>{
                        try {
                            var options=ToolUi.Options(ToolUi.Caption(Title,"设置列与宽度"),
                                "各列用竖线 | 分隔。可用安装位置、设备标识、元件名称、部件编号、变型、订货号、数量。至少保留两个可识别字段且包含设备标识或部件编号。\r\n自定义列手动填写。更改列名或顺序前请先清空草稿。",
                                new ToolUi.Input("表头",String.Join(" | ",headers)),
                                new ToolUi.Input("列宽（mm）",String.Join(" | ",widths.Select(n=>n.ToString("0.##",CultureInfo.InvariantCulture)))));
                            if(options==null)return;
                            var titles=options[0].Split('|').Select(v=>v.Trim()).ToArray();
                            var map=DetailGrid.HeaderFields(titles);
                            var sizes=options[1].Split('|').Select(v=>Double.Parse(v.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture)).ToArray();
                            ToolUi.Require(map!=null && sizes.Length==titles.Length && sizes.All(v=>v>1 && v<100000),
                                "请检查列名、列数及宽度，每一列都需要独立的有效宽度。");
                            if(!headers.SequenceEqual(titles)){
                                ToolUi.Require(edits.Rows.Count==0,"请先清空草稿再调整列名和顺序。");
                                edits.Columns.Clear();
                                foreach(string title in titles)edits.Columns.Add(new DataGridViewTextBoxColumn{
                                    HeaderText=title,MinimumWidth=95,SortMode=DataGridViewColumnSortMode.NotSortable});
                                headers=titles;fields=map;
                            }
                            if((double)x.Value+sizes.Sum()>page.Size.X)x.Value=Math.Max(0,(decimal)(page.Size.X-sizes.Sum()-10));
                            widths=sizes;size();
                        } catch(Exception err){ToolUi.Notice(err.Message,Title,dlg,true);}
                    };
                }
                info.Dock=DockStyle.Top;split.Panel2.Controls.Add(info);
                var intro=ToolUi.Intro("视图 "+sheet.Views+"　部件引用 "+sheet.Parts.Count+"　嵌入报表 "+sheet.Native.Length+
                    "　明细 "+sheet.Grid.Count+" 行　双击上表定位三维元件。"+
                    "\r\n"+(sheet.Stale>0?"有 "+sheet.Stale+" 个过期视图。模型清单可能滞后，置入前请先用原生“更新模型视图”。":
                    sheet.Warning??(p.IsReadOnly?"当前工程只读。":"上表来自模型视图，实际采购数量以项目报表为准。")),55);
                var top=new Panel {Dock=DockStyle.Top,Height=76};
                var actions=new Panel{Dock=DockStyle.Right,Width=234};
                var jumpBar=ToolUi.Buttons();
                var modelButton=ToolUi.Btn("定位三维");var viewButton=ToolUi.Btn("定位投影");
                jumpBar.Controls.Add(viewButton);jumpBar.Controls.Add(modelButton);
                var summary=intro.Text;
                actions.Controls.Add(Navigation.Search(dlg,vs,modelButton,"查找设备、部件或订货号",count=>{
                    viewButton.Enabled=count>0;
                    intro.Text=count==sheet.Parts.Count?summary:summary+"\r\n模型列表显示 "+count+" 项，导出仍包含全部模型明细。";
                }));
                actions.Controls.Add(jumpBar);
                intro.Dock=DockStyle.Fill;top.Controls.Add(intro);top.Controls.Add(actions);
                Action<DataGridViewRow,bool> locate=(row,model)=>{
                    if(row!=null)Navigation.Go(dlg,((Item)row.Tag).Locations(model),open,canLeave);
                };
                modelButton.Enabled=viewButton.Enabled=sheet.Parts.Count>0;
                Navigation.OnActivate(vs,row=>locate(row,true));
                modelButton.Click+=(s,e)=>locate(vs.CurrentRow,true);
                viewButton.Click+=(s,e)=>locate(vs.CurrentRow,false);
                dlg.Controls.Add(split);dlg.Controls.Add(cmd);dlg.Controls.Add(top);dlg.CancelButton=cancel;
                string result=null;
                save.Click+=(s,e)=>{
                    try {ToolUi.Notice(ToolUi.SaveSheet(p,Title,ModelHeader,sheet.Parts.Select(q=>q.Cells())),"模型明细已导出",dlg);}
                    catch(Exception err){ToolUi.Notice(err.Message,Title,dlg,true);}
                };
                refresh.Click+=(s,e)=>{
                    try {BindNative(p,sheet);}catch(System.OperationCanceledException){}
                    catch(Exception err){ToolUi.Notice(err.Message,Title,dlg,true);}
                };
                clear.Click+=(s,e)=>edits.Rows.Clear();
                copy.Click+=(s,e)=>{
                    var sel=vs.SelectedRows.Cast<DataGridViewRow>().OrderBy(r=>r.Index).ToArray();
                    if(!hasGrid) {
                        foreach(var r in sel) {
                            if(edits.Rows.Cast<DataGridViewRow>().Any(old=>Object.Equals(old.Tag,r.Index)))continue;
                            int idx=edits.Rows.Add(sheet.Parts[r.Index].PrintCells(fields));edits.Rows[idx].Tag=r.Index;
                        }
                    } else if(sel.Length==1 && edits.CurrentRow!=null) {
                        var src=sheet.Parts[sel[0].Index].PrintCells(fields);
                        for(int j=0;j<fields.Length;j++)
                            if(fields[j]!=Field.Location && !String.IsNullOrWhiteSpace(src[j]))edits.CurrentRow.Cells[j].Value=src[j];
                    } else ToolUi.Notice("请在模型表和图上明细中各选一行。",Title,dlg);
                };
                apply.Click+=(s,e)=>{
                    try {
                        edits.EndEdit();
                        var rows=edits.Rows.Cast<DataGridViewRow>().Select(r=>r.Cells.Cast<DataGridViewCell>()
                            .Select(c=>Convert.ToString(c.Value)).ToArray()).ToList();
                        ToolUi.Require(rows.Count>0,"请先加入要生成的行。");
                        int count=hasGrid?rows.SelectMany((row,i)=>row.Where((v,j)=>v!=sheet.Grid[i].Values[j])).Count():rows.Count;
                        ToolUi.Require(count>0,"明细表内容没有变化。");
                        if(!ToolUi.Confirm(page.Name+"\r\n"+(hasGrid?"写入 "+count+" 个改动单元格？":
                            "在 ("+x.Value+", "+y.Value+") 新增 "+count+" 行明细？请确认避开图框和标题栏。"),Title))return;
                        int changed=0;
                        double left=(double)x.Value,bottom=(double)y.Value,height=(double)pitch.Value;
                        CommandHost.Run(Title,job=>{
                            job.Report("正在复核布局明细");
                            ToolUi.Commit(p,Title,()=>{
                                var now=Read(page,sheet.Header,job);
                                ToolUi.Require((hasGrid || now.Stale==0) && now.Parts.Select(r=>String.Join("\t",r.Cells())).SequenceEqual(
                                    sheet.Parts.Select(r=>String.Join("\t",r.Cells()))),"视图在预览后已变化。");
                                job.Check();
                                job.Report("正在写入图上明细");
                                if(hasGrid)changed=Edit(sheet,rows);else Draw(page,rows,left,bottom,widths,height,headers);
                                job.Check();
                            });
                            return changed;
                        });
                        result=hasGrid?"已更新 "+changed+" 格布局文字。":"已生成 "+rows.Count+" 行可编辑的布局明细。";
                        dlg.DialogResult=DialogResult.OK;
                    }catch(System.OperationCanceledException){}
                    catch(Exception err){ToolUi.Notice(err.Message,Title,dlg,true);}
                };
                dlg.ShowDialog();return result;
            }
        }
    }
    public sealed class LayoutDetailsAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=LayoutDetails.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(LayoutDetails.Title,LayoutDetails.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
