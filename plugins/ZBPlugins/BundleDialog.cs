using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZBPlugins.Mounting;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed partial class RouteView {
        static readonly RouteStrokes.Ink trunkInk=new RouteStrokes.Ink(Color.FromArgb(255,166,77),2.1f,7);
        BundlePlan bundle;
        internal void Bundle(BundlePlan data){
            bundle=data;pathsDirty=true;Invalidate();
        }
        void DrawBundle(){
            if(bundle==null || bundle.Plan!=plan)return;
            foreach(var span in bundle.Spans.Where(x=>x.Shared))strokes.Line(span.Line.A,span.Line.B,trunkInk);
        }
        void DrawBundleTies(Graphics g){
            if(bundle==null || bundle.Plan!=plan)return;
            using(var edge=new Pen(Color.FromArgb(44,38,29),3))
            using(var pen=new Pen(Color.FromArgb(255,242,200),1.6f)){
                foreach(var p in bundle.Spans.SelectMany(s=>s.Positions(bundle.Options.Pitch)).Take(1500)){
                    if(!strokes.Visible(p))continue;
                    var pt=camera.Map(p);
                    g.DrawEllipse(edge,pt.X-3,pt.Y-3,6,6);g.DrawEllipse(pen,pt.X-3,pt.Y-3,6,6);
                }
            }
        }
    }
    internal sealed partial class RouteDialog {
        readonly PluginCombo strategy=RailView.Choice(BundlePlan.Names);
        readonly Button compare=RailView.Small("线束与方案对比…");
        readonly Label metrics=RailView.Text("");
        double pitch=150;
        Control PlanningBar(){
            var line=RailView.Line(43,138,143,-100);
            line.Dock=DockStyle.Top;line.Height=34;
            line.Controls.Add(RailView.Text("方案"));line.Controls.Add(strategy);line.Controls.Add(compare);line.Controls.Add(metrics);
            strategy.Name="RouteStrategy";compare.Name="ComparePlans";
            strategy.SelectedIndexChanged+=(s,e)=>{if(!changing)Rebuild();};
            compare.Click+=(s,e)=>Compare();
            tips.SetToolTip(strategy,"短路径和少弯是寻路偏好。共用主干优先复用已规划的同方向区间。");
            tips.SetToolTip(compare,"对比同一组选点或连接的 4 种路径。勾选至少 2 条连接可分析共用段和扎带。");
            return line;
        }
        void ShowBundle(){
            view.Bundle(null);metrics.Text="";
            bool valid=Options!=null && Chosen.Count>=2;
            compare.Enabled=!loading && valid;
            if(!valid)return;
            var info=new BundlePlan(Plan,Options,Chosen);
            if(!info.Valid){metrics.Text="可对比其他方案";return;}
            bool highlight=Options.Goal==RouteGoal.Bundle;
            if(highlight)view.Bundle(info);
            metrics.Text=(Options.Connections.Count>0?"逐线合计 ":"路径估算 ")+XYZ.Number(info.Length)+" mm    "+info.Turns+" 弯"+
                (highlight?"    共干 "+XYZ.Number(info.Trunk)+" mm":"");
            tips.SetToolTip(metrics,metrics.Text+"\n含出线段，非下料数据。"+(highlight?"橙色为共用主干，圆环为扎带建议。":""));
        }
        async void Compare(){
            if(busy || loading || job.Stopping)return;
            await RefreshPreview();
            if(job.Stopping || busy || loading || !compare.Enabled || Options==null)return;
            var snapshot=Options;var points=Chosen;
            BundlePlan[] plans;
            BeginWork();
            try{
                plans=await Task.Run(()=>BundlePlan.Compare(scene,points,snapshot,(message,n)=>{
                    job.Check();job.Report("对比方案    "+message,n);
                }));
                job.Check();
            }catch(OperationCanceledException){return;}
            catch(Exception e){ToolUi.Notice(e.Message,"路径对比失败",this,true);return;}
            finally{EndWork();}
            using(var dialog=new BundleDialog(plans,snapshot.Goal,scene,points,export)){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                pitch=dialog.Pitch;
                changing=true;strategy.SelectedIndex=(int)dialog.Chosen;changing=false;
            }
            Rebuild();
        }
    }
    internal sealed class BundleDialog:PluginForm {
        internal RouteGoal Chosen;
        internal double Pitch;
        readonly BundlePlan[] plans;
        readonly IList<Port> ports;
        readonly RouteView view;
        readonly DataGridView list=RailView.Table(new[]{"方案","逐线合计 mm","拐弯","共干 mm","新增 mm","扎带","状态"},-27,121,72,94,99,74,-31);
        readonly DataGridView segments=RailView.Table(new[]{"区段","关联连接","长度 mm","起点 → 终点 (mm)","扎带"},86,-34,85,-53,62);
        readonly TextBox spacing=RailView.Field();
        readonly Label summary=RailView.Text(""),selection=RailView.Text("");
        readonly Button pick=RailView.Small("带入路径预览"),save=RailView.Small("导出方案 CSV"),close=RailView.Small("取消");
        readonly PluginTip tips=new PluginTip();
        readonly Func<string[],IEnumerable<string[]>,string> export;
        BundlePlan Current {get{return list.CurrentRow==null?null:list.CurrentRow.Tag as BundlePlan;}}
        BundleSpan Selected {get{return segments.CurrentRow==null?null:segments.CurrentRow.Tag as BundleSpan;}}
        bool loading;
        internal BundleDialog(BundlePlan[] data,RouteGoal goal,RouteScene scene,IList<Port> chosen,
            Func<string[],IEnumerable<string[]>,string> write){
            plans=data;ports=chosen;Chosen=goal;Pitch=plans[0].Options.Pitch;export=write;
            Text=ToolUi.Caption("ZBPlugins","智能线束与路径对比");
            ClientSize=new Size(1320,730);MinimumSize=new Size(960,570);Padding=new Padding(10,7,10,7);
            view=new RouteView(scene);
            var parent=RailView.Rows(36,146,-100,42,38);
            int n=plans[0].Options.Connections.Count;
            if(n==0)list.Columns[1].HeaderText="网络估算 mm";
            string desc=n>0?n+" 条连接，逐条合计含两端直出，拐弯仅统计正交路径。":"自由选点按网络统计。选择多条原理图连接后可统计共干与扎带。";
            parent.Controls.Add(RailView.Heading(desc+"  数值用于方案比较，不作下料依据。"),0,0);
            parent.Controls.Add(list,0,1);
            var split=new PaneSplit("BundleColumns",Orientation.Vertical,52,396,345);
            var left=RailView.Rows(32,-100,54);
            left.Controls.Add(summary,0,0);left.Controls.Add(segments,0,1);left.Controls.Add(selection,0,2);
            split.Panel1.Controls.Add(left);
            var right=RailView.Rows(32,-100);
            var top=RailView.Line(-100,64,72);
            var fit=RailView.Small("全图");var locate=RailView.Small("定位");
            top.Controls.Add(RailView.Text("橙色共干，圆环为建议扎带，青色为新增分支"));top.Controls.Add(fit);top.Controls.Add(locate);
            right.Controls.Add(top,0,0);right.Controls.Add(view,0,1);split.Panel2.Controls.Add(right);
            parent.Controls.Add(split,0,2);
            var paramsLine=RailView.Line(155,85,83,-100);
            var update=RailView.Small("更新");
            paramsLine.Controls.Add(RailView.Text("扎带参考间距 (mm)"));paramsLine.Controls.Add(spacing);
            paramsLine.Controls.Add(update);paramsLine.Controls.Add(RailView.Text("只在共用直段内等距建议，需核对固定面、分支及检修空间。"));
            parent.Controls.Add(paramsLine,0,3);
            var footer=RailView.Line(-100,134,136,91);
            footer.Controls.Add(RailView.Text("带入后仍需确认生成，扎带不会写入工程。"));footer.Controls.Add(save);footer.Controls.Add(pick);footer.Controls.Add(close);
            parent.Controls.Add(footer,0,4);Controls.Add(parent);
            PluginTheme.StyleButton(pick,true);CancelButton=close;close.DialogResult=DialogResult.Cancel;
            spacing.Text=XYZ.Number(Pitch);
            update.Click+=(s,e)=>SetPitch();
            spacing.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;SetPitch();}};
            fit.Click+=(s,e)=>view.Fit(0);locate.Click+=(s,e)=>Highlight(true);
            list.CurrentCellChanged+=(s,e)=>Describe();
            segments.CurrentCellChanged+=(s,e)=>Highlight(false);
            Navigation.OnActivate(segments,r=>Highlight(true));
            pick.Click+=(s,e)=>{if(SetPitch() && Current!=null && Current.Valid){Chosen=Current.Goal;DialogResult=DialogResult.OK;}};
            save.Click+=(s,e)=>Export();
            Shown+=(s,e)=>{split.ResetSplit();RefreshPlans(Chosen);view.Display(0,false,true,false,true);};
        }
        static string[] Metrics(BundlePlan b){
            return new[]{b.Name,b.Valid?XYZ.Number(b.Length):"",b.Valid?b.Turns.ToString():"",b.Valid?XYZ.Number(b.Trunk):"",
                b.Valid?XYZ.Number(b.Added):"",b.Valid?b.Ties.ToString():"",!b.Valid?b.Issue:b.Added==0?"已有覆盖":"可预览"};
        }
        void RefreshPlans(RouteGoal goal){
            loading=true;list.Rows.Clear();
            foreach(var b in plans){
                var row=list.Rows[list.Rows.Add(Metrics(b))];row.Tag=b;
                row.Cells[6].ToolTipText=b.Issue;
                if(!b.Valid)row.Cells[6].Style.ForeColor=PluginTheme.Warning;
                if(b.Goal==goal)list.CurrentCell=row.Cells[0];
            }
            loading=false;Describe();
        }
        bool SetPitch(){
            double value=WireGeometry.Millimetres(spacing.Text);
            if(!(value>=1 && value<=10000)){
                ToolUi.Notice("请输入 1 到 10000 mm 的扎带参考间距。","参考间距",this,true);
                spacing.Focus();spacing.SelectAll();return false;
            }
            if(value!=Pitch){
                Pitch=value;
                foreach(var b in plans)b.Options.Pitch=Pitch;
                RefreshPlans(Current==null?Chosen:Current.Goal);
            }
            return true;
        }
        void Describe(){
            if(loading || Current==null)return;
            var b=Current;loading=true;
            segments.Rows.Clear();
            if(b.Valid){
                var rows=b.Spans.Select(s=>{
                    var row=(DataGridViewRow)segments.RowTemplate.Clone();
                    row.CreateCells(segments,s.Type,String.Join("，",s.Owners),XYZ.Number(s.Line.Length),s.Line.A+" → "+s.Line.B,s.Ties(Pitch));
                    if(s.Shared)row.Cells[0].Style.ForeColor=Color.FromArgb(255,166,77);
                    row.Tag=s;return row;
                }).ToArray();
                if(rows.Length>0)segments.Rows.AddRange(rows);
            }
            loading=false;
            pick.Enabled=b.Valid;save.Enabled=export!=null;
            summary.Text=b.Valid?"共干 "+b.Spans.Count(x=>x.Shared)+" 段    全部 "+b.Spans.Count+" 段    建议扎带 "+b.Ties+" 处":b.Issue;
            tips.SetToolTip(summary,summary.Text);
            view.Preview(ports,b.Plan,b.Options,null,null,ports);view.Bundle(b.Valid?b:null);
            Highlight(false);
        }
        void Highlight(bool locate){
            if(loading)return;
            var s=Selected;
            view.Mark(s==null?(XYZ?)null:s.Line.A.With(s.Line.Axis,s.Line.A[s.Line.Axis]+s.Line.Length/2),locate);
            selection.Text=s==null?"":s.Line.A+" → "+s.Line.B+" mm\r\n"+
                (s.Shared?"扎带 "+String.Join(" | ",s.Positions(Pitch).Take(8)):String.Join("，",s.Owners));
            tips.SetToolTip(selection,selection.Text);
        }
        internal IEnumerable<string[]> Report(){
            foreach(var b in plans){
                var head=Metrics(b);
                yield return head.Concat(new[]{"合计","","","","","","",XYZ.Number(Pitch)}).ToArray();
                if(!b.Valid)continue;
                foreach(var link in b.Options.Connections){
                    var path=b.Plan.Paths[link.Key];
                    yield return head.Concat(new[]{"逐线",link.Number+" ["+link.Key+"]",link.From.Label,link.To.Label,
                        XYZ.Number(BundlePlan.Estimate(path,new[]{link.From,link.To})),BundlePlan.CountTurns(path).ToString(),"",""}).ToArray();
                }
                foreach(var span in b.Spans){
                    string owners=String.Join("，",span.Owners);
                    yield return head.Concat(new[]{span.Type,owners,span.Line.A.ToString(),span.Line.B.ToString(),
                        XYZ.Number(span.Line.Length),"",span.Line.Existing?"已有覆盖":"新增",""}).ToArray();
                    foreach(var p in span.Positions(Pitch))
                        yield return head.Concat(new[]{"建议扎带",owners,p.ToString(),"","","","",XYZ.Number(Pitch)}).ToArray();
                }
            }
        }
        void Export(){
            if(!SetPitch())return;
            try{
                var header=list.Columns.Cast<DataGridViewColumn>().Select(c=>c.HeaderText).Concat(
                    new[]{"项目","关联连接","起点 / 扎带坐标","终点","区段或逐线 mm","逐线拐弯","覆盖情况","参考间距 mm"}).ToArray();
                ToolUi.Notice(export(header,Report()),"已导出方案与线束明细",this);
            }catch(Exception ex){ToolUi.Notice(ex.Message,"导出失败",this,true);}
        }
        protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);}
    }
}
