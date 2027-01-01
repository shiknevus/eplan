using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace ZBPlugins.Edz {
    internal static class EdzUi {
        internal static Button Button(string title,Action action,bool primary=false) {
            var b=ToolUi.Btn(title);
            b.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            b.MinimumSize=new Size(68,26);
            b.Margin=new Padding(3,5,3,3);
            if(primary){PluginTheme.StyleButton(b,true);b.BackColor=PluginTheme.Active;}
            b.Click+=(s,e)=>action();
            return b;
        }
        internal static Label Text(string title,int width=0) {
            return new Label{AutoSize=width==0,Width=width,Text=title,TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,AutoEllipsis=true,ForeColor=PluginTheme.Secondary,Margin=new Padding(5,8,3,0)};
        }
        internal static Label Note(string value,int height=30){
            var label=ToolUi.Intro(value,height);
            label.UseMnemonic=false;label.ForeColor=PluginTheme.Secondary;
            return label;
        }
        internal static TextBox Input(int width=160,string value="") {
            return new TextBox{Width=width,Text=value,Margin=new Padding(3,6,5,3)};
        }
        internal static TextBox Details(int height=75) {
            return new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Bottom,Height=height,
                ScrollBars=ScrollBars.Vertical,WordWrap=true,TabStop=false,BorderStyle=BorderStyle.None};
        }
        internal static PluginCombo Choice(int width,params string[] values){
            var c=new PluginCombo{Width=width,Margin=new Padding(3,5,4,3)};
            c.Items.AddRange(values);if(values.Length!=0)c.SelectedIndex=0;
            return c;
        }
        internal static PluginCheckBox Check(string text,bool check=false) {
            return new PluginCheckBox{Text=text,AutoSize=true,Checked=check,Margin=new Padding(8,7,4,3)};
        }
        internal static FlowLayoutPanel Bar(params Control[] controls) {
            var panel=new FlowLayoutPanel{Dock=DockStyle.Top,WrapContents=false,AutoScroll=true,Height=41};
            panel.Controls.AddRange(controls);
            return panel;
        }
        internal static DataGridView Grid(string[] columns,int[] widths,bool tick=false,bool edit=false) {
            var g=ToolUi.Table(columns,edit || tick);
            g.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None;
            g.VirtualMode=true;g.MultiSelect=false;
            for(int i=0;i<columns.Length;i++){
                var c=g.Columns[i];
                c.MinimumWidth=44;c.Width=widths[i];c.ReadOnly=!edit;
            }
            if(tick) {
                g.Columns.Insert(0,new DataGridViewCheckBoxColumn{HeaderText="选取",Width=56,
                    MinimumWidth=50,ReadOnly=false,SortMode=DataGridViewColumnSortMode.NotSortable});
                g.EditMode=DataGridViewEditMode.EditProgrammatically;
                g.Columns[0].Frozen=true;
            }
            g.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight=31;
            g.DefaultCellStyle.WrapMode=DataGridViewTriState.False;
            g.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
            return g;
        }
        internal static void Toggle(DataGridView grid,Action<int,bool> toggle) {
            grid.CellClick+=(s,e)=>{if(e.ColumnIndex==0 && e.RowIndex>=0)toggle(e.RowIndex,(Control.ModifierKeys&Keys.Shift)!=0);};
            grid.KeyDown+=(s,e)=>{
                if(e.KeyCode!=Keys.Space || grid.CurrentCell==null)return;
                e.SuppressKeyPress=true;toggle(grid.CurrentCell.RowIndex,e.Shift);
            };
        }
        internal static void Rows(DataGridView grid,int n,int at=0) {
            grid.SuspendLayout();
            try{
                grid.CurrentCell=null;
                // Setting RowCount to a smaller positive number removes rows
                // one at a time. Clearing in one operation avoids quadratic
                // work when narrowing a large catalogue to just a few hits.
                if(n<grid.RowCount)grid.Rows.Clear();
                grid.RowCount=n;
                if(n>0)grid.CurrentCell=grid[0,Math.Max(0,Math.Min(n-1,at))];
                grid.Invalidate();
            }finally{grid.ResumeLayout();}
        }
        internal static string Folder(IWin32Window owner,string prompt,string initial=null) {
            using(var f=new FolderBrowserDialog{Description=prompt,SelectedPath=initial??""})
                return f.ShowDialog(owner)==DialogResult.OK?f.SelectedPath:null;
        }
        internal static string Browse(IWin32Window owner,string title,string filter) {
            using(var f=new OpenFileDialog{Title=title,Filter=filter,RestoreDirectory=true,CheckFileExists=true})
                return f.ShowDialog(owner)==DialogResult.OK?f.FileName:null;
        }
        internal static string Save(IWin32Window owner,string title,string filter,string stem) {
            using(var f=new SaveFileDialog{Title=title,Filter=filter,RestoreDirectory=true,
                FileName=ToolRules.FileName(stem),OverwritePrompt=false,AddExtension=true}){
                f.FileOk+=(s,e)=>{
                    if(!File.Exists(f.FileName))return;
                    e.Cancel=true;ToolUi.Notice("文件已存在。请另选文件名，此操作仅新建文件。",title,owner,true);
                };
                return f.ShowDialog(owner)==DialogResult.OK?f.FileName:null;
            }
        }
        internal static string[] Words(string text) {
            return text.Split(new[]{' ','\t','\u3000','\r','\n'},StringSplitOptions.RemoveEmptyEntries);
        }
        internal static void Csv(string path,IEnumerable<string[]> items,CancellationToken ct){
            string parent=Path.GetDirectoryName(path);
            EdzPath.NoLinks(parent);
            using(var w=new EdzWork(parent)){
                string stage=w.At("report.csv");
                ToolRules.Csv(stage,items.Select(row=>{ct.ThrowIfCancellationRequested();return row;}));
                ct.ThrowIfCancellationRequested();
                File.Move(stage,path);
            }
        }
        internal static string Detail(string[] names,string[] values) {
            return String.Join("\r\n",names.Zip(values,(name,value)=>String.IsNullOrEmpty(value)?"":name+"    "+value)
                .Where(x=>x.Length>0));
        }
    }

    // Work never pumps input on EPLAN's thread. Polling also coalesces progress
    // events during scans of tens of thousands of parts.
    internal class EdzDialog:PluginForm {
        protected readonly CommandHost Host;
        protected readonly Panel Body=new Panel{Dock=DockStyle.Fill};
        protected readonly Label Status=EdzUi.Note("");
        protected readonly FlowLayoutPanel Actions=ToolUi.Buttons();
        readonly Button stop;
        readonly ProgressBar progress=new ProgressBar{Dock=DockStyle.Top,Height=4};
        readonly Timer tick=new Timer{Interval=100};
        readonly Stopwatch clock=new Stopwatch();
        CancellationTokenSource source;
        JobStatus state;
        protected bool Busy {get{return source!=null;}}
        protected EdzDialog(string title,CommandHost host,int w=1140,int h=700) {
            Host=host;Text=ToolUi.Caption("ZBPlugins",title);
            ClientSize=new Size(w,h);MinimumSize=new Size(900,550);
            Padding=new Padding(12,8,12,5);
            var foot=new Panel{Dock=DockStyle.Bottom,Height=46,Padding=new Padding(0,5,0,0)};
            Status.Dock=DockStyle.Fill;Status.Padding=new Padding(3,0,2,3);
            stop=EdzUi.Button("关闭",CloseOrCancel);
            stop.Dock=DockStyle.Right;stop.AutoSize=false;stop.Width=86;
            stop.CausesValidation=false;CancelButton=stop;
            var buttons=new Panel{Dock=DockStyle.Right,Width=88,Padding=new Padding(0,5,0,5)};
            buttons.Controls.Add(stop);
            Actions.Dock=DockStyle.Right;Actions.AutoSize=true;Actions.AutoScroll=false;
            foot.Controls.Add(Status);foot.Controls.Add(Actions);foot.Controls.Add(buttons);
            progress.Visible=false;
            var line=new Panel{Dock=DockStyle.Bottom,Height=4};
            line.Controls.Add(progress);
            Controls.Add(Body);Controls.Add(line);Controls.Add(foot);
            tick.Tick+=(s,e)=>UpdateProgress();
        }
        void CloseOrCancel(){
            if(!Busy){Close();return;}
            stop.Enabled=false;stop.Text="正在停止";source.Cancel();
            Status.Text="已请求停止，等待当前步骤结束…";
        }
        void UpdateProgress(){
            if(!Busy || source.IsCancellationRequested)return;
            int value=state.Percent;
            var style=value<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
            if(progress.Style!=style)progress.Style=style;
            if(value>=0)progress.Value=Math.Min(value,100);
            Status.Text=(value<0?"":value+"%    ")+clock.ElapsedMilliseconds/1000+" 秒    "+state.Message;
        }
        protected void Error(Exception ex){ToolUi.Notice(ex.Message,Text,this,true);}
        protected bool Confirm(string message){return ToolUi.Notice(message,Text,this,true,true);}
        protected void UiContext(){
            // The host's modal loop normally installs this. A WinForms tool
            // may also be shown on an STA with an external message pump.
            if(InvokeRequired)throw new InvalidOperationException("请在窗口线程启动任务。");
            if(!(SynchronizationContext.Current is WindowsFormsSynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
        protected async Task<bool> Work(string name,Func<CancellationToken,Action<string,int>,Task> run){
            if(Busy)return false;
            UiContext();
            source=new CancellationTokenSource();state=new JobStatus();state.Report(name);
            Body.Enabled=Actions.Enabled=false;stop.Text="取消任务";progress.Visible=true;
            clock.Restart();UpdateProgress();tick.Start();
            try{
                await run(source.Token,state.Report);
                Status.Text=name+"    "+(clock.ElapsedMilliseconds/1000.0).ToString("0.00")+" 秒";
                return true;
            }catch(OperationCanceledException){Status.Text="已取消   "+name;return false;}
            catch(Exception e){Status.Text=name+" 失败";tick.Stop();Error(e);return false;}
            finally{
                tick.Stop();clock.Stop();
                if(clock.ElapsedMilliseconds>=500)Module.Log("性能  EDZ  "+name+"  "+clock.ElapsedMilliseconds+" ms");
                source.Dispose();source=null;state=null;
                progress.Visible=false;Body.Enabled=Actions.Enabled=true;stop.Enabled=true;stop.Text="关闭";
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e) {
            base.OnFormClosing(e);
            if(Busy){e.Cancel=true;DialogResult=DialogResult.None;CloseOrCancel();}
        }
        protected override void Dispose(bool disposing){
            if(disposing)tick.Dispose();base.Dispose(disposing);
        }
    }

    internal sealed class ResultDialog:EdzDialog {
        readonly IList<string[]> all;
        IList<string[]> visible;
        readonly string[] columns;
        readonly DataGridView table;
        readonly TextBox detail=EdzUi.Details(104),search=EdzUi.Input(260);
        readonly Timer delay=new Timer{Interval=180};
        readonly Button export;
        CancellationTokenSource searching;
        readonly string title;
        internal ResultDialog(string title,string note,string[] names,int[] widths,IList<string[]> rows,string folder=""):
            base(title,null,1160,680) {
            this.title=title;all=visible=rows;columns=names;
            table=EdzUi.Grid(names,widths);
            table.CellValueNeeded+=(s,e)=>{if(e.RowIndex>=0 && e.RowIndex<visible.Count)e.Value=visible[e.RowIndex][e.ColumnIndex];};
            table.CurrentCellChanged+=(s,e)=>ShowDetail();
            var top=EdzUi.Bar(EdzUi.Text("查找"),search,EdzUi.Button("清除",search.Clear));
            if(folder!="")top.Controls.Add(EdzUi.Button("打开结果目录",()=>{
                try{if(Directory.Exists(folder))Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});}
                catch(Exception e){Error(e);}
            }));
            var summary=EdzUi.Details(note.Count(c=>c=='\n')>=2?75:52);summary.Dock=DockStyle.Top;summary.Text=note;
            Body.Controls.Add(table);Body.Controls.Add(detail);Body.Controls.Add(top);Body.Controls.Add(summary);
            export=EdzUi.Button("导出当前结果 CSV",Export);
            Actions.Controls.Add(export);
            SearchField=search;
            search.TextChanged+=(s,e)=>{StopFilter();export.Enabled=false;delay.Start();};
            delay.Tick+=(s,e)=>Filter();
            Display(all);
        }
        void ShowDetail(){
            var c=table.CurrentCell;
            detail.Text=c==null || c.RowIndex>=visible.Count?"":EdzUi.Detail(columns,visible[c.RowIndex]);
        }
        void StopFilter(){
            delay.Stop();
            if(searching!=null)searching.Cancel();
        }
        void Display(IList<string[]> rows){
            visible=rows;
            EdzUi.Rows(table,visible.Count);ShowDetail();
            Status.Text="显示 "+visible.Count.ToString("N0")+" / "+all.Count.ToString("N0")+" 项";
            export.Enabled=true;
        }
        static IList<string[]> Match(IList<string[]> rows,string[] words,CancellationToken ct){
            var result=new List<string[]>(Math.Min(8192,rows.Count));
            for(int i=0;i<rows.Count;i++){
                if((i&255)==0)ct.ThrowIfCancellationRequested();
                var row=rows[i];
                bool matches=true;
                foreach(string word in words){
                    bool found=false;
                    foreach(string value in row)
                        if(value!=null && value.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0){found=true;break;}
                    if(!found){matches=false;break;}
                }
                if(matches)result.Add(row);
            }
            return result;
        }
        async void Filter(){
            StopFilter();
            var words=EdzUi.Words(search.Text);
            if(words.Length==0){Display(all);return;}
            UiContext();
            var token=new CancellationTokenSource();searching=token;
            try{
                Status.Text="正在查找 "+all.Count.ToString("N0")+" 项…";
                var rows=all.Count<1500?Match(all,words,token.Token):await Task.Run(()=>Match(all,words,token.Token),token.Token);
                if(!token.IsCancellationRequested && !IsDisposed)Display(rows);
            }catch(OperationCanceledException){}
            catch(Exception ex){if(!IsDisposed)Error(ex);}
            finally{if(searching==token)searching=null;token.Dispose();}
        }
        async void Export(){
            UiContext();
            if(!export.Enabled || Busy)return;
            var path=EdzUi.Save(this,"导出当前结果","CSV 表格|*.csv",title+".csv");
            if(path==null)return;
            var copy=visible;
            if(await Work("导出结果",(ct,report)=>Task.Run(()=>{
                EdzUi.Csv(path,new[]{columns}.Concat(copy),ct);
            })))Status.Text="已保存    "+path;
        }
        protected override void Dispose(bool disposing) {
            if(disposing){StopFilter();delay.Dispose();}
            base.Dispose(disposing);
        }
    }
}
