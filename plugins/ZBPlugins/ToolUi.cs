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
using Eplan.EplApi.Gui;
using Eplan.EplApi.DataModel.E3D;
using Form = System.Windows.Forms.Form;
using Button = System.Windows.Forms.Button;
using Label = System.Windows.Forms.Label;

namespace ZBPlugins {
    internal static class ToolUi {
        internal static IEnumerable<Placement3D> Children(Placement3D root) {
            foreach (var item in root.Children) {
                CommandHost.Checkpoint();
                yield return item;
                foreach (var child in Children(item)) yield return child;
            }
        }
        internal static string Value(Func<object> getter) {
            try { return Convert.ToString(getter(), CultureInfo.InvariantCulture) ?? ""; }
            catch (EmptyPropertyException) { return ""; }
            catch (PropertyNotFoundException) { return ""; }
        }
        internal static void Require(bool ok, string message) {
            if (!ok) throw new InvalidOperationException(message);
        }
        internal static void Writable(Project p) {
            Require(p != null && p.IsValid && !p.IsReadOnly, "请在可编辑的工程中执行写入。");
        }
        internal static void CommitWithProgress(Project p,string title,System.Action operation,bool managedUpdate=false) {
            CommandHost.Run(title,job=>{
                Commit(p,title,()=>{
                    job.Check();
                    operation();
                    job.Check();
                },managedUpdate);
                return true;
            });
        }
        internal static void Commit(Project p, string title, System.Action operation, bool managedUpdate=false) {
            Writable(p);
            // A nested SafetyPoint can share an outer undo step. Scope an explicit
            // transaction to our own edits and close it before rollback or commit.
            // HEServices.Reports.Update manages its own database transactions.
            using (var safety = SafetyPoint.Create()) {
                try {
                    using (var undo = new UndoManager().CreateUndoStep()) {
                        undo.SetUndoDescription(title);
                        var manager=new TransactionManager(p);
                        if (managedUpdate || manager.IsTransactionRunning || manager.IsEplanTransactionRunning) {
                            operation();
                        } else {
                            using (var tx=manager.CreateTransaction()) {
                                try { operation(); }
                                catch { tx.Abort(); throw; }
                                tx.Commit();
                            }
                        }
                    }
                    safety.Commit();
                } catch {
                    safety.Rollback();
                    throw;
                }
            }
        }
        internal static bool Confirm(string message,string title) {
            return Notice(message,title,Form.ActiveForm,false,true);
        }
        internal static bool Notice(string message,string title,IWin32Window owner=null,bool warning=false,bool confirm=false) {
            using(var dlg=new PluginForm {Text=title,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                Padding=new Padding(14,12,14,4),StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent}) {
                var buttons=Buttons();
                var close=Btn(confirm?"取消":"确定");
                close.DialogResult=confirm?DialogResult.Cancel:DialogResult.OK;
                dlg.CancelButton=dlg.AcceptButton=close;
                buttons.Controls.Add(close);
                if(confirm) {
                    var yes=Btn("确定");yes.DialogResult=DialogResult.OK;
                    buttons.Controls.Add(yes);
                }
                // Use a selectable view for long results, project paths and diagnostics.
                var body=new TextBox {Multiline=true,ReadOnly=true,TabStop=false,BorderStyle=BorderStyle.None,
                    Dock=DockStyle.Fill,Text=(message??"").Replace("\r\n","\n").Replace("\n","\r\n"),WordWrap=true};
                var content=new Panel {Dock=DockStyle.Fill,BackColor=PluginTheme.Field,Padding=new Padding(12,10,12,10)};
                content.Controls.Add(body);
                var mark=new Panel{Dock=DockStyle.Left,Width=3,BackColor=warning?PluginTheme.Warning:PluginTheme.Accent};
                var size=TextRenderer.MeasureText(body.Text,dlg.Font,new Size(568,0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
                int max=Math.Min(420,Screen.FromPoint(Cursor.Position).WorkingArea.Height/2);
                if(size.Height+10>max)body.ScrollBars=ScrollBars.Vertical;
                dlg.ClientSize=new Size(650,Math.Max(62,Math.Min(max,size.Height+18))+buttons.Height+dlg.Padding.Vertical+20);
                dlg.Controls.Add(content);dlg.Controls.Add(mark);dlg.Controls.Add(buttons);
                dlg.Shown+=(s,e)=>close.Focus();
                return dlg.ShowDialog(owner)==DialogResult.OK;
            }
        }
        internal static bool Execute(string title, Func<Project, SelectionSet, string> action) {
            try {
                var selection = new SelectionSet { LockProjectByDefault=false, LockSelectionByDefault=false };
                var project = selection.GetCurrentProject(false);
                Require(project != null, "请先在页导航器中激活要处理的工程。");
                var message = action(project, selection);
                if (!String.IsNullOrWhiteSpace(message)) {
                    Module.Log(title + " " + message);
                    Notice(message,title);
                }
                return true;
            } catch (System.OperationCanceledException) {
                Module.Log(title+" 用户已取消");
                return true;
            } catch (Exception e) {
                Module.Log(title + " " + e);
                Notice(e.Message,title,warning:true);
                return false;
            }
        }

        internal static string SaveSheet(Project project, string title, string[] header, IEnumerable<string[]> data) {
            return SaveSheet(project.ProjectLinkFilePath,project.ProjectName,title,header,data);
        }
        internal static string SaveSheet(string link,string projectName,string title,string[] header,IEnumerable<string[]> data) {
            string folder = PdfOutput.DirectoryFor(link);
            Directory.CreateDirectory(folder);
            string path = ToolRules.NewPath(folder, projectName + "_" + title) + ".csv";
            ToolRules.Csv(path, new[] { header }.Concat(data));
            Module.Log("CSV " + path);
            return path;
        }

        internal static Button Btn(string title) {
            var button=new PluginButton {Text=title,AutoSize=true,MinimumSize=new Size(106,26),
                Margin=new Padding(4,6,4,4),Padding=new Padding(6,0,6,0)};
            PluginTheme.StyleButton(button);
            return button;
        }
        internal static string Caption(params string[] parts){return String.Join(" - ",parts);}
        internal static Form Dialog(string title, int w, int h) {
            return new PluginForm {Text=Caption("ZBPlugins",title),Width=w,Height=h,
                MinimumSize=new Size(760,430),Padding=new Padding(10,6,10,4)};
        }
        internal static DataGridView Table(string[] headers, bool editable) {
            var grid = new PluginGrid {
                Dock=DockStyle.Fill, AllowUserToResizeRows=false, AllowUserToAddRows=false,
                AllowUserToDeleteRows=false, RowHeadersVisible=false, ReadOnly=!editable,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=true,
                ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText
            };
            PluginTheme.StyleTable(grid);
            // Routing creates detached rows before the grid has a parent font.
            // Reserve the line height at the current display scale up front.
            using(var body=PluginTheme.BodyFont())grid.RowTemplate.Height=Math.Max(25,body.Height+6);
            grid.DefaultCellStyle.Padding=new Padding(3,0,3,0);
            grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(3,3,3,3);
            for (int i=0; i<headers.Length; i++) {
                var col = new DataGridViewTextBoxColumn { HeaderText=headers[i], MinimumWidth=95,
                    SortMode=DataGridViewColumnSortMode.NotSortable };
                grid.Columns.Add(col);
            }
            return grid;
        }
        internal static DataGridViewRow Row(DataGridView grid,object tag,params object[] values) {
            var row=(DataGridViewRow)grid.RowTemplate.Clone();
            row.CreateCells(grid,values);row.Tag=tag;
            return row;
        }
        internal static void AddRows(DataGridView grid,IEnumerable<DataGridViewRow> rows) {
            var items=rows as DataGridViewRow[]??rows.ToArray();
            if(items.Length!=0)grid.Rows.AddRange(items);
        }
        internal static Label Intro(string text, int height) {
            return new Label { Text=text, Dock=DockStyle.Top, Height=height, AutoEllipsis=true,
                TextAlign=ContentAlignment.MiddleLeft, Padding=new Padding(3,0,0,5) };
        }
        internal static FlowLayoutPanel Buttons() {
            return new FlowLayoutPanel { Height=44, Dock=DockStyle.Bottom,
                FlowDirection=FlowDirection.RightToLeft, WrapContents=false, AutoScroll=true };
        }


        internal sealed class Input {
            internal readonly string Label,Value,Filter;
            internal readonly string[] Choices;
            internal Input(string label,string value="",string filter="",string[] choices=null) {
                Label=label;Value=value;Filter=filter;Choices=choices;
            }
        }
        // Values belong to the current invocation. Paths from one project never become
        // implicit write targets when the navigator switches projects.
        internal static string[] Options(string title,string note,params Input[] fields) {
            using(var dlg=Dialog(title,860,Math.Max(345,fields.Length*36+182))) {
                dlg.MinimumSize=new Size(660,310);
                var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=fields.Length+1,AutoScroll=true};
                body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,185));
                body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                body.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var values=new List<Control>();
                for(int i=0;i<fields.Length;i++) {
                    var field=fields[i];
                    body.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
                    body.Controls.Add(Intro(field.Label,34),0,i);
                    if(field.Choices!=null) {
                        var combo=new PluginCombo{Dock=DockStyle.Fill,Margin=new Padding(4,6,6,4)};
                        combo.Items.AddRange(field.Choices);combo.SelectedItem=field.Value;
                        values.Add(combo);body.Controls.Add(combo,1,i);
                        continue;
                    }
                    var edit=new TextBox{Text=field.Value??"",Dock=DockStyle.Fill,Margin=new Padding(4,6,6,4)};
                    values.Add(edit);
                    body.Controls.Add(edit,1,i);
                    if(field.Filter.Length==0)continue;
                    var browse=Btn("浏览…");body.Controls.Add(browse,2,i);
                    browse.Click+=(sender,args)=>{
                        if(field.Filter=="folder") {
                            using(var pick=new FolderBrowserDialog{Description=field.Label,ShowNewFolderButton=false}) {
                                if(Directory.Exists(edit.Text))pick.SelectedPath=edit.Text;
                                if(pick.ShowDialog(dlg)==DialogResult.OK)edit.Text=pick.SelectedPath;
                            }
                        } else {
                            using(var pick=new OpenFileDialog{Title=field.Label,Filter=field.Filter,CheckFileExists=true,RestoreDirectory=true}) {
                                if(pick.ShowDialog(dlg)==DialogResult.OK)edit.Text=pick.FileName;
                            }
                        }
                    };
                }
                var bar=Buttons();var cancel=Btn("取消");var accept=Btn("继续");
                cancel.DialogResult=DialogResult.Cancel;accept.DialogResult=DialogResult.OK;
                bar.Controls.AddRange(new Control[]{cancel,accept});dlg.CancelButton=cancel;dlg.AcceptButton=accept;
                dlg.Controls.Add(body);dlg.Controls.Add(bar);dlg.Controls.Add(Intro(note,64));
                if(dlg.ShowDialog()!=DialogResult.OK)return null;
                return values.Select(v=>v.Text.Trim()).ToArray();
            }
        }

        internal static DialogResult Choice(string title,string first,string left,string second,string right,string note) {
            using(var dlg=Dialog(title,820,430)) {
                var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,
                    WrapContents=false,AutoScroll=true};
                var a=Btn(first);var b=Btn(second);var cancel=Btn("取消");
                a.DialogResult=DialogResult.Yes;b.DialogResult=DialogResult.No;cancel.DialogResult=DialogResult.Cancel;
                var t1=new Label{AutoSize=true,Text=left,Padding=new Padding(4,2,4,20)};
                var t2=new Label{AutoSize=true,Text=right,Padding=new Padding(4,2,4,20)};
                var t3=new Label{AutoSize=true,Text=note,Padding=new Padding(4,2,4,8)};
                body.Controls.AddRange(new Control[]{a,t1,b,t2,t3,cancel});
                body.SizeChanged+=(s,e)=>{
                    foreach (var line in new[]{t1,t2,t3}) line.MaximumSize=new Size(Math.Max(320,body.ClientSize.Width-36),0);
                };
                dlg.CancelButton=cancel;dlg.Controls.Add(body);
                return dlg.ShowDialog();
            }
        }

        // Use the original source index for every write, even if the viewport
        // has been filtered or an offscreen check box has never been drawn.
        internal sealed class PreviewList {
            internal readonly DataGridView Grid;
            internal int[] Visible {get;private set;}
            internal int Count {get;private set;}
            internal event System.Action Changed;
            readonly IList<string[]> data;
            readonly bool[] eligible,marked;
            readonly int[] all;

            internal PreviewList(string[] headers,IList<string[]> items,Func<int,bool> allowed,bool selectAll,bool together){
                data=items;
                all=Enumerable.Range(0,data.Count).ToArray();
                eligible=all.Select(allowed).ToArray();
                marked=eligible.Select(ok=>ok && selectAll).ToArray();
                Count=marked.Count(on=>on);
                Visible=all;
                Grid=Table(headers,true);
                foreach(DataGridViewColumn col in Grid.Columns)col.ReadOnly=true;
                Grid.Columns.Insert(0,new DataGridViewCheckBoxColumn {
                    HeaderText="选择", Width=56, AutoSizeMode=DataGridViewAutoSizeColumnMode.None,
                    SortMode=DataGridViewColumnSortMode.NotSortable,Visible=!together });
                Grid.VirtualMode=true;
                Grid.CellValueNeeded+=(s,e)=>{
                    if(e.RowIndex<0 || e.RowIndex>=Visible.Length || e.ColumnIndex<0)return;
                    int i=Visible[e.RowIndex];
                    if(e.ColumnIndex==0)e.Value=marked[i];
                    else if(e.ColumnIndex<=data[i].Length)e.Value=data[i][e.ColumnIndex-1];
                };
                Grid.CellFormatting+=(s,e)=>{
                    if(e.RowIndex>=0 && e.RowIndex<Visible.Length && !eligible[Visible[e.RowIndex]])
                        e.CellStyle.ForeColor=PluginTheme.Muted;
                };
                Grid.CellBeginEdit+=(s,e)=>{if(!eligible[Visible[e.RowIndex]] || together)e.Cancel=true;};
                Grid.CurrentCellDirtyStateChanged+=(s,e)=>{
                    if(Grid.IsCurrentCellDirty)Grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                };
                Grid.CellValuePushed+=(s,e)=>{
                    if(together || e.ColumnIndex!=0 || e.RowIndex<0 || e.RowIndex>=Visible.Length)return;
                    Set(Visible[e.RowIndex],Object.Equals(e.Value,true));
                    if(Changed!=null)Changed();
                };
                Grid.RowCount=all.Length;
            }
            void Set(int index,bool on){
                if(!eligible[index] || marked[index]==on)return;
                marked[index]=on;Count+=on?1:-1;
            }
            internal void Mark(bool on){
                Grid.EndEdit();
                foreach(int i in on?Visible:all)Set(i,on);
                Grid.InvalidateColumn(0);
                if(Changed!=null)Changed();
            }
            internal int[] Checked(){return all.Where(i=>eligible[i] && marked[i]).ToArray();}
            internal void Filter(string text){
                Grid.EndEdit();
                string query=text.Trim();
                var items=query.Length==0?all:all.Where(i=>data[i].Any(
                    t=>(t??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
                Grid.SuspendLayout();
                try{
                    Grid.Rows.Clear();
                    Visible=items;Grid.RowCount=items.Length;
                    if(items.Length>0)Grid.CurrentCell=Grid.Rows[0].Cells[1];
                }finally{Grid.ResumeLayout();}
                if(Changed!=null)Changed();
            }
        }

        // One place to read and copy paths, formulas and values that do not fit in a column.
        static TextBox Details(PreviewList list,string[] headers,IList<string[]> data) {
            var grid=list.Grid;
            var box=new TextBox{Dock=DockStyle.Bottom,ReadOnly=true,Multiline=true,Height=80,
                WordWrap=true,ScrollBars=ScrollBars.Vertical};
            System.Action show=()=>{
                var r=grid.CurrentRow;
                if(r==null || r.Index<0 || r.Index>=list.Visible.Length){box.Clear();return;}
                var values=data[list.Visible[r.Index]];
                var summary=new List<string>();
                var content=new List<string>();
                for(int j=0;j<headers.Length;j++) {
                    string val=values[j]??"";
                    if(val.Length==0)continue;
                    string pair=headers[j]+"  "+val;
                    if(val.Length>22 || headers[j].Contains("路径") || headers[j].Contains("文件名"))
                        content.Add(pair);
                    else summary.Add(pair);
                }
                if(summary.Count>0) content.Insert(0,String.Join("　　",summary));
                box.Text=String.Join("\r\n",content);
                box.SelectionStart=0;box.ScrollToCaret();
            };
            grid.CurrentCellChanged+=(s,e)=>show();grid.VisibleChanged+=(s,e)=>show();
            return box;
        }

        // The checked rows are the entire write set. Search only changes which rows are visible.
        internal static int[] Preview(Project project, string title, string description, string[] headers,
            IList<string[]> data, Func<int,bool> allowed, string applyText, bool selectAll, bool together=false,
            Func<int[],string> draft=null) {
            using (var dlg=Dialog(Caption(project.ProjectName,title),1150,670)) {
                var list=new PreviewList(headers,data,allowed,selectAll,together);
                var grid=list.Grid;
                var details=Details(list,headers,data);
                var filter=new TextBox { Dock=DockStyle.Fill, Margin=new Padding(4) };
                GridKeys.Find(dlg,filter,grid);
                var filterBar=new TableLayoutPanel { Dock=DockStyle.Top, ColumnCount=3, RowCount=1,Height=36 };
                filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,70));
                filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,210));
                var stats=new Label { Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleRight };
                filterBar.Controls.Add(Intro("查找",32),0,0);filterBar.Controls.Add(filter,1,0);filterBar.Controls.Add(stats,2,0);
                var buttons=Buttons();
                var close=Btn("关闭");close.DialogResult=DialogResult.Cancel;dlg.CancelButton=close;
                var accept=Btn(applyText);
                var save=Btn("导出所有行 CSV");
                var sel=Btn("勾选可见行");var none=Btn("取消全部勾选");
                buttons.Controls.AddRange(new Control[]{close,accept,save,none,sel});
                if(together) {sel.Visible=false;none.Visible=false;}
                if(draft!=null) {
                    var export=Btn("另存可见行改名草稿");buttons.Controls.Add(export);
                    export.Click+=(s,e)=>{
                        try{
                            string file=draft(list.Visible.ToArray());
                            Notice("草稿已保存。请用文本编辑器填写第 5 列，删除已核对行开头的 #，然后在校准宏路径时选择该清单。\r\n"+file,"导出改名草稿",dlg);
                        }catch(Exception err){Notice(err.Message,"导出失败",dlg,true);}
                    };
                }
                System.Action refresh=()=>{
                    accept.Enabled=list.Count>0;
                    stats.Text="可见 "+grid.RowCount+" / "+data.Count+(together?"　可处理 ":"　共勾选 ")+list.Count;
                };
                list.Changed+=refresh;
                filter.TextChanged+=(s,e)=>list.Filter(filter.Text);
                sel.Click+=(s,e)=>list.Mark(true);
                none.Click+=(s,e)=>list.Mark(false);
                accept.Click+=(s,e)=>{
                    grid.EndEdit();
                    var count=list.Count;
                    if(count>0 && Confirm(Caption(project.ProjectName,title)+"\r\n"+applyText+"，共 "+count+
                        (together?" 项（整组处理，包含隐藏行）。":" 项（含筛选后隐藏的勾选行）。")+"\r\n确认继续？",title)) dlg.DialogResult=DialogResult.OK;
                };
                save.Click+=(s,e)=>{
                    try { Notice(SaveSheet(project,title,headers,data),"CSV 已导出",dlg); }
                    catch(Exception err) { Notice(err.Message,"导出失败",dlg,true); }
                };
                dlg.Controls.Add(grid);dlg.Controls.Add(details);dlg.Controls.Add(filterBar);
                dlg.Controls.Add(Intro(description,58));dlg.Controls.Add(buttons);
                refresh();
                return dlg.ShowDialog()==DialogResult.OK ? list.Checked() : new int[0];
            }
        }
    }
}
