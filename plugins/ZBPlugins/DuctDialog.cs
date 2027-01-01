using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins.Mounting;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed class DuctDialog:PluginForm {
        static readonly string[] Columns={"路径段","结论","连接数","护套 / 线","缺外径","原生占用","外径估算","槽宽 mm","进出点","槽口复核","通道规则"};
        readonly DataGridView rows=RailView.Table(Columns,-34,-25,72,87,75,96,97,85,73,87,-22);
        readonly WireBook book;
        readonly DuctResult[] results;
        readonly Dictionary<DuctResult,DataGridViewRow> cache=new Dictionary<DuctResult,DataGridViewRow>();
        readonly Dictionary<DuctResult,string> searchText=new Dictionary<DuctResult,string>();
        bool binding;
        readonly Label summary=RailView.Text("");
        readonly TextBox search=RailView.Field();
        readonly TextBox info=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,Margin=Padding.Empty,Dock=DockStyle.Fill};
        readonly Button pick=RailView.Small("查看途经连接"),export=RailView.Small("导出可见 CSV");
        readonly PluginCombo filter=RailView.Choice("全部路径段","仅线槽","占用预警或超限","槽口待复核","资料不足","有通道规则");
        internal DuctResult Current {get{return rows.CurrentRow==null?null:rows.CurrentRow.Tag as DuctResult;}}
        internal DuctDialog(WireBook data){
            book=data;
            Text=ToolUi.Caption("ZBPlugins",book.Project,book.Space,"线槽与路径段汇总");
            ClientSize=new Size(1280,646);MinimumSize=new Size(945,496);Padding=new Padding(10,7,10,6);
            results=book.Ducts.Where(d=>(d.Node.Duct || !d.Node.Curved && (d.Node.Area>0 || d.Wires.Length>0)) &&
                (!book.Scoped || book.SelectedNodes.Contains(d.Node.Id) || d.Wires.Any(w=>w.Selected)))
                .OrderByDescending(Risk).ThenByDescending(r=>r.Warnings).ThenByDescending(Ratio).ThenBy(d=>d.Node.Name).ToArray();
            var body=RailView.Rows(36,34,-100,37);
            var bar=RailView.Line(177,45,-100,64);
            var clear=RailView.Small("清空");bar.Controls.Add(filter);bar.Controls.Add(RailView.Text("查找"));
            bar.Controls.Add(search);bar.Controls.Add(clear);body.Controls.Add(bar,0,0);body.Controls.Add(summary,0,1);
            var split=new PaneSplit("DuctSummary",Orientation.Horizontal,69,157,96);
            split.Panel1.Controls.Add(rows);split.Panel2.Controls.Add(info);
            var close=RailView.Small("关闭");close.DialogResult=DialogResult.Cancel;CancelButton=close;
            var footer=RailView.Line(-100,123,123,86);
            footer.Controls.Add(RailView.Text("统计包含本空间隐藏接线，同一护套计一次。双击路径段查看检查范围内的连接。"));
            footer.Controls.Add(export);footer.Controls.Add(pick);footer.Controls.Add(close);
            body.Controls.Add(split,0,2);body.Controls.Add(footer,0,3);Controls.Add(body);
            GridKeys.Find(this,search,rows);
            search.TextChanged+=(s,e)=>RefreshList();filter.SelectedIndexChanged+=(s,e)=>RefreshList();
            clear.Click+=(s,e)=>{search.Clear();filter.SelectedIndex=0;search.Focus();};
            rows.CurrentCellChanged+=(s,e)=>{if(!binding)Describe();};Navigation.OnActivate(rows,r=>Choose());
            export.Click+=(s,e)=>Save();pick.Click+=(s,e)=>Choose();
            Shown+=(s,e)=>{split.ResetSplit();RefreshList();};
        }
        static double Ratio(DuctResult r){return r.Effective>=0?r.Effective:r.Calculated;}
        int Risk(DuctResult r){return Ratio(r)>=book.Limits.Full?3:Ratio(r)>=book.Limits.Warning?2:r.Warnings>0?1:0;}
        string State(DuctResult r){
            var kind=Risk(r);
            return kind>=2?(r.Effective<0?"下限":"")+(kind==3?"达到上限":"预警"):r.State!=""?r.State:
                r.Wires.Length==0?"无途经连接":r.Node.Fill>=0?"已读原生值":"估算";
        }
        string[] Cells(DuctResult d){
            return new[]{d.Node.Label,State(d),d.Wires.Length.ToString(),d.Shells.ToString(),d.Missing.ToString(),DuctResult.Percent(d.Node.Fill),
                (d.Missing>0 && d.Calculated>=0?"≥ ":"")+DuctResult.Percent(d.Calculated),d.Opening==0?"—":XYZ.Number(d.Opening),
                d.Entries.ToString(),d.Warnings.ToString(),d.Node.Rule};
        }
        bool Match(DuctResult d,string query){
            switch(filter.SelectedIndex){
                case 1:if(!d.Node.Duct)return false;break;
                case 2:if(Risk(d)<2)return false;break;
                case 3:if(d.Warnings==0)return false;break;
                case 4:if(d.Missing==0 && d.Effective>=0 && (!d.Node.Duct || d.Opening>0))return false;break;
                case 5:if(d.Node.Rule=="")return false;break;
            }
            if(query.Length==0)return true;
            string text;
            if(!searchText.TryGetValue(d,out text))
                searchText[d]=text=d.Node.Label+" "+d.Node.Rule+" "+String.Join(" ",d.Wires.Select(w=>w.Title+" "+w.Group));
            return text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }
        DataGridViewRow Row(DuctResult d){
            DataGridViewRow row;
            if(cache.TryGetValue(d,out row))return row;
            row=ToolUi.Row(rows,d,Cells(d));
            row.Cells[1].ToolTipText=d.Report;
            if(Risk(d)>0)row.Cells[1].Style.ForeColor=PluginTheme.Warning;
            return cache[d]=row;
        }
        void RefreshList(){
            var prev=Current;int at=rows.FirstDisplayedScrollingRowIndex;
            string query=search.Text.Trim();
            var visible=results.Where(d=>Match(d,query)).ToArray();
            binding=true;
            try{
                rows.Rows.Clear();ToolUi.AddRows(rows,visible.Select(Row));
                GridKeys.Restore(rows,prev,at);
            }finally{binding=false;}
            summary.Text="可见 "+visible.Length+" / "+results.Length+" 段    达到预警 "+visible.Count(d=>Risk(d)>=2)+
                " 段    槽口待复核 "+visible.Count(d=>d.Warnings>0)+" 段    预警 "+DuctResult.Percent(book.Limits.Warning)+
                "    上限 "+DuctResult.Percent(book.Limits.Full)+"    仅用于工艺复核";
            export.Enabled=visible.Length!=0;Describe();
        }
        void Describe(){
            var d=Current;
            pick.Enabled=d!=null && d.Wires.Any(w=>w.Selected);
            if(d==null){info.Text="没有符合筛选的路径段。";return;}
            info.Text=d.Report+"\r\n"+d.Node.Rule+"    "+(d.Node.Finger>0?"齿宽 "+WireRun.Measure(d.Node.Finger):"")+
                "    并排估算需人工确认实际槽口、分层和进出方向。\r\n"+
                String.Join("\r\n",d.Wires.Select(w=>w.Title+"    "+w.Category+"    "+WireRun.Measure(w.Diameter)+
                    "    "+String.Join("，",w.Findings.Where(f=>!f.Missing && f.Node==d.Node).Select(f=>f.Issue))));
        }
        void Choose(){if(pick.Enabled)DialogResult=DialogResult.OK;}
        void Save(){
            try{
                var header=Columns.Concat(new[]{"槽宽来源","截面积 mm²","已知占用 mm²","关联连接","预警","上限"}).ToArray();
                var data=rows.Rows.Cast<DataGridViewRow>().Select(r=>(DuctResult)r.Tag).Select(d=>Cells(d).Concat(
                    new[]{d.Opening==0?"":d.WidthSource,d.Node.Area>0?XYZ.Number(d.Node.Area):"",XYZ.Number(d.KnownArea),
                        String.Join(" / ",d.Wires.Select(w=>w.Code)),DuctResult.Percent(book.Limits.Warning),DuctResult.Percent(book.Limits.Full)}).ToArray());
                ToolUi.Notice(ToolUi.SaveSheet(book.Path,book.Project,"线槽与路径段汇总",header,data),"已导出路径段",this);
            }catch(Exception ex){ToolUi.Notice(ex.Message,"导出失败",this,true);}
        }
    }
}
