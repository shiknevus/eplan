using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins.Mounting {
    internal sealed class RailDiffDialog:PluginForm {
        static readonly string[] Headers={"复核结果","线号","源连接点","目标连接点","原线长","现线长","布线状态"};
        readonly RailBook book;
        readonly RailResult result;
        readonly DataGridView grid=RailView.Table(Headers,-32,88,-34,-34,88,88,118);
        readonly Label summary=RailView.Heading(""),detail=RailView.Text("");
        readonly PluginCheckBox only=new PluginCheckBox{Text="仅看待复核",Dock=DockStyle.Fill};
        readonly TextBox search=RailView.Field();
        readonly Button locate=ToolUi.Btn("定位端点"),export=ToolUi.Btn("导出可见 CSV");
        readonly Action<Form,WireChange> open;
        readonly PluginTip tips=new PluginTip();
        internal RailDiffDialog(RailBook data,RailRecord record,RailResult diff,string notice,Action<Form,WireChange> show) {
            book=data;result=diff;open=show;
            Text=ToolUi.Caption("ZBPlugins",book.Project,book.Space,RailTools.DiffTitle);
            ClientSize=new Size(1260,640);MinimumSize=new Size(880,440);
            Padding=new Padding(10,6,10,4);
            var pane=RailView.Rows(34,30,34,-100,84);
            var line=RailView.Line(-100,112,44,172,56);
            var clear=RailView.Small("清空");clear.Click+=(s,e)=>search.Clear();
            line.Controls.Add(summary);line.Controls.Add(only);line.Controls.Add(RailView.Text("查找"));
            line.Controls.Add(search);line.Controls.Add(clear);
            var info=RailView.Text(notice+"    移位前记录  "+record.At.ToString("yyyy-MM-dd HH:mm:ss")+
                "    "+record.Devices.Count+" 个元件，"+record.Wires.Count+" 条连接");
            var names=RailView.Text("已移位  "+(diff.Moved.Count==0?"无":String.Join("，",diff.Moved.Select(x=>x.Name)))+
                (diff.Missing.Count==0?"":"    未找到  "+String.Join("，",diff.Missing)));
            if(diff.Missing.Count!=0)names.ForeColor=PluginTheme.Warning;
            tips.SetToolTip(names,names.Text);tips.SetToolTip(info,info.Text);
            pane.Controls.Add(info,0,0);pane.Controls.Add(names,0,1);
            pane.Controls.Add(line,0,2);pane.Controls.Add(grid,0,3);pane.Controls.Add(detail,0,4);
            var footer=ToolUi.Buttons();var close=ToolUi.Btn("关闭");
            close.DialogResult=DialogResult.Cancel;CancelButton=close;
            footer.Controls.AddRange(new Control[]{close,locate,export});
            Controls.Add(pane);Controls.Add(footer);
            search.TextChanged+=(s,e)=>RefreshRows();
            GridKeys.Find(this,search,grid);
            only.CheckedChanged+=(s,e)=>RefreshRows();
            grid.SelectionChanged+=(s,e)=>Describe();
            Navigation.OnActivate(grid,row=>Go());
            locate.Click+=(s,e)=>Go();
            export.Click+=(s,e)=>ExportRows();
            Shown+=(s,e)=>RefreshRows();
        }
        void RefreshRows(){
            string filter=search.Text.Trim();
            grid.Rows.Clear();
            foreach(var change in result.Rows) {
                if(only.Checked && !change.Review)continue;
                var values=change.Cells();
                if(filter!="" && !values.Any(s=>s.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0))continue;
                var row=grid.Rows[grid.Rows.Add(values)];
                row.Tag=change;
                row.Cells[0].Style.ForeColor=change.Review?PluginTheme.Warning:RailView.Added;
            }
            summary.Text="受影响 "+result.Rows.Count+" 条    待复核 "+result.Rows.Count(x=>x.Review)+" 条    可见 "+grid.RowCount+" 条";
            export.Enabled=grid.RowCount>0;
            Describe();
        }
        WireChange Current {get{return grid.CurrentRow==null?null:grid.CurrentRow.Tag as WireChange;}}
        static string Delta(WireChange change,bool source) {
            var old=change.Before;var now=change.After;
            return WireChange.Changed(old==null?"—":RailView.Pin(source?old.A:old.B),now==null?"—":RailView.Pin(source?now.A:now.B));
        }
        void Describe(){
            var row=Current;
            locate.Enabled=row!=null && open!=null;
            if(row==null)detail.Text=result.Rows.Count>0?"没有匹配的连接，请调整筛选。":
                result.Missing.Count>0?"部分元件已不在原布局空间内，未找到关联连接。":
                result.Moved.Count==0?"记录中的元件尚未移位，不复核其他连接。":"移位的元件没有关联三维连接。";
            else detail.Text=row.Reason+"    [连接 "+row.Wire.Id+"]    请在 EPLAN 中复核，必要时重新布线。\r\n源    "+
                Delta(row,true)+"\r\n目标    "+Delta(row,false);
            tips.SetToolTip(detail,detail.Text);
        }
        void Go(){
            var row=Current;
            if(row==null || open==null)return;
            try{open(this,row);}
            catch(Exception e){ToolUi.Notice(e.Message,"定位端点",this,true);}
        }
        void ExportRows(){
            var titles=Headers.Concat(new[]{"原连接编号","现连接编号","源坐标变化 (mm)","目标坐标变化 (mm)"}).ToArray();
            RailView.Export(this,book,RailTools.DiffTitle,titles,grid.Rows.Cast<DataGridViewRow>()
                .Select(r=>(WireChange)r.Tag).Select(c=>c.Cells().Concat(new[]{
                    c.Before==null?"":c.Before.Id.ToString(),c.After==null?"":c.After.Id.ToString(),Delta(c,true),Delta(c,false)}).ToArray()));
        }
        protected override void Dispose(bool disposing){
            if(disposing)tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
