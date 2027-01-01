using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins {
    internal sealed class PdfOptionsDialog:PluginForm {
        readonly PdfPlan plan;
        readonly ComboBox range=Picker("范围",178,"合并全工程","指定分册 - 每册一份","选页合并");
        readonly ComboBox color=Picker("颜色",99,"彩色","灰度","黑白");
        readonly TextBox search=new TextBox{Width=155,AccessibleName="搜索列表"};
        readonly TextBox folder=new TextBox{Dock=DockStyle.Fill,AccessibleName="输出目录"};
        readonly TextBox name=new TextBox{Dock=DockStyle.Fill,AccessibleName="文件名"};
        readonly CheckBox timestamp=new PluginCheckBox{Text="添加时间戳",AutoSize=true,Checked=true,Margin=new Padding(5,5,0,0)};
        readonly Label sample=Caption(""),stats=Caption("");
        readonly Button visible=Small("勾选可见"),remove=Small("取消全部"),active=Small("仅当前页"),selected=Small("导航器所选");
        readonly Button export=ToolUi.Btn("导出 PDF");
        readonly DataGridView grid=ToolUi.Table(new[]{"序号","完整页名","页描述","分册"},true);
        readonly string[][] pageRows,bookRows;
        int[] displayed=new int[0];
        bool showingBooks;
        bool filling;
        bool Books {get{return plan.Range==PdfRange.Books;}}
        bool Whole {get{return plan.Range==PdfRange.Whole;}}

        static PluginCombo Picker(string label,int width,params string[] items) {
            var box=new PluginCombo {AccessibleName=label,DropDownStyle=ComboBoxStyle.DropDownList,Width=width,Margin=new Padding(4,7,8,0)};
            box.Items.AddRange(items);box.SelectedIndex=0;return box;
        }
        static Button Small(string text) {
            var b=ToolUi.Btn(text);b.MinimumSize=new Size(77,26);b.Margin=new Padding(3,5,4,0);return b;
        }
        static Label Caption(string text) {
            return new Label {Text=text,AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,
                Dock=DockStyle.Fill,Margin=new Padding(3,0,4,0)};
        }
        static Label TagLabel(string text) {
            return new Label{Text=text,AutoSize=true,Margin=new Padding(6,10,2,0)};
        }
        static FlowLayoutPanel Strip() {
            return new FlowLayoutPanel{Dock=DockStyle.Top,Height=38,WrapContents=false,AutoScroll=true};
        }
        internal PdfOptionsDialog(PdfPlan options) {
            plan=options;
            pageRows=plan.All.Select((p,i)=>new[]{(i+1).ToString(),p.Name,p.Description,PdfPlan.BookLabel(p.Key)}).ToArray();
            bookRows=plan.Groups.Select(g=>new[]{g.Count().ToString(),PdfPlan.BookLabel(g.Key),g.First().Name,g.Last().Name}).ToArray();
            Text=ToolUi.Caption("ZBPlugins",plan.Project,Module.PdfOptionsTitle);
            ClientSize=new Size(1000,650);MinimumSize=new Size(810,515);
            Padding=new Padding(10,4,10,4);
            plan.Range=PdfRange.Whole;
            name.Text="{工程}";folder.Text=plan.Folder;
            var header=Strip();var clear=Small("清空");
            search.Margin=new Padding(6,7,4,0);
            header.Controls.AddRange(new Control[]{TagLabel("导出范围"),range,TagLabel("颜色"),color,TagLabel("查找"),search,clear});
            var actions=Strip();
            actions.Controls.AddRange(new Control[]{visible,remove,active,selected});
            var banner=Caption("全工程按页导航器顺序合并为一份 PDF。查找仅筛选列表。");
            banner.ForeColor=PluginTheme.Secondary;banner.Height=33;banner.Dock=DockStyle.Top;
            foreach(DataGridViewColumn column in grid.Columns)column.ReadOnly=true;
            grid.Columns.Insert(0,new DataGridViewCheckBoxColumn{HeaderText="",Width=32,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,
                SortMode=DataGridViewColumnSortMode.NotSortable});
            grid.Name="PdfItems";grid.MultiSelect=false;
            grid.Columns[1].MinimumWidth=59;grid.Columns[1].FillWeight=26;
            grid.Columns[2].FillWeight=170;grid.Columns[3].FillWeight=140;grid.Columns[4].FillWeight=100;
            grid.VirtualMode=true;
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0 || e.RowIndex>=displayed.Length || e.ColumnIndex<0)return;
                int index=displayed[e.RowIndex];
                if(e.ColumnIndex==0)e.Value=IsMarked(index);
                else e.Value=(showingBooks?bookRows:pageRows)[index][e.ColumnIndex-1];
            };
            grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            grid.CellValuePushed+=(s,e)=>{
                if(filling || Whole || showingBooks!=Books || e.RowIndex<0 || e.RowIndex>=displayed.Length || e.ColumnIndex!=0)return;
                Mark(displayed[e.RowIndex],Object.Equals(e.Value,true));Preview();
            };
            grid.CellDoubleClick+=(s,e)=>{
                if(Whole || e.RowIndex<0 || e.ColumnIndex<=0)return;
                var cell=grid.Rows[e.RowIndex].Cells[0];cell.Value=!Object.Equals(cell.Value,true);
            };
            var settings=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=127,ColumnCount=3,RowCount=4,Padding=new Padding(0,5,0,0)};
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,75));
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,114));
            foreach(int h in new[]{34,32,24,30})settings.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            var browse=Small("选择目录…");browse.Dock=DockStyle.Fill;browse.Margin=new Padding(3,1,0,4);
            settings.Controls.Add(Caption("输出目录"),0,0);settings.Controls.Add(folder,1,0);settings.Controls.Add(browse,2,0);
            settings.Controls.Add(Caption("文件名"),0,1);settings.Controls.Add(name,1,1);settings.Controls.Add(timestamp,2,1);
            var help=Caption("可填固定名称或使用 {工程}、{分册}、{序号}。导出多册时自动区分文件名，重名加序号。");
            help.ForeColor=PluginTheme.Secondary;settings.Controls.Add(help,1,2);settings.SetColumnSpan(help,2);
            settings.Controls.Add(Caption("输出预览"),0,3);settings.Controls.Add(sample,1,3);settings.SetColumnSpan(sample,2);
            var bottom=new Panel{Height=43,Dock=DockStyle.Bottom};
            var bar=ToolUi.Buttons();bar.Dock=DockStyle.Right;bar.Width=235;
            var close=ToolUi.Btn("关闭");close.DialogResult=DialogResult.Cancel;CancelButton=close;
            PluginTheme.StyleButton(export,true);
            bar.Controls.Add(close);bar.Controls.Add(export);
            bottom.Controls.Add(stats);bottom.Controls.Add(bar);
            Controls.Add(grid);Controls.Add(actions);Controls.Add(banner);Controls.Add(header);Controls.Add(settings);Controls.Add(bottom);
            GridKeys.Find(this,search,grid);
            clear.Click+=(s,e)=>{search.Clear();search.Focus();};
            search.TextChanged+=(s,e)=>Fill();
            range.SelectedIndexChanged+=(s,e)=>{
                plan.Range=(PdfRange)range.SelectedIndex;
                if(name.Text=="{分册}" || name.Text=="{工程}")name.Text=Books?"{分册}":"{工程}";
                banner.Visible=Whole;actions.Visible=!Whole;
                active.Visible=selected.Visible=plan.Range==PdfRange.Selected;
                ResetSearch();
            };
            actions.Visible=false;
            active.Enabled=plan.All.Any(p=>p.Current);selected.Enabled=plan.All.Any(p=>p.Selected);
            active.Click+=(s,e)=>UsePages(false);selected.Click+=(s,e)=>UsePages(true);
            visible.Click+=(s,e)=>{
                foreach(int i in displayed)Mark(i,true);
                Fill();
            };
            remove.Click+=(s,e)=>{if(Books)plan.Books.Clear();else plan.Pages.Clear();Fill();};
            browse.Click+=(s,e)=>{
                using(var dlg=new FolderBrowserDialog{Description="选择 PDF 输出目录",SelectedPath=folder.Text.Trim()})
                    if(dlg.ShowDialog(this)==DialogResult.OK)folder.Text=dlg.SelectedPath;
            };
            name.TextChanged+=(s,e)=>Preview();
            folder.TextChanged+=(s,e)=>Preview();
            timestamp.CheckedChanged+=(s,e)=>Preview();
            export.Click+=(s,e)=>{
                grid.EndEdit();
                if(Preview())DialogResult=DialogResult.OK;
            };
            Shown+=(s,e)=>Fill();
        }
        void UsePages(bool navigator){
            plan.Pages.Clear();
            plan.Pages.UnionWith(plan.All.Where(p=>navigator?p.Selected:p.Current).Select(p=>p.Index));
            ResetSearch();
        }
        void ResetSearch(){if(search.TextLength==0)Fill();else search.Clear();}
        bool IsMarked(int index){
            return Whole || (showingBooks?plan.Books.Contains(plan.Groups[index].Key):plan.Pages.Contains(plan.All[index].Index));
        }
        void Mark(int index,bool value) {
            if(Books) {
                if(value)plan.Books.Add(plan.Groups[index].Key);else plan.Books.Remove(plan.Groups[index].Key);
            }else if(!Whole){
                int page=plan.All[index].Index;
                if(value)plan.Pages.Add(page);else plan.Pages.Remove(page);
            }
        }
        void Fill() {
            if(filling)return;
            filling=true;
            grid.SuspendLayout();
            try {
                grid.Rows.Clear();
                grid.Columns[0].Visible=!Whole;
                grid.Columns[1].HeaderText=Books?"页数":"序号";
                grid.Columns[2].HeaderText=Books?"分册":"完整页名";
                grid.Columns[3].HeaderText=Books?"起始页":"页描述";
                grid.Columns[4].HeaderText=Books?"末页":"分册";
                grid.Columns[4].FillWeight=Books?150:95;
                string query=search.Text.Trim();
                showingBooks=Books;
                var source=Books?bookRows:pageRows;
                displayed=Enumerable.Range(0,source.Length).Where(i=>query.Length==0 ||
                    source[i].Skip(1).Any(value=>(value??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
                grid.RowCount=displayed.Length;
                visible.Enabled=displayed.Length!=0;
            }finally{grid.ResumeLayout();filling=false;}
            Preview();
        }
        bool Preview() {
            plan.Color=(PdfColor)color.SelectedIndex;
            plan.Template=name.Text;plan.Timestamp=timestamp.Checked;
            stats.Text="";
            try {
                string path=folder.Text.Trim();
                if(!Path.IsPathRooted(path) || Path.GetPathRoot(path).Length<3 || path.Contains("*") || path.Contains("?"))
                    throw new ArgumentException("请选择完整的输出目录。");
                plan.Folder=Path.GetFullPath(path);
                if(File.Exists(plan.Folder))throw new ArgumentException("输出目录不能是文件。");
                var files=plan.Files();
                int total=files.Sum(f=>f.Pages.Length);
                int shown=displayed.Count(IsMarked);
                int hidden=(Books?files.Length:total)-shown;
                stats.Text=files.Length+" 份 PDF    "+total+" 页"+
                    (hidden>0?"    含筛选隐藏的 "+hidden+(Books?" 册":" 页"):"");
                stats.ForeColor=hidden>0?PluginTheme.Warning:PluginTheme.Ink;
                sample.Text=plan.Preview(files[0])+(files.Length>1?"    等 "+files.Length+" 份":"");
                sample.ForeColor=PluginTheme.Accent;
                return export.Enabled=true;
            }catch(Exception e){
                sample.Text=e.Message;sample.ForeColor=PluginTheme.Warning;
                return export.Enabled=false;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
            if(keyData==(Keys.Control|Keys.F)){search.Focus();search.SelectAll();return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
    }
}
