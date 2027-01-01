using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins.Wiring;
using ZBPlugins.Mounting;

namespace ZBPlugins {
    internal sealed partial class WireDialog:PluginForm {
        internal static readonly string[] Titles={"布线前检查","三维查线","局部重布线","实际外径与干涉","线槽与槽口","弯曲半径","强弱电分离"};
        WireBook book;
        internal WireBook Reviewed {get{return reading?null:book;}}
        readonly CommandHost host;
        readonly JobStatus job;
        readonly Action<JumpTarget> open;
        readonly RouteView view;
        readonly PluginCombo mode=RailView.Choice(Titles),filter=RailView.Choice("全部","待复核","资料不足","未布线","已布线","未关联三维","已勾选","本次重布","联动复核");
        readonly PluginCombo camera=RailView.Choice("三维","正视","XY","XZ","YZ");
        readonly PluginCombo layer=RailView.Choice("设备外框","淡化模型","仅看走线","两端设备","接线设备与槽");
        readonly TextBox search=RailView.Field();
        readonly DataGridView table=RailView.Table(new[]{"线号","源","目标","检查 / 状态"},75,-48,-52,125);
        readonly DataGridView detail=RailView.Table(new[]{"检查项","说明与建议"},-32,-68);
        readonly Label head=RailView.Heading(""),count=RailView.Text(""),legend=RailView.Text(""),renderer=RailView.Text(""),
            detailsTitle=RailView.Heading(""),gesture=RailView.Text("");
        readonly TextBox info=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,Margin=Padding.Empty};
        readonly PluginCheckBox context=Check("同屏其他线"),size=Check("按外径"),hidden=Check("遮挡段"),pins=Check("接线点"),prior=Check("重布前");
        readonly Button close=RailView.Small("关闭"),apply=RailView.Small("重布勾选"),export=RailView.Small("导出可见 CSV"),
            jump=RailView.Small("定位 EPLAN"),settings=RailView.Small("检查参数"),clear=RailView.Small("清空"),
            add=RailView.Small("勾选可见"),remove=RailView.Small("取消全部"),model=RailView.Small("载入模型"),
            exportDetails=RailView.Small("导出明细"),ducts=RailView.Small("线槽汇总…");
        readonly PluginTip tips=new PluginTip{AutoPopDelay=18000};
        readonly Timer tick=new Timer{Interval=90};
        readonly CheckRange range=new CheckRange();
        readonly HashSet<WireRun> samples=new HashSet<WireRun>(),reroutes=new HashSet<WireRun>();
        HashSet<WireRun> picked {get{return Mode==WireMode.Reroute?reroutes:samples;}}
        readonly Dictionary<WireRun,DataGridViewRow> cache=new Dictionary<WireRun,DataGridViewRow>();
        readonly Dictionary<WireRun,string> searchText=new Dictionary<WireRun,string>();
        readonly HashSet<WireRun> warnings=new HashSet<WireRun>(),missing=new HashSet<WireRun>();
        int warningCount,missingCount;
        List<WireRun> rows;
        readonly List<WireRun> shown=new List<WireRun>();
        Port[] available;
        long owner;
        string key="";
        bool changing,loading,hasModel,reading;
        WireMode Mode {get{return (WireMode)mode.SelectedIndex;}}
        WireRun Current {get{return table.CurrentRow==null?null:table.CurrentRow.Tag as WireRun;}}
        internal long[] Approved;
        static PluginCheckBox Check(string label){return new PluginCheckBox{Text=label,Dock=DockStyle.Fill,Margin=new Padding(2,3,1,1)};}
        static TableLayoutPanel Bar(int[] widths,params Control[] controls){
            var line=RailView.Line(widths);
            for(int i=0;i<controls.Length;i++)line.Controls.Add(controls[i],i,0);
            return line;
        }
        void ReadRows(WireMode initial){
            InvalidateRows();
            rows=book.Visible.OrderByDescending(w=>book.Before.ContainsKey(w.Id))
                .ThenBy(w=>initial==WireMode.Check?w.Routed:initial==WireMode.Reroute?!w.Available:!w.Routed)
                .ThenBy(w=>Number(w.Number)).ThenBy(w=>w.Number).ThenBy(w=>w.Id).ToList();
            view.TraceTargets(rows);
            available=rows.SelectMany(w=>new[]{w.A,w.B}).Where(p=>p!=null).Distinct().ToArray();
        }
        internal WireDialog(WireBook data,WireMode initial,Action<JumpTarget> navigate,CommandHost dispatcher=null,JobStatus state=null,
            Func<WireBook> finish=null) {
            book=data;host=dispatcher;job=state??new JobStatus();open=navigate;reading=finish!=null;
            ClientSize=new Size(1430,807);MinimumSize=new Size(1070,635);
            Padding=new Padding(10,7,10,6);ShowInTaskbar=host!=null;
            mode.SelectedIndex=(int)initial;
            view=new RouteView(book.Scene){AccessibleName="实际导线路径，点击设备、接线点或导线进行查找"};
            ReadRows(initial);
            view.RendererChanged+=(name,error)=>{
                renderer.Text=name==null?"CPU 兼容模式":"GPU  "+name;
                tips.SetToolTip(renderer,error??renderer.Text);
            };
            if(book.Scene.Enclosures.Count!=0)layer.Items.Add("柜内设备");
            if(rows.Any(w=>w.Id>0) && (initial==WireMode.Trace || initial==WireMode.Reroute))layer.SelectedIndex=4;
            table.Name="WireList";detail.Name="WireDetails";search.AccessibleName="查找线号、针脚、信号、部件、线槽或路径";
            table.Columns.Insert(0,new DataGridViewCheckBoxColumn{Width=31,MinimumWidth=26,HeaderText="",AutoSizeMode=DataGridViewAutoSizeColumnMode.None});
            table.ReadOnly=false;table.EditMode=DataGridViewEditMode.EditProgrammatically;
            foreach(DataGridViewColumn col in table.Columns)col.ReadOnly=col.Index!=0;
            var split=new PaneSplit("WireColumns",Orientation.Vertical,42,421,563);
            var right=new PaneSplit("WirePreview",Orientation.Horizontal,70,190,112);
            var list=RailView.Rows(35,35,31,-100,35,105);
            list.Controls.Add(Bar(new[]{151,117,-100},mode,filter,head),0,0);
            list.Controls.Add(Bar(new[]{42,-100,64},RailView.Text("查找"),search,clear),0,1);
            list.Controls.Add(count,0,2);list.Controls.Add(table,0,3);
            list.Controls.Add(Bar(new[]{-100,91,91},gesture,add,remove),0,4);
            list.Controls.Add(info,0,5);
            split.Panel1.Controls.Add(list);split.Panel2.Controls.Add(right);
            var preview=RailView.Rows(34,31,-100,28);
            var zoom=RailView.Small("定位");var fit=RailView.Small("全图");
            preview.Controls.Add(Bar(new[]{86,111,65,65,89,-100},camera,layer,zoom,fit,model,renderer),0,0);
            preview.Controls.Add(Bar(new[]{109,93,92,93,88,-100},context,pins,size,hidden,prior,RailView.Text("")),0,1);
            preview.Controls.Add(view,0,2);preview.Controls.Add(legend,0,3);
            right.Panel1.Controls.Add(preview);
            var detailPanel=RailView.Rows(30,-100);
            detailPanel.Controls.Add(detailsTitle,0,0);detailPanel.Controls.Add(detail,0,1);right.Panel2.Controls.Add(detailPanel);
            exportDetails.Click+=(s,e)=>Save(true);
            var hint=RailView.Text(book.ReadOnly?"只读，可查看和导出。":"查线和检查只读。仅「局部重布线」可写入。");
            ducts.Enabled=!reading && book.Ducts.Count>0;
            ducts.Click+=(s,e)=>{
                using(var dialog=new DuctDialog(book)){
                    if(dialog.ShowDialog(this)!=DialogResult.OK || dialog.Current==null)return;
                    long id=dialog.Current.Node.Id;
                    mode.SelectedIndex=(int)WireMode.Duct;owner=0;Pick(id,"");
                    FocusNode(id);
                }
            };
            var footer=Bar(new[]{-100,106,105,109,110,116,111,78},hint,ducts,settings,jump,exportDetails,export,apply,close);
            footer.Dock=DockStyle.Bottom;footer.Height=37;
            Controls.Add(split);Controls.Add(footer);
            PluginTheme.StyleButton(apply,true);
            tips.SetToolTip(settings,"为当前或已勾选的连接指定外径、弯曲半径、回路类别。仅本窗口有效。");
            tips.SetToolTip(split,"拖动调整宽度，双击恢复默认比例。");
            tips.SetToolTip(size,"按模型毫米比例绘制，过细时以 1.5 像素显示，缺失外径时显示中心线。");
            tips.SetToolTip(layer,"「接线设备与槽」只显示检查范围内接线涉及的设备与线槽，便于观察柜内走线。检查周边干涉时请切换完整模型。");
            tips.SetToolTip(view,"左拖旋转，右拖平移，滚轮缩放。点设备、线槽或端口筛选，重叠的线可连续点选。");
            tips.SetToolTip(context,"仅显示左侧筛选结果中已有实际轨迹的线。");
            tips.SetToolTip(hidden,"用虚线显示在设备或槽盖后面的导线。取消勾选时只显示可直接看见的线段。");
            tips.SetToolTip(table,"空格切换勾选，Shift 连选当前列表中的一段。双击定位。检查和重布单独勾选，切换筛选后保留隐藏项。");
            tips.SetToolTip(search,search.AccessibleName+"。Ctrl+F 聚焦。");
            hidden.Checked=true;size.Checked=initial==WireMode.Clearance;prior.Checked=book.Before.Count>0;prior.Enabled=prior.Checked;
            if(book.Review.Count>0){
                picked.UnionWith(rows.Where(w=>book.PreviousPick.Contains(w.Id) && CanPick(w)));
                filter.SelectedIndex=8;
            }else if(book.Before.Count>0)filter.SelectedIndex=7;
            GridKeys.Find(this,search,table);
            clear.Click+=(s,e)=>ResetFilter();
            search.TextChanged+=(s,e)=>{if(!changing){owner=0;key="";RefreshRows();}};
            filter.SelectedIndexChanged+=(s,e)=>{if(!changing)RefreshRows();};
            mode.SelectedIndexChanged+=(s,e)=>{
                if(changing)return;
                InvalidateRows(false);
                if(Mode==WireMode.Clearance){
                    // A neighbouring obstruction can be outside the current
                    // set of electrical endpoints and ducts.
                    if(layer.SelectedIndex>=2)layer.SelectedIndex=0;
                    size.Checked=true;
                }
                if(Mode==WireMode.Reroute)picked.RemoveWhere(w=>!CanPick(w));
                RefreshRows();
            };
            table.CurrentCellChanged+=(s,e)=>{if(!changing)ShowWire();};
            table.CellClick+=(s,e)=>{if(!changing && e.RowIndex>=0 && e.ColumnIndex==0)Toggle(e.RowIndex,(ModifierKeys&Keys.Shift)!=0);};
            table.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0 && e.ColumnIndex>0)LocateWire();};
            table.KeyDown+=(s,e)=>{
                if(Current==null)return;
                if(e.KeyCode==Keys.Space){e.SuppressKeyPress=true;Toggle(table.CurrentRow.Index,e.Shift);}
                else if(e.KeyData==Keys.Enter){e.SuppressKeyPress=true;LocateWire();}
            };
            add.Click+=(s,e)=>{foreach(var w in shown.Where(CanPick))picked.Add(w);RefreshRows();};
            remove.Click+=(s,e)=>{picked.Clear();if(filter.SelectedIndex==6)filter.SelectedIndex=0;else RefreshRows();};
            settings.Click+=(s,e)=>Edit();
            close.Click+=(s,e)=>Close();CancelButton=close;
            apply.Click+=(s,e)=>Approve();
            export.Click+=(s,e)=>Save(false);
            jump.Click+=(s,e)=>Go();
            camera.SelectedIndexChanged+=(s,e)=>view.Fit(camera.SelectedIndex);
            layer.SelectedIndexChanged+=(s,e)=>Layers();
            zoom.Click+=(s,e)=>view.Locate();fit.Click+=(s,e)=>view.Fit(camera.SelectedIndex);
            hidden.CheckedChanged+=(s,e)=>Layers();pins.CheckedChanged+=(s,e)=>Layers();
            foreach(var c in new CheckBox[]{context,size,prior})c.CheckedChanged+=(s,e)=>Plot();
            view.DevicePicked+=id=>Pick(id,"");
            view.Picked+=p=>Pick(0,p.Key);
            view.TracePicked+=w=>{
                DataGridViewRow row;
                if(cache.TryGetValue(w,out row) && row.DataGridView==table)table.CurrentCell=row.Cells[1];
            };
            detail.CurrentCellChanged+=(s,e)=>{if(!changing)Mark(false);};
            Navigation.OnActivate(detail,r=>Mark(true));
            mode.Enabled=filter.Enabled=settings.Enabled=!reading;
            model.Enabled=!reading && book.Scene.LoadModel!=null;
            model.Click+=(s,e)=>LoadModel();
            renderer.Text="设备外框";
            tick.Tick+=(s,e)=>{
                if(job.Stopping)return;
                if(reading)count.Text=PendingText();
                else if(loading)renderer.Text=job.Message+(job.Percent>=0?" "+job.Percent+"%":"");
            };
            Shown+=(s,e)=>{
                if(reading)job.Report("正在关联原理图",0);
                split.ResetSplit();right.ResetSplit();RefreshRows();Layers();
                if(reading)CompleteReview(finish,initial);
                else AutoModel(initial);
            };
        }
        string PendingText(){
            return "可见 "+shown.Count+" / "+rows.Count+"    已勾选 "+picked.Count+"    "+job.Message+
                (job.Percent>=0?"  "+job.Percent+"%":"");
        }
        void AutoModel(WireMode initial){
            if(model.Enabled && host!=null && initial!=WireMode.Check &&
                (initial!=WireMode.Reroute || book.Before.Count>0))BeginInvoke(new Action(LoadModel));
        }
        async void CompleteReview(Func<WireBook> finish,WireMode initial){
            tick.Start();
            try{
                var ready=host==null?finish():await host.Call(job,finish,Titles[(int)initial]+" 关联与检查");
                job.Check();
                ToolUi.Require(ready!=null && ready.SpaceId==book.SpaceId && ready.Path==book.Path && ready.Scene==book.Scene,
                    "布局空间已变化，请重新打开。");
                var focus=Current;
                var marks=picked.ToDictionary(w=>w.Id);
                ready.Scope=book.Scope;
                book=ready;
                ReadRows(initial);
                picked.Clear();
                foreach(var w in rows){
                    WireRun priorRow;
                    if(w.Id>0 && marks.TryGetValue(w.Id,out priorRow) && w.SameEnds(priorRow) && CanPick(w))picked.Add(w);
                }
                reading=false;
                mode.Enabled=filter.Enabled=settings.Enabled=true;
                ducts.Enabled=book.Ducts.Count>0;model.Enabled=book.Scene.LoadModel!=null;
                RefreshRows(focus==null?null:rows.FirstOrDefault(w=>w.Id==focus.Id));
                AutoModel(initial);
            }catch(OperationCanceledException){job.Stop();}
            catch(Exception err){
                if(!job.Stopping){
                    Module.Log("三维接线核对失败 "+err);
                    ToolUi.Notice(err.Message,Titles[(int)initial],this,true);
                }
                job.Stop();
            }finally{
                tick.Stop();reading=false;
                if(job.Stopping)Close();
            }
        }
        static int Number(string text){int n;return Int32.TryParse(text,out n)?n:Int32.MaxValue;}
        void FocusNode(long id){
            DataGridViewRow first=null;
            foreach(DataGridViewRow row in detail.Rows){
                var entry=row.Tag as Entry;
                if(entry==null || entry.Node==null || entry.Node.Id!=id)continue;
                if(first==null)first=row;
                if(entry.Item==entry.Node.Label){first=row;break;}
            }
            if(first!=null)detail.CurrentCell=first.Cells[0];
        }
        void Layers(){
            int mode=layer.SelectedIndex==4?5:layer.SelectedIndex==5?4:layer.SelectedIndex;
            view.Display(mode,pins.Checked,false,false,hidden.Checked);Legend();
        }
        void Pick(long id,string port){
            if(id==owner && port==key){ResetFilter();return;}
            Func<WireRun,bool> found=w=>id!=0?w.Has(id):w.A!=null && w.A.Key==port || w.B!=null && w.B.Key==port;
            if(!rows.Any(found)){legend.Text="所选对象在当前检查范围内没有关联连接。";return;}
            changing=true;
            owner=id;key=port;filter.SelectedIndex=0;
            search.Text=id!=0?"三维对象 #"+id:"连接点 "+port;
            changing=false;RefreshRows();
        }
        void ResetFilter(){
            changing=true;search.Clear();owner=0;key="";filter.SelectedIndex=0;changing=false;
            RefreshRows();search.Focus();
        }
        IEnumerable<WireFinding> Issues(WireRun w) {
            var kind=Mode;
            if(kind==WireMode.Trace)return w.Findings;
            if(kind==WireMode.Reroute)kind=WireMode.Check;
            return w.Findings.Where(f=>f.Kind==kind);
        }
        void InvalidateRows(bool dataChanged=true){
            cache.Clear();warnings.Clear();missing.Clear();
            if(dataChanged)searchText.Clear();
        }
        bool Match(WireRun w,string query){
            if(owner!=0){if(!w.Has(owner))return false;}
            else if(key!=""){if((w.A==null || w.A.Key!=key) && (w.B==null || w.B.Key!=key))return false;}
            else if(query.Length>0){
                string text;
                if(!searchText.TryGetValue(w,out text))searchText[w]=text=w.Text;
                if(text.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)return false;
            }
            switch(filter.SelectedIndex){
                case 1:return Issues(w).Any(f=>!f.Missing);
                case 2:return Issues(w).Any(f=>f.Missing);
                case 3:return w.Id>0 && !w.Routed;
                case 4:return w.Routed;
                case 5:return w.Id==0 && w.Circuit!=null;
                case 6:return picked.Contains(w);
                case 7:return book.Before.ContainsKey(w.Id);
                case 8:return book.Review.Contains(w.Id);
            }
            return true;
        }
        bool CanPick(WireRun w){return w.Id>0 && (Mode!=WireMode.Reroute || !book.ReadOnly && w.Available);}
        void Toggle(int index,bool extend) {
            if(!CanPick(shown[index]))return;
            range.Apply(index,extend,picked.Contains(shown[index]),(i,on)=>{
                var w=shown[i];
                if(!CanPick(w))return;
                if(on)picked.Add(w);else picked.Remove(w);
                cache[w].Cells[0].Value=on;
            });
            if(filter.SelectedIndex==6)RefreshRows();
            else Stats();
        }
        void Stats(){
            int n=picked.Count,hiddenCount=n==0?0:n-shown.Count(picked.Contains);
            count.Text=reading?PendingText():"可见 "+shown.Count+" / "+rows.Count+"    待复核 "+warningCount+
                "    资料不足 "+missingCount+(Mode==WireMode.Reroute?"    重布勾选 ":"    参数勾选 ")+n+
                (hiddenCount>0?"（隐藏 "+hiddenCount+"）":"");
            tips.SetToolTip(count,count.Text);
            apply.Enabled=!reading && Mode==WireMode.Reroute && !book.ReadOnly && n>0 && !loading && picked.All(w=>w.Available);
            add.Enabled=shown.Any(CanPick);remove.Enabled=n>0;export.Enabled=exportDetails.Enabled=!reading && shown.Count>0;
        }
        string Status(WireRun w,WireFinding[] issues){
            if(reading)return w.State+" · 核对中";
            if(Mode==WireMode.Reroute && !w.Available)return w.Block;
            if(Mode==WireMode.Reroute && book.Review.Contains(w.Id))return book.PreviousPick.Contains(w.Id)?"上次已勾选":"已回滚  "+book.Reverted[w.Id];
            if(Mode==WireMode.Reroute && book.Before.ContainsKey(w.Id))return w.Comparison(book.Before[w.Id]);
            if(Mode==WireMode.Trace || Mode==WireMode.Reroute)return w.State+" "+w.Length;
            var flag=issues.FirstOrDefault(f=>!f.Missing)??issues.FirstOrDefault();
            if(flag!=null)return flag.Issue;
            if(Mode==WireMode.Clearance)return WireRun.Measure(w.Diameter);
            if(Mode==WireMode.Bend)return "R "+WireRun.Measure(w.Radius);
            if(Mode==WireMode.Separation)return w.Group==""?"未分类":w.Group;
            return w.State;
        }
        void RefreshRows(WireRun focus=null){
            range.Reset();
            var priorRow=focus??Current;int at=table.FirstDisplayedScrollingRowIndex;
            changing=true;table.SuspendLayout();
            try{
                Text=ToolUi.Caption("ZBPlugins",book.Project,book.Space,Titles[(int)Mode])+(book.ReadOnly?" - 只读":"");
                head.Text=reading?"三维预览 · 核对中":book.Scope+(book.Notes.Count>0?"  受限 "+book.Notes.Count:"");
                tips.SetToolTip(head,head.Text+"\n"+String.Join("\n",book.Notes.Take(8)));
                head.ForeColor=book.Notes.Count>0?PluginTheme.Warning:PluginTheme.Ink;
                string query=search.Text.Trim();
                shown.Clear();shown.AddRange(rows.Where(w=>Match(w,query)));
                table.Rows.Clear();
                warningCount=missingCount=0;
                foreach(var w in shown){
                    DataGridViewRow row;
                    if(!cache.TryGetValue(w,out row)){
                        var issues=Issues(w).ToArray();
                        string state=Status(w,issues);
                        row=ToolUi.Row(table,w,false,w.Code,RailView.Tag(w.Start,true),RailView.Tag(w.End,true),state);
                        row.Cells[1].ToolTipText=w.Title;
                        row.Cells[2].ToolTipText=w.Start;row.Cells[3].ToolTipText=w.End;cache.Add(w,row);
                        if(issues.Any(f=>!f.Missing))warnings.Add(w);
                        if(issues.Any(f=>f.Missing))missing.Add(w);
                        row.Cells[4].ToolTipText=String.Join("\n",new[]{state}.Concat(issues.Select(f=>f.Detail)).Distinct().Take(8));
                        row.Cells[4].Style.ForeColor=warnings.Contains(w)?PluginTheme.Warning:PluginTheme.Secondary;
                    }
                    if(warnings.Contains(w))warningCount++;
                    if(missing.Contains(w))missingCount++;
                    row.Cells[0].Value=picked.Contains(w);row.Cells[0].ReadOnly=!CanPick(w);
                }
                if(shown.Count>0)table.Rows.AddRange(shown.Select(w=>cache[w]).ToArray());
                GridKeys.Restore(table,priorRow,at);
            }finally{table.ResumeLayout();changing=false;}
            Stats();ShowWire();
        }
        void Plot(){
            if(changing || available==null)return;
            var w=Current;WireRun old=null;
            if(w!=null && prior.Checked)book.Before.TryGetValue(w.Id,out old);
            view.Trace(w,old,context.Checked?shown.ToArray():new WireRun[0],size.Checked,available);
            Legend();
        }
        void Legend(){
            var w=Current;
            legend.Text=w==null?"请选择连接。":w.Points.Length<2?"没有可显示的实际轨迹，仅显示可用端点。":
                (w.Id==0?"橙色为疑似断点":"青色走线")+(prior.Checked && book.Before.ContainsKey(w.Id)?"    黄色为重布前":"")+
                (layer.SelectedIndex==2?"":(w.A!=null || w.B!=null?"    绿色端点设备":"")+
                (layer.SelectedIndex!=3 && w.Nodes.Any(n=>n.Duct && n.Parent>0)?"    紫色线槽":""))+
                (size.Checked?(w.Diameter>0?"    外径 "+WireRun.Measure(w.Diameter):"    缺外径，显示中心线"):"")+
                "    左拖旋转，右拖平移，滚轮缩放";
            tips.SetToolTip(legend,legend.Text);
        }
    }
}
