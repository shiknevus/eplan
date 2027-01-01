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
    internal sealed partial class Browser:EdzDialog {
        readonly TextBox search=EdzUi.Input(230),info=EdzUi.Details(202);
        readonly PluginCombo filter=EdzUi.Choice(130,PartSelection.Filters);
        readonly PluginCheckBox extras=EdzUi.Check("包括可选附件"),pictures=EdzUi.Check("缩略图",true);
        readonly DataGridView grid=EdzUi.Grid(PartRow.Columns,new[]{214,60,142,166,98,240,218,200,390,205,205},true);
        readonly Label stats=EdzUi.Note("",31),caption=EdzUi.Note("当前部件",32);
        readonly ImageView image=new ImageView();
        readonly PreviewSession previews=new PreviewSession();
        readonly PartSelection marked=new PartSelection();
        readonly CheckRange range=new CheckRange();
        readonly Timer searchDelay=new Timer{Interval=165},photoDelay=new Timer{Interval=280};
        readonly Button issues,recent;
        readonly List<string> inputs=new List<string>();
        readonly Dictionary<string,Bitmap> thumbnails=new Dictionary<string,Bitmap>(EdzPath.Names);
        readonly Queue<string> cached=new Queue<string>();
        CancellationTokenSource searching,loading;
        int sort=-1,shownChecked;
        bool descending,changing;
        Catalogue index=new Catalogue();
        List<PartRow> visible=new List<PartRow>();
        string scanInfo="";
        const string FilterPending="正在更新筛选结果，请稍后操作。";
        internal Browser(CommandHost host,int mode=0):base(EdzTools.Titles[mode],host,1340,765){
            var split=new PaneSplit("edzBrowse",Orientation.Vertical,74,510,250);
            split.Panel1.Controls.Add(grid);
            split.Panel2.Controls.Add(image);split.Panel2.Controls.Add(info);split.Panel2.Controls.Add(caption);
            caption.ForeColor=PluginTheme.Accent;
            info.BackColor=PluginTheme.Pane;
            stats.ForeColor=PluginTheme.Accent;
            issues=EdzUi.Button("索引提示",Issues);
            issues.Enabled=false;
            recent=EdzUi.Button("上次来源",Recent);
            recent.Enabled=File.Exists(LastSources.FileName(Catalogue.CacheFolder));
            var open=EdzUi.Bar(EdzUi.Button("添加 EDZ…",Choose,true),EdzUi.Button("添加目录…",Folder),
                recent,EdzUi.Button("刷新",()=>Scan(inputs.ToArray(),false)),
                EdzUi.Button("强制重扫",()=>Scan(inputs.ToArray(),true)),EdzUi.Button("清空来源",Reset),
                issues,EdzUi.Button("导出目录表",ExportIndex),pictures);
            var filters=EdzUi.Bar(EdzUi.Text("搜索"),search,filter,EdzUi.Button("重置",ClearFilters),
                EdzUi.Button("勾选可见",()=>MarkVisible(true)),EdzUi.Button("取消可见",()=>MarkVisible(false)),
                EdzUi.Button("全部取消",ClearSelection),extras);
            var operations=EdzUi.Bar(EdzUi.Button("可视化预览",Preview,mode==2),
                EdzUi.Button("多部件提取",()=>RunBatch(1),mode==1),EdzUi.Button("批量标准化",()=>RunBatch(3),mode==3),
                EdzUi.Button("批量导入",Import,mode==4),EdzUi.Button("版本比较",Diff,mode==5),
                EdzUi.Button("整包比较…",CompareFiles),EdzUi.Button("质量检查",()=>RunBatch(6),mode==6),EdzUi.Button("STEP 转 EDZ…",Step));
            operations.Dock=DockStyle.Bottom;
            Body.Controls.Add(split);Body.Controls.Add(operations);Body.Controls.Add(stats);
            Body.Controls.Add(filters);Body.Controls.Add(open);
            SearchField=search;AllowDrop=true;
            grid.Columns[1].Frozen=true;
            for(int i=1;i<grid.ColumnCount;i++)grid.Columns[i].SortMode=DataGridViewColumnSortMode.Programmatic;
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0 || e.RowIndex>=visible.Count)return;
                var row=visible[e.RowIndex];
                e.Value=e.ColumnIndex==0?(object)marked.Has(row):row.Cell(e.ColumnIndex-1);
            };
            grid.CellFormatting+=(s,e)=>{
                if(e.RowIndex<0 || e.RowIndex>=visible.Count)return;
                if(visible[e.RowIndex].Error!="")e.CellStyle.ForeColor=PluginTheme.Warning;
            };
            grid.ColumnHeaderMouseClick+=(s,e)=>{
                if(e.ColumnIndex<1)return;
                if(sort>=0)grid.Columns[sort+1].HeaderCell.SortGlyphDirection=SortOrder.None;
                descending=sort==e.ColumnIndex-1 && !descending;sort=e.ColumnIndex-1;
                grid.Columns[sort+1].HeaderCell.SortGlyphDirection=descending?SortOrder.Descending:SortOrder.Ascending;
                Filter();
            };
            grid.CurrentCellChanged+=(s,e)=>ShowPart();
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0 && e.ColumnIndex>0)Preview();};
            grid.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Preview();}};
            EdzUi.Toggle(grid,Toggle);
            searchDelay.Tick+=(s,e)=>Filter();
            search.TextChanged+=(s,e)=>{if(!changing){StopFilter();searchDelay.Start();}};
            filter.SelectedIndexChanged+=(s,e)=>{if(!changing)Filter();};
            photoDelay.Tick+=(s,e)=>LoadPhoto();
            pictures.CheckedChanged+=(s,e)=>ShowPart();
            DragEnter+=(s,e)=>{if(!Busy && e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
            DragDrop+=(s,e)=>{if(!Busy)Append(e.Data.GetData(DataFormats.FileDrop) as string[]);};
            Status.Text=mode==5?"按 A、B 的顺序勾选两个部件。可从不同目录依次添加。":
                mode==0?"支持多关键词、拖放目录、Ctrl+F 搜索。双击部件预览，空格勾选，Shift 连选。":EdzTools.Help[mode];
            UpdateStats();
            image.Set(null,"添加 EDZ 或文件夹\r\n在这里查看部件图片");
        }
        PartRow Current {
            get{var c=grid.CurrentCell;return c==null || c.RowIndex>=visible.Count?null:visible[c.RowIndex];}
        }
        void Choose(){
            using(var f=new OpenFileDialog{Title="添加 EDZ 资源包",RestoreDirectory=true,Multiselect=true,Filter="EPLAN 数据包|*.edz"})
                if(f.ShowDialog(this)==DialogResult.OK)Append(f.FileNames);
        }
        void Folder(){
            var path=EdzUi.Folder(this,"选择目录（包括所有子目录）");
            if(path!=null)Append(new[]{path});
        }
        void Append(string[] names){
            if(names!=null && names.Length>0)Scan(inputs.Concat(names).Distinct(EdzPath.Names).ToArray(),false);
        }
        void Recent(){
            try{Append(LastSources.Load(Catalogue.CacheFolder));}
            catch(Exception ex){Error(ex);}
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(!Busy){
                if(key==(Keys.Control|Keys.O)){Choose();return true;}
                if(key==Keys.F5 && inputs.Count>0){Scan(inputs.ToArray(),false);return true;}
                if(key==(Keys.Control|Keys.A) && grid.ContainsFocus){MarkVisible(true);return true;}
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        async void Scan(string[] paths,bool force){
            UiContext();
            if(paths.Length==0){Choose();return;}
            StopFilter();StopPhoto();
            var clock=Stopwatch.StartNew();
            Catalogue data=null;
            if(!await Work("扫描 EDZ",async (ct,report)=>{
                data=await Task.Run(()=>Catalogue.Scan(paths,Catalogue.CacheFolder,ct,report,force));
            })){Filter();return;}
            inputs.Clear();inputs.AddRange(paths);ClearPhotos();
            if(data.Rows.Count>0)try{
                LastSources.Save(Catalogue.CacheFolder,paths);recent.Enabled=true;
            }catch(Exception ex){data.Issues.Add("上次来源保存失败  "+ex.Message);}
            scanInfo=data.Files.ToString("N0")+" 个包    缓存命中 "+data.Cached.ToString("N0")+"    "+clock.Elapsed.TotalSeconds.ToString("0.00")+" 秒";
            int before=marked.Count;
            Use(data);
            Status.Text=scanInfo+(before==marked.Count?"":"    已取消 "+(before-marked.Count)+" 项变更或失效的勾选");
            if(data.Issues.Count>0 && data.Rows.Count==0)Issues();
        }
        internal void Use(Catalogue data){
            marked.Restore(data);index=data;
            int n=data.Issues.Count+data.Rows.Count(r=>r.Error!="");
            issues.Enabled=n>0;issues.Text=n==0?"索引提示":"索引提示 ("+n+")";
            Filter();
        }
        void Reset(){
            StopFilter();StopPhoto();
            inputs.Clear();marked.Clear();ClearPhotos();scanInfo="";
            index=new Catalogue();ClearFilters();issues.Enabled=false;issues.Text="索引提示";
            Status.Text="已清空当前列表，磁盘上的文件保持不变。";
        }
        void ClearFilters(){
            changing=true;search.Clear();filter.SelectedIndex=0;changing=false;
            if(sort>=0)grid.Columns[sort+1].HeaderCell.SortGlyphDirection=SortOrder.None;
            sort=-1;descending=false;Filter();
        }
        void StopFilter(){
            searchDelay.Stop();
            if(searching!=null)searching.Cancel();
        }
        bool ResultsReady(){
            if(Busy)return false;
            if(!searchDelay.Enabled && searching==null)return true;
            Status.Text=FilterPending;return false;
        }
        async void Filter(){
            StopFilter();
            UiContext();
            var c=index;int option=filter.SelectedIndex,column=sort;
            bool reverse=descending;
            var words=EdzUi.Words(search.Text);
            var scope=option==PartSelection.Filters.Length-1?marked.Selected():c.Rows;
            var token=new CancellationTokenSource();searching=token;
            try {
                Func<List<PartRow>> find=()=>PartSelection.Filter(c,scope,words,option,column,reverse,token.Token);
                bool fast=scope.Count<1500 || (option==0 && words.Length==0 && column<0);
                if(!fast)stats.Text="正在筛选 "+scope.Count.ToString("N0")+" 个部件…";
                var result=fast?find():await Task.Run(find,token.Token);
                if(token.IsCancellationRequested || IsDisposed)return;
                Display(result);
            }catch(OperationCanceledException){}
            catch(Exception e){if(!IsDisposed)Error(e);}
            finally{if(searching==token)searching=null;token.Dispose();}
        }
        internal void Display(List<PartRow> result){
            var row=Current;int at=row==null?0:result.IndexOf(row);
            changing=true;range.Reset();visible=result;shownChecked=marked.Count==0?0:visible.Count(marked.Has);
            try{EdzUi.Rows(grid,result.Count,at);}finally{changing=false;}
            if(Status.Text==FilterPending)Status.Text=scanInfo;
            UpdateStats();ShowPart();
        }
        void UpdateStats(){
            int hidden=marked.Count-shownChecked;
            stats.Text=index.Files==0?"添加 EDZ 文件或目录开始浏览，也可拖入多个来源。":
                "已载入 "+index.Files.ToString("N0")+" 个包    显示 "+visible.Count.ToString("N0")+" / "+index.Rows.Count.ToString("N0")+
                " 条部件    已勾选 "+marked.Count.ToString("N0")+(hidden>0?"（含隐藏 "+hidden.ToString("N0")+" 条）":"")+
                (marked.Count==0?"    未勾选时处理当前行":"    批量操作处理所有勾选项");
        }
        void Toggle(int i,bool shift){
            if(i<0 || i>=visible.Count || !ResultsReady())return;
            range.Apply(i,shift,marked.Has(visible[i]),(at,value)=>{
                var row=visible[at];if(marked.Has(row)!=value)shownChecked+=value?1:-1;
                marked.Set(row,value);
            });
            MarkChanged();
        }
        void MarkChanged(){
            grid.InvalidateColumn(0);UpdateStats();
            if(filter.SelectedIndex==PartSelection.Filters.Length-1)Filter();
        }
        void MarkVisible(bool on){
            if(!ResultsReady())return;
            foreach(var row in visible)marked.Set(row,on);
            shownChecked=on?visible.Count:0;range.Reset();MarkChanged();
        }
        void ClearSelection(){
            marked.Clear();shownChecked=0;range.Reset();MarkChanged();
        }
        void ShowPart(){
            if(changing || Busy || IsDisposed)return;
            StopPhoto();
            var row=Current;
            if(row==null){
                info.Clear();caption.Text="当前部件";image.Set(null,index.Rows.Count==0?"请添加 EDZ 或目录":"当前筛选没有结果");return;
            }
            caption.Text=row.Number;
            info.Text=EdzUi.Detail(PartRow.Columns,row.Cells());
            if(!pictures.Checked || row.Picture==""){image.Set(null,pictures.Checked?"包内没有图片\r\n双击部件可预览宏":"缩略图已关闭");return;}
            string key=PhotoKey(row);
            Bitmap b;
            if(thumbnails.TryGetValue(key,out b)){image.Set((Bitmap)b.Clone());return;}
            image.Set(null,"正在加载图片…");photoDelay.Start();
        }
        static string PhotoKey(PartRow row){return row.Source.Digest+"\t"+row.Picture;}
        void StopPhoto(){
            photoDelay.Stop();
            if(loading!=null)loading.Cancel();
        }
        async void LoadPhoto(){
            StopPhoto();
            UiContext();
            var row=Current;
            if(row==null || Busy || !pictures.Checked)return;
            var source=new CancellationTokenSource();loading=source;
            try{
                var bitmap=await Task.Run(()=>{
                    var raw=PartSelection.Thumbnail(row,source.Token);
                    source.Token.ThrowIfCancellationRequested();return ImageView.Decode(raw,460);
                },source.Token);
                if(source.IsCancellationRequested || IsDisposed || row!=Current){bitmap.Dispose();return;}
                string key=PhotoKey(row);
                if(cached.Count>=20){
                    var old=cached.Dequeue();thumbnails[old].Dispose();thumbnails.Remove(old);
                }
                cached.Enqueue(key);thumbnails.Add(key,bitmap);image.Set((Bitmap)bitmap.Clone());
            }catch(OperationCanceledException){}
            catch(Exception e){if(!IsDisposed && !source.IsCancellationRequested)image.Set(null,"缩略图不可用\r\n"+e.Message);}
            finally{if(loading==source)loading=null;source.Dispose();}
        }
        void ClearPhotos(){
            foreach(var b in thumbnails.Values)b.Dispose();
            thumbnails.Clear();cached.Clear();
        }
        protected override void Dispose(bool disposing){
            if(disposing){StopFilter();StopPhoto();ClearPhotos();previews.Dispose();photoDelay.Dispose();searchDelay.Dispose();}
            base.Dispose(disposing);
        }
    }
}
