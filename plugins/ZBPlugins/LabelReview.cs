using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.Graphics;
using Form=System.Windows.Forms.Form;

namespace ZBPlugins {
    internal sealed class LabelReview {
        internal const string Repair="可处理",Skipped="已跳过",Kept="已保留";
        internal sealed class Entry {
            internal string State,Reason,Tag,Device,View;
            internal JumpTarget[] Points;
            internal string[] Cells(){return new[]{State,Reason,Tag,Device,View};}
        }
        internal readonly List<Entry> Rows=new List<Entry>();

        internal void Add(string state,string reason,ViewPlacement view,string tag,string device,params Placement[] items) {
            var points=JumpTarget.Unique(items.Select(item=>Navigation.Point(item,item is ViewPlacement?"模型视图":
                item is ViewPart?"视图部件":"原标注",device)));
            if(points.Length==0)points=JumpTarget.Unique(new[]{Navigation.Point(view,"模型视图")});
            Rows.Add(new Entry {State=state,Reason=reason,Tag=tag,Device=device,Points=points,
                View=ProjectAudit.Direction(view.ViewDirection)+" - "+view.ObjectIdentifier});
        }

        internal Form Dialog(string page,string summary,JumpTarget pageTarget,Action<JumpTarget> open) {
            var dlg=ToolUi.Dialog(ToolUi.Caption(page,"检查标注","只读"),1040,690);
            var text=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
                TabStop=false,BorderStyle=BorderStyle.None,Text=summary,AccessibleName="检查摘要"};
            var panel=new Panel {Dock=DockStyle.Top,Height=110,Padding=new Padding(9,7,4,5),BackColor=PluginTheme.Field};
            panel.Controls.Add(text);
            var filter=ToolUi.Buttons();filter.Dock=DockStyle.Top;filter.FlowDirection=FlowDirection.LeftToRight;
            filter.Padding=new Padding(0,5,0,0);
            var state=new PluginCombo {DropDownStyle=ComboBoxStyle.DropDownList,Width=135,AccessibleName="检查结果"};
            state.Items.AddRange(new[]{"全部",Repair,Skipped,Kept});state.SelectedIndex=0;
            var search=new TextBox {Width=208,AccessibleName="搜索位号、设备或视图"};
            var count=new Label {AutoSize=true,Padding=new Padding(4,5,0,0)};
            filter.Controls.AddRange(new Control[]{state,new Label{Text="查找",AutoSize=true,Padding=new Padding(6,5,0,0)},search,count});
            var table=ToolUi.Table(new[]{"结果","原因或操作","位号","完整设备标识","视图及编号"},false);
            table.MultiSelect=false;table.Name="LabelRows";
            table.Columns[0].FillWeight=55;table.Columns[1].FillWeight=152;table.Columns[2].FillWeight=68;
            table.Columns[3].FillWeight=194;
            var bar=ToolUi.Buttons();
            var close=ToolUi.Btn("关闭");close.DialogResult=DialogResult.Cancel;
            var go=ToolUi.Btn("定位");go.Name="Locate";
            var showPage=ToolUi.Btn("打开布局页");
            var hint=ToolUi.Intro("双击结果或按 Enter 定位。检查不会改动标注。",40);
            hint.AutoSize=true;hint.Padding=new Padding(0,10,12,0);
            bar.Controls.AddRange(new Control[]{close,go,showPage,hint});
            var entries=Rows.OrderBy(x=>x.State==Repair?0:x.State==Skipped?1:2).ThenBy(x=>x.View).ThenBy(x=>x.Device)
                .Select(x=>{var cells=x.Cells();return new {x.State,Cells=cells,Row=ToolUi.Row(table,x,cells)};}).ToArray();
            Action fill=()=>{
                string query=search.Text.Trim();
                string kind=state.SelectedIndex>0?state.Text:null;
                table.SuspendLayout();
                try {
                    table.Rows.Clear();
                    ToolUi.AddRows(table,entries.Where(x=>(kind==null || x.State==kind) && (query.Length==0 ||
                        x.Cells.Any(c=>(c??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0))).Select(x=>x.Row));
                    if(table.Rows.Count>0)table.CurrentCell=table.Rows[0].Cells[0];
                    go.Enabled=table.Rows.Count>0;
                    count.Text=table.Rows.Count+" / "+entries.Length+" 项";
                }finally{table.ResumeLayout();}
            };
            Action<DataGridViewRow> locate=row=>{
                if(row!=null)Navigation.Go(dlg,((Entry)row.Tag).Points,open);
            };
            table.CurrentCellChanged+=(s,e)=>{
                var item=table.CurrentRow==null?null:table.CurrentRow.Tag as Entry;
                go.Text=item!=null && item.Points.Length>1?"选择定位":"定位";
            };
            Navigation.OnActivate(table,locate);
            showPage.Click+=(s,e)=>Navigation.Go(dlg,new[]{pageTarget},open);
            go.Click+=(s,e)=>locate(table.CurrentRow);
            state.SelectedIndexChanged+=(s,e)=>fill();
            search.TextChanged+=(s,e)=>fill();
            GridKeys.Find(dlg,search,table);
            dlg.Controls.Add(table);dlg.Controls.Add(filter);dlg.Controls.Add(panel);dlg.Controls.Add(bar);dlg.CancelButton=close;
            dlg.Shown+=(s,e)=>{fill();table.Focus();};
            return dlg;
        }
    }
}
