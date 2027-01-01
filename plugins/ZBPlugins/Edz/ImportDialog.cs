using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins.Edz {
    internal sealed class TargetDialog:PluginForm {
        readonly PluginCombo kind=EdzUi.Choice(215,"新建独立部件库 (.alk)","已有独立部件库 (.alk)","EPLAN 当前部件库");
        readonly TextBox path=EdzUi.Input(420);
        readonly Label note=EdzUi.Note("",74);
        internal Destination Target {get;private set;}
        internal TargetDialog(){
            Text=ToolUi.Caption("ZBPlugins","EDZ 批量导入","选择目标");
            ClientSize=new Size(680,230);MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedDialog;
            Padding=new Padding(14,10,14,5);
            path.ReadOnly=true;
            var browse=EdzUi.Button("选择…",Choose);
            var file=EdzUi.Bar(EdzUi.Text("库文件"),path,browse);
            var buttons=ToolUi.Buttons();
            var cancel=EdzUi.Button("取消",Close);CancelButton=cancel;
            buttons.Controls.Add(cancel);buttons.Controls.Add(EdzUi.Button("开始预检",Proceed,true));
            Controls.Add(note);Controls.Add(file);Controls.Add(EdzUi.Bar(EdzUi.Text("导入目标"),kind));
            Controls.Add(buttons);
            kind.SelectedIndexChanged+=(s,e)=>{path.Text="";file.Enabled=kind.SelectedIndex!=2;Explain();};
            Explain();
        }
        void Explain(){
            note.Text=kind.SelectedIndex==2?
                "将核对 EPLAN 当前库、宏、图片和文档目录。确认写入后会修改当前部件库和主数据目录。\r\n预检只生成清单，更新现有编号必须逐项勾选。":
                "独立库采用同目录下的“库名_资源”文件夹，部件记录使用绝对路径，不切换当前库。\r\n预检阶段不会创建目标库，确认写入后才会安装资源。";
        }
        void Choose(){
            string selected=kind.SelectedIndex==0?
                EdzUi.Save(this,"新建独立部件库","EPLAN 部件库|*.alk","EDZ_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".alk"):
                EdzUi.Browse(this,"选择独立部件库","EPLAN 部件库|*.alk");
            if(selected!=null)path.Text=selected;
        }
        void Proceed(){
            try{
                if(kind.SelectedIndex!=2){
                    if(path.Text=="")Choose();
                    if(path.Text=="")return;
                    if(File.Exists(path.Text)!=(kind.SelectedIndex==1))throw new IOException("库文件状态已变化，请重新选择。");
                    Target=Destination.Local(path.Text);
                }
                DialogResult=DialogResult.OK;Close();
            }catch(Exception ex){ToolUi.Notice(ex.Message,Text,this,true);}
        }
    }

    internal sealed class ImportDialog:EdzDialog {
        readonly ImportPlan plan;
        readonly DataGridView grid=EdzUi.Grid(ImportLine.Columns,new[]{94,200,70,130,158,133,360,285},true);
        readonly TextBox detail=EdzUi.Details(158);
        readonly CheckRange range=new CheckRange();
        readonly Button apply;
        readonly PluginCombo filter=EdzUi.Choice(145,"所有记录","新增","更新","不可导入","已勾选");
        List<ImportLine> shown;
        int added,updated;
        internal ImportDialog(CommandHost host,ImportPlan data):base("EDZ 批量导入 · 写入前核对",host,1250,760){
            plan=data;shown=plan.Lines;
            var dest=data.Target;
            var paths=EdzUi.Details(92);paths.Dock=DockStyle.Top;
            paths.Text=(dest.Independent?(data.FileExisted?"独立库":"新建库"):"当前库")+"    "+dest.Title+"\r\n宏    "+dest.MacroRoot+
                "\r\n图片    "+dest.ImageRoot+"\r\n文档    "+dest.DocumentRoot;
            var warning=EdzUi.Note("只自动勾选新增项。选择更新会写入该编号的所有变型，关联记录只追加缺项。原生导入不支持整批撤销。",36);
            warning.ForeColor=PluginTheme.Warning;
            grid.Columns[2].Frozen=true;
            grid.CellValueNeeded+=(s,e)=>{
                if(e.RowIndex<0 || e.RowIndex>=shown.Count)return;
                var line=shown[e.RowIndex];
                e.Value=e.ColumnIndex==0?(object)line.Selected:line.Cells()[e.ColumnIndex-1];
            };
            grid.CellFormatting+=(s,e)=>{
                if(e.RowIndex>=0 && e.RowIndex<shown.Count && shown[e.RowIndex].Error!="")
                    e.CellStyle.ForeColor=PluginTheme.Warning;
            };
            grid.CurrentCellChanged+=(s,e)=>Describe();
            EdzUi.Toggle(grid,(index,shift)=>{
                if(index<0 || index>=shown.Count || shown[index].Error!="")return;
                range.Apply(index,shift && !shown[index].Exists,shown[index].Selected,(i,on)=>{
                    var line=shown[i];
                    if(line.Error=="" && (i==index || !line.Exists))line.Selected=on;
                });
                if(filter.SelectedIndex==4)Filter();else Count();
            });
            filter.SelectedIndexChanged+=(s,e)=>Filter();
            var bar=EdzUi.Bar(filter,EdzUi.Button("仅勾选新增",()=>Mark(true)),EdzUi.Button("全部取消",()=>Mark(false)),
                EdzUi.Button("查看预检清单…",Report));
            Body.Controls.Add(grid);Body.Controls.Add(detail);Body.Controls.Add(bar);Body.Controls.Add(warning);Body.Controls.Add(paths);
            apply=EdzUi.Button("确认导入…",Apply,true);Actions.Controls.Add(apply);
            Filter();
        }
        void Describe(){
            var cell=grid.CurrentCell;
            if(cell==null || cell.RowIndex>=shown.Count){detail.Clear();return;}
            var line=shown[cell.RowIndex];
            detail.Text=line.Operation+"    "+line.Row.Number+"    "+line.Row.Source.Path+"\r\n"+line.Description;
        }
        void Filter(){
            int at=filter.SelectedIndex;
            shown=at==0?plan.Lines:plan.Lines.Where(r=>at==4?r.Selected:r.Operation==filter.Text).ToList();
            range.Reset();EdzUi.Rows(grid,shown.Count);Count();Describe();
        }
        void Mark(bool on){
            foreach(var row in plan.Lines)row.Selected=on && !row.Exists && row.Error=="";
            Filter();
        }
        void Count(){
            grid.InvalidateColumn(0);
            added=plan.Lines.Count(x=>x.Selected && !x.Exists);updated=plan.Lines.Count(x=>x.Selected && x.Exists);
            int bad=plan.Lines.Count(x=>x.Error!="");
            apply.Enabled=added+updated>0;
            Status.Text="显示 "+shown.Count+" / "+plan.Lines.Count+"    已勾选新增 "+added+"    更新 "+updated+"    不可导入 "+bad;
        }
        void Report(){
            using(var dlg=new ResultDialog("EDZ 导入预检",plan.Target.Title,ImportLine.Columns,
                new[]{95,190,65,155,180,140,365,300},plan.Lines.Select(l=>l.Cells()).ToList()))dlg.ShowDialog(this);
        }
        async void Apply(){
            UiContext();
            Count();
            int count=added+updated;
            if(count==0 || Busy)return;
            var root=EdzUi.Folder(this,"选择导入结果清单的存放目录",plan.Target.Independent?Path.GetDirectoryName(plan.Target.File):null);
            if(root==null)return;
            int hidden=count-shown.Count(x=>x.Selected);
            var files=plan.Lines.Where(x=>x.Selected).SelectMany(x=>x.Assets).Distinct().Count(x=>!x.Exists);
            string message="目标"+(plan.Target.Independent?"独立部件库":"当前部件库")+"    "+plan.Target.Title+
                "\r\n新增 "+added+" 条，更新 "+updated+" 条，写入 "+files+" 个新文件。"+
                (hidden==0?"":"含筛选隐藏的 "+hidden+" 条。")+
                "\r\n关联记录仅追加缺项，同名资源内容不同时停止。已写入的文件和部件无法整批撤销，取消只影响未处理项。"+
                "\r\n确认开始写入？";
            if(!Confirm(message))return;
            BatchReport result=null;
            if(await Work("批量导入",async (ct,report)=>{
                result=await Host.Call(()=>ImportNative.Apply(plan,root,ct,report));
            })){
                Browser.ShowReport(this,"EDZ 导入结果",result,count);
                DialogResult=DialogResult.OK;Close();
            }else{
                // Reusing a preflight after an exception could turn an original
                // insert into an update or conceal a partial native write.
                DialogResult=DialogResult.Cancel;Close();
            }
        }
    }
}
