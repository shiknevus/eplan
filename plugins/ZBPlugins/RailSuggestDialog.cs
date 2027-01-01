using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins.Mounting {
    internal sealed class RailSuggestDialog:PluginForm {
        static readonly string[] Header={"导轨","起点 mm","末端 mm","估算总长 mm","较原位 mm","最少弯数","两侧余量 mm","已计 / 缺失","中心估算"};
        readonly RailBook book;
        readonly RailSuggestion[] results;
        readonly DataGridView table=RailView.Table(Header,-35,94,94,123,104,90,119,108,90);
        readonly RailStrip strip=new RailStrip{Cursor=Cursors.Default};
        readonly TextBox lines=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,Margin=Padding.Empty};
        readonly Label hint=RailView.Heading("");
        readonly Button apply=RailView.Small("带入排布预览"),save=RailView.Small("导出可见 CSV");
        readonly PluginCombo target=RailView.Choice("全部可用导轨");
        internal RailSuggestion Selected {get{return table.CurrentRow==null?null:table.CurrentRow.Tag as RailSuggestion;}}
        internal RailSuggestDialog(RailBook data,RailSuggestion[] alternatives) {
            book=data;results=alternatives;
            Text=ToolUi.Caption("ZBPlugins",book.Project,book.Space,"推荐安装位置");
            ClientSize=new Size(1200,660);MinimumSize=new Size(945,515);
            Padding=new Padding(10,7,10,5);
            var body=RailView.Rows(36,-100,36);
            var caption=RailView.Line(213,-100);
            target.Items.AddRange(results.Select(r=>r.Plan.Target).Distinct().ToArray());
            caption.Controls.Add(target);caption.Controls.Add(RailView.Text("优先比较可估算的接线数量，再按正交距离、最少弯数和余量排序。仅列出有变化的位置。"));
            body.Controls.Add(caption,0,0);
            var split=new PaneSplit("PlacementCandidates",Orientation.Horizontal,57,138,146);
            split.Panel1.Controls.Add(table);
            var lower=RailView.Rows(32,67,-100);
            lower.Controls.Add(hint,0,0);lower.Controls.Add(strip,0,1);lower.Controls.Add(lines,0,2);
            split.Panel2.Controls.Add(lower);body.Controls.Add(split,0,1);
            var footer=RailView.Line(-100,134,143,77);
            var cancel=RailView.Small("取消");cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
            footer.Controls.Add(RailView.Text("上行为原位置，下行为候选。估算未计绕障、实际线槽和线端余量。"));
            footer.Controls.Add(save);footer.Controls.Add(apply);footer.Controls.Add(cancel);body.Controls.Add(footer,0,2);
            Controls.Add(body);PluginTheme.StyleButton(apply,true);
            Shown+=(s,e)=>{split.ResetSplit();Filter();};
            target.SelectedIndexChanged+=(s,e)=>Filter();
            table.CurrentCellChanged+=(s,e)=>Describe();
            Navigation.OnActivate(table,r=>Choose());
            apply.Click+=(s,e)=>Choose();
            save.Click+=(s,e)=>RailView.Export(this,book,"推荐安装位置",Header.Concat(new[]{"估算明细"}).ToArray(),
                table.Rows.Cast<DataGridViewRow>().Select(r=>(RailSuggestion)r.Tag).Select(suggestion=>
                    Cells(suggestion).Concat(new[]{String.Join(" | ",suggestion.Detail)}).ToArray()));
        }
        static string[] Cells(RailSuggestion s){
            return new[]{s.Plan.Target.Name,RailPlan.Mm(s.Plan.Request.Distance),RailPlan.Mm(s.Plan.Items.Max(x=>x.End)),s.Estimated,
                s.Delta,s.Count==0?"—":s.Bends.ToString(),RailPlan.Mm(s.Room),s.Count+" / "+s.Unknown,s.Approx.ToString()};
        }
        void Filter(){
            table.Rows.Clear();
            ToolUi.AddRows(table,results.Where(x=>target.SelectedIndex==0 || target.SelectedItem==x.Plan.Target).Select(s=>{
                var row=ToolUi.Row(table,s,Cells(s));
                if(s.Unknown>0 || s.Count==0)row.Cells[7].Style.ForeColor=PluginTheme.Warning;
                if(s.Delta.StartsWith("+"))row.Cells[4].Style.ForeColor=PluginTheme.Warning;
                if(s.Delta.StartsWith("-"))row.Cells[4].Style.ForeColor=RailView.Added;
                return row;
            }));
            Describe();
        }
        void Describe(){
            var s=Selected;apply.Enabled=s!=null;save.Enabled=table.Rows.Count>0;
            if(s==null){hint.Text="";lines.Clear();strip.Line=null;strip.Invalidate();return;}
            strip.Line=s.Plan.Target;strip.Plan=s.Plan;strip.Invalidate();
            hint.Text=s.Plan.Target.Name+"    "+s.Plan.Target.Direction+"    "+s.Plan.Items.Count+" 个元件    "+
                (s.Count==0?"缺少可匹配的接线坐标，仅按空间推荐":
                "较原位 "+s.Delta+" mm    两侧余量取最小值，已扣指定间距与留量")+
                (book.SkippedAnchors>0?"    另有 "+book.SkippedAnchors+" 条图纸连接读取受限":"");
            lines.Text=String.Join("\r\n",s.Plan.Items.Select(x=>x.Part.Label+"    "+RailPlan.Mm(x.Start)+" – "+
                RailPlan.Mm(x.End)+" mm    "+x.Reason).Concat(s.Detail));
        }
        void Choose(){if(Selected!=null)DialogResult=DialogResult.OK;}
    }
}
