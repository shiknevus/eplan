using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ZBPlugins.Edz {
    internal sealed partial class Browser {
        internal static void ShowReport(IWin32Window owner,string title,BatchReport report,int count){
            using(var result=new ResultDialog(title,report.Summary(count),BatchReport.Headers,
                new[]{180,83,128,420,300,300},report.Lines,report.Directory))result.ShowDialog(owner);
        }
        void Issues(){
            var lines=index.Issues.Select(s=>new[]{"目录或源包","",s}).Concat(
                index.Rows.Where(x=>x.Error!="").Select(x=>new[]{x.Source.Path,x.Number,x.Error})).ToList();
            using(var result=new ResultDialog("EDZ 索引提示",scanInfo,new[]{"来源","部件","提示"},new[]{374,210,490},lines))
                result.ShowDialog(this);
        }
        bool Ready(){
            if(!ResultsReady())return false;
            if(index.Rows.Count==0){Choose();return false;}
            return true;
        }
        List<PartRow> Pick(bool pair=false){
            if(!Ready())return null;
            var rows=marked.Selected();
            if(pair && rows.Count!=2){
                ToolUi.Notice("按 A、B 的顺序勾选两个部件。可分别从不同目录添加同一编号的两个版本。",Text,this);return null;
            }
            if(rows.Count==0 && Current!=null)rows.Add(Current);
            if(rows.Count==0){ToolUi.Notice("请先选择要处理的部件。",Text,this);return null;}
            int hidden=marked.Count-shownChecked;
            if(hidden>0 && !Confirm("本次将处理所有 "+rows.Count+" 条勾选记录，其中 "+hidden+" 条已被筛选隐藏。继续处理？"))return null;
            StopPhoto();
            return rows;
        }
        async void ExportIndex(){
            UiContext();
            if(!Ready())return;
            var rows=visible;
            if(rows.Count==0)return;
            var path=EdzUi.Save(this,"导出当前筛选范围","CSV 表格|*.csv","EDZ目录.csv");
            if(path==null)return;
            if(await Work("导出目录",(ct,report)=>Task.Run(()=>EdzUi.Csv(path,new[]{PartRow.Columns}.Concat(rows.Select(x=>x.Cells())),ct))))
                Status.Text="已导出 "+rows.Count+" 条    "+path;
        }
        async void Preview(){
            UiContext();
            if(!Ready() || Current==null)return;
            StopPhoto();
            var row=Current;
            PreviewModel data=null;
            bool include=extras.Checked;
            try{
                if(await Work("读取部件预览",async (ct,report)=>{
                    data=await Task.Run(()=>PreviewModel.Read(row,include,ct));
                    ct.ThrowIfCancellationRequested();
                }))using(var dlg=new PreviewDialog(Host,data,previews))dlg.ShowDialog(this);
            }catch(Exception ex){Error(ex);}
            finally{if(data!=null)data.Dispose();ShowPart();}
        }
        async void CompareFiles(){
            UiContext();
            string a=EdzUi.Browse(this,"版本 A · 选择基准文件","EPLAN 数据包|*.edz");
            if(a==null)return;
            string b=EdzUi.Browse(this,"版本 B · 选择待比较文件","EPLAN 数据包|*.edz");
            if(b==null)return;
            List<string[]> list=null;
            if(await Work("整包比较",async (ct,report)=>{
                list=await Task.Run(()=>ArchiveCompare.Difference(a,b,ct,report));
            }))using(var d=new ResultDialog("EDZ 整包比较",
                "A    "+a+"\r\nB    "+b+"\r\n依据清单、文件长度和 CRC32 筛查。核对 XML 字段与 SHA-256 请勾选两条部件记录后使用“版本比较”。",
                ArchiveCompare.Columns,new[]{82,91,318,230,230,192},list))d.ShowDialog(this);
        }
        async void Diff(){
            UiContext();
            if(index.Rows.Count==0){CompareFiles();return;}
            var pair=Pick(true);
            if(pair==null)return;
            bool include=extras.Checked;
            var a=pair[0];var b=pair[1];
            List<string[]> list=null;
            string note="A    "+a.Number+"    "+a.Source.Path+"\r\nB    "+b.Number+"    "+b.Source.Path;
            if(!EdzPath.Names.Equals(a.Number,b.Number) && !Confirm("两个部件编号不同。仍按下面的顺序比较？\r\n"+note))return;
            if(await Work("版本比较",(ct,report)=>Task.Run(()=>EdzArchive.WithCancellation(()=>ct.IsCancellationRequested,()=>{
                report("读取 A    "+a.Number,5);
                using(var first=new PackageReader(a.Source))
                using(var left=first.Load(a,include)){
                    report("读取 B    "+b.Number,40);ct.ThrowIfCancellationRequested();
                    using(var right=a.Source==b.Source?first.Load(b,include):PackageReader.Open(b,include)){
                        report("比较变型、属性、图样与资源内容",70);
                        list=Compare.Difference(left,right).Select(x=>x.Cells()).ToList();
                        foreach(var p in new[]{left,right})foreach(var message in p.Errors.Concat(p.Warnings))
                            list.Add(new[]{"读取提示",p.Number,p==left?message:"",p==right?message:""});
                        ct.ThrowIfCancellationRequested();
                    }
                }
                return true;
            }))))using(var dialog=new ResultDialog("EDZ 版本比较",note,
                new[]{"差异","字段或资源","A · 先勾选","B · 后勾选"},new[]{90,375,316,316},list))dialog.ShowDialog(this);
            ShowPart();
        }
        async void RunBatch(int mode){
            UiContext();
            var rows=Pick();
            if(rows==null)return;
            string title=EdzTools.Titles[mode],target=null;
            bool include=extras.Checked;
            Dictionary<PartRow,Standard> edits=null;
            if(mode==3){
                using(var d=new StandardDialog(rows,Host)){
                    if(d.ShowDialog(this)!=DialogResult.OK){ShowPart();return;}
                    edits=d.Edits;
                }
            }
            if(mode!=6){
                target=EdzUi.Folder(this,"选择输出父目录，将新建独立的结果子目录");
                if(target==null){ShowPart();return;}
                if(!Confirm("将处理 "+rows.Count+" 条部件记录，保留全部变型和必要关联件。"+
                    (include?"同时提取包内可选附件。":"")+"\r\n将在以下目录中另建子目录并写入 EDZ 和结果清单。\r\n"+target)){
                    ShowPart();return;
                }
            }else if(rows.Count>=500 && !Confirm("将深度检查 "+rows.Count.ToString("N0")+" 条部件及引用资源，可能耗时较长。继续检查？"))return;
            BatchReport result=null;
            if(await Work(title,async (ct,report)=>{
                result=await Task.Run(()=>Batch.Execute(rows,target,include,edits,ct,report));
            }))ShowReport(this,title,result,rows.Count);
            ShowPart();
        }
        async void Import(){
            UiContext();
            var rows=Pick();
            if(rows==null)return;
            bool include=extras.Checked;
            Destination target;
            using(var chooser=new TargetDialog()){
                if(chooser.ShowDialog(this)!=DialogResult.OK){ShowPart();return;}
                target=chooser.Target;
            }
            ImportPlan plan=null;
            try{
                if(await Work("导入预检",async (ct,report)=>{
                    if(target==null)target=await Host.Call(()=>ImportNative.Current());
                    plan=await Host.Call(()=>ImportNative.Prepare(target,rows,include,ct,report));
                    ct.ThrowIfCancellationRequested();
                }))using(var dialog=new ImportDialog(Host,plan))dialog.ShowDialog(this);
            }catch(Exception ex){Error(ex);}
            finally{if(plan!=null)plan.Dispose();ShowPart();}
        }
        void Step(){
            try{using(var d=new StepDialog(Host)){
                d.ShowDialog(this);
                if(d.Output!="" && Confirm("已生成 EDZ。将该文件添加至当前列表？\r\n"+d.Output))Append(new[]{d.Output});
            }}catch(Exception e){Error(e);}
        }
    }
}
