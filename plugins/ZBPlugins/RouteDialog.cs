using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZBPlugins.Mounting;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed partial class RouteDialog : PluginForm {
        // Draw the caption and track together in the same footer slot, even
        // when the host has disabled visual styles for native progress bars.
        internal sealed class PreviewProgress : Control {
            internal int Value {get;private set;}
            internal PreviewProgress() {
                DoubleBuffered=true;ResizeRedraw=true;TabStop=false;
                AccessibleRole=AccessibleRole.ProgressBar;
                Name="PreviewProgress";Dock=DockStyle.Fill;Visible=false;
                MaximumSize=new Size(392,0);
            }
            internal void Report(string stage,int percent) {
                if(Visible && Value==percent && Text==stage)return;
                Value=percent;Text=stage;AccessibleName=stage+" "+percent+"%";
                Visible=true;
                // Pumping input here could re-enter selection or Export3D.
                Refresh();
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                g.Clear(PluginTheme.Window);
                int pad=Math.Max(2,Font.Height/6),h=Math.Max(4,Font.Height/3);
                int w=ClientSize.Width-3*pad,y=(ClientSize.Height-Font.Height-2*pad-h)/2;
                if(w<=0)return;
                var box=new Rectangle(pad,y,w,Font.Height+pad);
                var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
                TextRenderer.DrawText(g,Value+"%",Font,box,PluginTheme.Accent,flags|TextFormatFlags.Right);
                box.Width=Math.Max(0,w-Font.Height*3);
                TextRenderer.DrawText(g,Text,Font,box,PluginTheme.Ink,flags|TextFormatFlags.EndEllipsis);
                using(var track=new SolidBrush(PluginTheme.Divider))
                using(var fill=new SolidBrush(PluginTheme.Accent)) {
                    g.FillRectangle(track,pad,box.Bottom+pad,w,h);
                    g.FillRectangle(fill,pad,box.Bottom+pad,w*Value/100,h);
                }
            }
        }
        static readonly string[] Columns={"状态","起点 X, Y, Z (mm)","终点 X, Y, Z (mm)","长度 (mm)"};
        static readonly string[] Planes={"YZ","XZ","XY"};
        static readonly int[] Directions={0,1,-1,2,-2,3,-3};
        readonly RouteScene scene;
        readonly Func<string[],IEnumerable<string[]>,string> export;
        internal delegate void GenerateRoutes(IList<Port> chosen,RouteOptions options,RoutePlan reviewed,Action<string,int> report);
        readonly GenerateRoutes generate;
        readonly CommandHost host;
        readonly JobStatus job;
        readonly Button close=ToolUi.Btn("关闭");
        readonly List<Control> paused=new List<Control>();
        readonly Timer poll=new Timer{Interval=60};
        bool busy,loadPending,previewPending;
        Control mountingTools;
        internal ExceptionDispatchInfo GenerationError {get;private set;}
        internal RailMode? MountingMode {get;private set;}
        readonly string space;
        string modelInfo;
        readonly bool readOnly;
        readonly RouteView view;
        readonly DataGridView ports=ToolUi.Table(new[]{"设备 / 路径","点位","出线","坐标 X, Y, Z (mm)"},true);
        readonly DataGridView links=ToolUi.Table(new[]{"线号","源连接点","目标连接点","状态"},true);
        readonly DataGridView lines=ToolUi.Table(Columns,false);
        readonly TextBox search=Field(""),exit=Field("自动"),gap=Field("3"),align=Field("5"),depth=Field("");
        readonly PluginCombo plane=Combo("自动","XY","XZ","YZ");
        readonly PluginCombo side=Combo("自动汇合","左侧","右侧","上侧","下侧");
        readonly PluginCombo direction=DirectionsBox("按连接点");
        readonly PluginCombo individual=DirectionsBox("跟随设置"),targetDirection=DirectionsBox("跟随设置");
        readonly Dictionary<string,int> overrides=new Dictionary<string,int>();
        readonly PluginCombo filter=new PluginCombo{Dock=DockStyle.Fill,Margin=new Padding(3,4,6,2)};
        readonly PluginCombo camera=Combo("三维视图","汇线平面","XY","XZ","YZ");
        readonly PluginCombo display=Combo("原模型","淡化模型","仅看路径","所选设备");
        readonly Label depthLabel=TextLabel("深度"),status=TextLabel(""),stats=TextLabel(""),detail=TextLabel(""),
            modelStatus=TextLabel("");
        readonly PreviewProgress progress=new PreviewProgress();
        readonly Label[] names={TextLabel(""),TextLabel("")},exits={TextLabel(""),TextLabel("")},hints={TextLabel(""),TextLabel("")};
        readonly Port[] active=new Port[2];
        readonly Button apply=ToolUi.Btn("生成布线路径"),save=ToolUi.Btn("导出路径 CSV"),remove=ToolUi.Btn("移除坐标");
        readonly Button byLink=Tab("按连接"),byPin=Tab("自由选点");
        readonly CheckBox batch=Toggle("批量选择"),showPins=Toggle("全部点位"),showExisting=Toggle("已有路径"),
            showTrace=Toggle("原导线"),showHidden=Toggle("显示遮挡段"),prefer=Toggle("优先按布线方向");
        readonly Timer refresh=new Timer{Interval=130};
        readonly ToolTip tips=new PluginTip{AutoPopDelay=12000};
        readonly Panel endpointBox=new Panel{Dock=DockStyle.Bottom};
        readonly FlowLayoutPanel pinButtons=ToolUi.Buttons(),linkButtons=ToolUi.Buttons();
        bool changing,showingPoint,byConnection,loading,hasModel;
        int manual;
        internal RouteOptions Options {get;private set;}
        internal RoutePlan Plan {get;private set;}
        internal IList<Port> Chosen {get;private set;}

        static Label TextLabel(string text) {
            return new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false,
                Dock=DockStyle.Fill,Margin=new Padding(3,0,2,0)};
        }
        static PluginCombo Combo(params string[] captions) {
            var combo=new PluginCombo{Dock=DockStyle.Fill,Margin=new Padding(3,4,6,2)};
            combo.Items.AddRange(captions);combo.SelectedIndex=0;return combo;
        }
        static PluginCombo DirectionsBox(string first){return Combo(first,"+X","-X","+Y","-Y","+Z","-Z");}
        static CheckBox Toggle(string text) {
            return new PluginCheckBox{Text=text,AutoSize=true,FlatStyle=FlatStyle.Flat,Margin=new Padding(9,6,7,3),
                BackColor=PluginTheme.Window,ForeColor=PluginTheme.Ink};
        }
        static TextBox Field(string value) {
            return new TextBox{Text=value,Dock=DockStyle.Fill,Margin=new Padding(3,4,6,2)};
        }
        static Button Small(string name,EventHandler onClick) {
            var b=ToolUi.Btn(name);
            b.AutoSize=true;b.AutoSizeMode=AutoSizeMode.GrowAndShrink;b.MinimumSize=new Size(60,24);b.Margin=new Padding(3,2,3,2);
            b.Click+=onClick;
            return b;
        }
        static Button Tab(string name) {
            var button=ToolUi.Btn(name);
            button.Dock=DockStyle.Left;button.MinimumSize=new Size(78,24);button.AutoSize=false;
            button.Width=86;button.FlatAppearance.BorderSize=0;
            return button;
        }
        static void Selected(Button one,Button other,bool first) {
            one.BackColor=first?PluginTheme.Divider:PluginTheme.Tabs;
            other.BackColor=!first?PluginTheme.Divider:PluginTheme.Tabs;
            one.ForeColor=first?PluginTheme.Ink:PluginTheme.Secondary;
            other.ForeColor=!first?PluginTheme.Ink:PluginTheme.Secondary;
        }
        internal RouteDialog(string project,string layout,RouteScene source,bool scoped,bool locked,
            Func<string[],IEnumerable<string[]>,string> saveCsv,GenerateRoutes create=null,CommandHost dispatcher=null,JobStatus state=null,
            bool bundle=false) {
            host=dispatcher;job=state??new JobStatus();ShowInTaskbar=host!=null;
            poll.Tick+=(s,e)=>{
                if(!job.Stopping && job.Percent>=0)ReportProgress(job.Message,job.Percent);
            };
            scene=source;export=saveCsv;space=layout;readOnly=locked;generate=create;
            Text=ToolUi.Caption(bundle?"智能线束规划":DuctlessRoutes.Title,project+"  /  "+space);
            if(readOnly)Text=ToolUi.Caption(Text,"只读");
            ClientSize=new Size(1460,800);MinimumSize=new Size(1090,605);
            Padding=new Padding(10,9,10,7);
            view=new RouteView(scene);
            view.RendererChanged+=ShowRenderer;
            var split=new PaneSplit("RouteColumns",Orientation.Vertical,36,395,630);
            split.SizeChanged+=(s,e)=>{
                int max=split.Width-split.Panel2MinSize-split.SplitterWidth;
                if(max>=split.Panel1MinSize && split.SplitterDistance>max)split.SplitterDistance=max;
            };
            split.Panel1.BackColor=split.Panel2.BackColor=PluginTheme.Window;
            split.Panel1.Padding=new Padding(3,3,8,1);split.Panel2.Padding=new Padding(8,3,3,1);
            Controls.Add(split);
            changing=true;
            SetupPoints(split.Panel1,scoped);
            GridKeys.Find(this,search,()=>byConnection?links:ports);
            if(bundle){strategy.SelectedIndex=(int)RouteGoal.Bundle;if(scene.Links.Count>0)batch.Checked=true;}
            SetupPreview(split.Panel2);
            changing=false;
            refresh.Tick+=(s,e)=>Rebuild();
            foreach(var c in new Control[]{plane,side,direction,exit,gap,align,depth})c.TextChanged+=(s,e)=>Schedule();
            prefer.CheckedChanged+=(s,e)=>Schedule();
            Shown+=(s,e)=>{
                split.ResetSplit();
                Switch(scene.Links.Count!=0 && (!scoped || scene.Links.Any(l=>l.Picked) ||
                    !scene.Ports.Any(p=>p.Key.StartsWith("S",StringComparison.Ordinal))));
                if(byConnection)links.Focus();else search.Focus();
                if(scene.LoadModel!=null)BeginInvoke(new Action(LoadOriginal));
            };
        }
        Control MountingTools() {
            var box=new TableLayoutPanel{Dock=DockStyle.Top,Height=98,Visible=false,ColumnCount=2,RowCount=3,
                Padding=new Padding(0,2,0,4),BackColor=PluginTheme.Tabs};
            box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            box.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
            box.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            box.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            var hint=TextLabel("选择工具后关闭当前预览，不生成布线路径。");
            box.Controls.Add(hint,0,0);box.SetColumnSpan(hint,2);
            int index=0;
            foreach(var mode in new RailMode?[]{RailMode.Insert,RailMode.Move,RailMode.Inspect,null}) {
                var button=Small(RailTools.Title(mode),(s,e)=>{
                    if(busy || loading || job.Stopping)return;
                    MountingMode=mode;
                    DialogResult=DialogResult.Retry;
                });
                button.Dock=DockStyle.Fill;
                box.Controls.Add(button,index%2,1+index/2);index++;
            }
            return box;
        }
        void SetupPoints(Control panel,bool scoped) {
            var bar=new Panel{Dock=DockStyle.Top,Height=31,BackColor=PluginTheme.Tabs};
            byLink.Enabled=scene.Links.Count>0;
            byLink.Click+=(s,e)=>Switch(true);
            byPin.Click+=(s,e)=>Switch(false);
            var slot=new Panel{Dock=DockStyle.Right,Width=102,Padding=new Padding(6,2,0,0)};
            batch.Dock=DockStyle.Fill;slot.Controls.Add(batch);
            var tools=mountingTools=MountingTools();
            var mount=Tab(RailTools.Group+"  ▾");
            mount.Click+=(s,e)=>{
                tools.Visible=!tools.Visible;
                mount.Text=RailTools.Group+(tools.Visible?"  ▴":"  ▾");
                mount.BackColor=tools.Visible?PluginTheme.Divider:PluginTheme.Pane;
            };
            tips.SetToolTip(mount,"在当前布局空间打开导轨安装、成组移动或接线检查工具。");
            bar.Controls.Add(mount);bar.Controls.Add(byPin);bar.Controls.Add(byLink);bar.Controls.Add(slot);
            var top=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=4,RowCount=1,Height=39,Padding=new Padding(0,4,0,3)};
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,40));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(filter,0,0);top.Controls.Add(TextLabel("查找"),1,0);top.Controls.Add(search,2,0);
            top.Controls.Add(Small("清空",(s,e)=>ClearFilter()),3,0);
            tips.SetToolTip(search,"查找线号、设备、连接点、方向或坐标。筛选保留批量勾选。");
            tips.SetToolTip(batch,"单条时点一行即可预览。批量时只生成已勾选连接的路径，逐条匹配源和目标。");
            var selection=new Panel{Height=35,Dock=DockStyle.Bottom,Padding=new Padding(0,3,0,2)};
            var check=Small("勾选可见",(s,e)=>SelectRows(true));
            var clear=Small("取消全部",(s,e)=>SelectRows(false));
            check.Dock=clear.Dock=DockStyle.Right;
            selection.Controls.Add(stats);selection.Controls.Add(check);selection.Controls.Add(clear);
            var head=new TableLayoutPanel{Dock=DockStyle.Top,Height=94,RowCount=3,ColumnCount=4,Padding=new Padding(0,3,0,0)};
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,62));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,72));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,109));
            head.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
            foreach(string col in new[]{"连接点","原方向","布线优先","本次出线"}) {
                var lbl=TextLabel(" "+col);lbl.BackColor=PluginTheme.Header;lbl.Margin=new Padding(0,0,1,0);
                head.Controls.Add(lbl);
            }
            for(int i=0;i<2;i++) {
                int index=i;
                head.RowStyles.Add(new RowStyle(SizeType.Absolute,31));
                exits[i].ForeColor=Color.FromArgb(255,127,117);hints[i].ForeColor=PluginTheme.Secondary;
                head.Controls.Add(names[i],0,i+1);head.Controls.Add(exits[i],1,i+1);head.Controls.Add(hints[i],2,i+1);
                var combo=i==0?individual:targetDirection;
                head.Controls.Add(combo,3,i+1);
                combo.SelectedIndexChanged+=(s,e)=>Override(index,combo.SelectedIndex);
                tips.SetToolTip(combo,"只改变该连接点在本次路径中的出线方向。恢复「跟随设置」可沿用原方向。");
            }
            detail.Dock=DockStyle.Fill;detail.ForeColor=PluginTheme.Secondary;
            endpointBox.Height=141;endpointBox.Controls.Add(detail);endpointBox.Controls.Add(head);
            pinButtons.FlowDirection=linkButtons.FlowDirection=FlowDirection.LeftToRight;
            var add=ToolUi.Btn("添加坐标…");add.Click+=(s,e)=>AddPoint();
            remove.Click+=(s,e)=>{
                if(ports.CurrentRow==null || !IsManual((Port)ports.CurrentRow.Tag))return;
                pointRows.Remove(ports.CurrentRow);Rebuild();
            };
            tips.SetToolTip(add,"添加一个本次路径要经过的坐标点，例如扎带固定位置。");
            pinButtons.Controls.AddRange(new Control[]{add,remove,ResetButton()});
            var manualButton=ToolUi.Btn("两端转到自由选点");
            manualButton.Click+=(s,e)=>ToManual();
            linkButtons.Controls.AddRange(new Control[]{manualButton,ResetButton()});
            panel.Controls.Add(links);panel.Controls.Add(ports);panel.Controls.Add(top);panel.Controls.Add(tools);panel.Controls.Add(bar);
            panel.Controls.Add(selection);panel.Controls.Add(endpointBox);panel.Controls.Add(pinButtons);panel.Controls.Add(linkButtons);
            SetupSelection(scoped);
        }
        Button ResetButton() {
            var b=ToolUi.Btn("恢复原方向");
            b.Click+=(s,e)=>{overrides.Clear();direction.SelectedIndex=0;prefer.Checked=true;Rebuild();};
            tips.SetToolTip(b,"清除所有单点及统一方向设置，恢复 EPLAN 连接点方向。");return b;
        }
        void SetupPreview(Control panel) {
            var bar=new Panel{Dock=DockStyle.Top,Height=31,BackColor=PluginTheme.Tabs};
            var preview=Tab("路径预览");var table=Tab("路径明细");
            var fit=Small("全图",(s,e)=>view.Fit(camera.SelectedIndex));
            var locate=Small("定位",(s,e)=>view.Locate());
            var settings=Settings();
            var more=Small("布线参数  ▾",(s,e)=>settings.Visible=!settings.Visible);
            settings.Visible=false;
            settings.VisibleChanged+=(s,e)=>more.Text=settings.Visible?"布线参数  ▴":"布线参数  ▾";
            var controls=new FlowLayoutPanel{Dock=DockStyle.Right,Width=342,WrapContents=false,Padding=new Padding(3,0,0,0)};
            camera.Dock=display.Dock=DockStyle.None;camera.Width=display.Width=93;
            controls.Controls.AddRange(new Control[]{display,camera,locate,fit});
            camera.SelectedIndexChanged+=(s,e)=>view.Fit(camera.SelectedIndex);
            if(scene.Enclosures.Count!=0)display.Items.Add("柜内设备");
            display.SelectedIndexChanged+=(s,e)=>{
                if(loading)return;
                if(!hasModel && display.SelectedIndex==1 && scene.LoadModel!=null)LoadOriginal();
                else ShowLayers();
            };
            tips.SetToolTip(locate,"放大当前连接的两端或当前点位。双击视图恢复全图。");
            more.Dock=DockStyle.Right;more.AutoSize=false;more.Width=100;
            bar.Controls.Add(table);bar.Controls.Add(preview);bar.Controls.Add(controls);bar.Controls.Add(more);
            lines.Name="Segments";lines.Columns[0].FillWeight=45;lines.Columns[3].FillWeight=52;
            var legend=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                MinimumSize=new Size(0,31),WrapContents=true};
            Legend(legend,"➜  连接点方向",Color.FromArgb(255,126,119));
            Legend(legend,"━  新增路径",RouteView.NewLine);
            Legend(legend,"━  已有覆盖",RouteView.Reused);
            showExisting.ForeColor=RouteView.ExistingLine;
            showTrace.ForeColor=RouteView.WireColor;
            showHidden.Enabled=false;
            foreach(var box in new[]{showPins,showExisting,showTrace,showHidden}) {
                box.Margin=new Padding(5,6,5,3);
                legend.Controls.Add(box);
                box.CheckedChanged+=(s,e)=>ShowLayers();
            }
            tips.SetToolTip(showPins,"实心点在前方，空心点被模型遮挡。两者均可点选。鼠标停在设备上也能查看点位。");
            tips.SetToolTip(showTrace,"用黄色虚线叠加所选连接在 EPLAN 中已有的实际导线路径。");
            tips.SetToolTip(showExisting,"绿色虚线为已有路径，绿色实线为本次已覆盖的部分。交叉时前方路径盖住后方路径。");
            tips.SetToolTip(showHidden,"用淡色短点线查看被模型挡住的路径和原导线。切换到「仅看路径」可去掉模型。");
            Action<bool> tab=first=>{
                view.Visible=controls.Visible=legend.Visible=first;lines.Visible=!first;
                Selected(preview,table,first);
            };
            preview.Click+=(s,e)=>tab(true);table.Click+=(s,e)=>tab(false);tab(true);
            // Follow explicit table navigation, including another click on
            // the same row. Filtering and picking in 3D must not move the camera.
            Action locatePoint=()=>{
                if(changing || busy || byConnection || CurrentPort==null || Plan==null)return;
                if(!view.Visible)tab(true);
                view.Locate();
            };
            ports.CellClick+=(s,e)=>{if(e.RowIndex>=0 && e.ColumnIndex>=0)locatePoint();};
            ports.KeyUp+=(s,e)=>{
                if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down || e.KeyCode==Keys.PageUp ||
                    e.KeyCode==Keys.PageDown || e.KeyCode==Keys.Home || e.KeyCode==Keys.End)locatePoint();
            };
            var work=new Panel{Dock=DockStyle.Fill,Padding=new Padding(2),BackColor=PluginTheme.Divider};
            work.Controls.Add(view);work.Controls.Add(lines);
            var buttons=ToolUi.Buttons();
            close.DialogResult=DialogResult.Cancel;close.CausesValidation=false;CancelButton=close;
            close.Click+=(s,e)=>{
                if(!busy && !loading)return;
                // FormClosing may not run until the next modal loop iteration.
                // Latch cancellation in the click itself, before any repaint.
                DialogResult=DialogResult.None;
                StopWork();
            };
            apply.Name="CreateRoutes";apply.Enabled=save.Enabled=false;
            apply.Click+=(s,e)=>Accept();
            save.Click+=(s,e)=>{
                try{ToolUi.Notice(export(Columns,Plan.Lines.Select(Cells)),"路径明细已导出",this);}
                catch(Exception err){ToolUi.Notice(err.Message,"导出失败",this,true);}
            };
            buttons.Controls.AddRange(new Control[]{close,apply,save});
            var footer=new Panel{Dock=DockStyle.Bottom,Height=43};
            buttons.Dock=DockStyle.Right;buttons.Width=365;
            modelStatus.ForeColor=PluginTheme.Muted;
            modelStatus.Text=scene.LoadModel!=null?"正在读取布局空间原模型…":"设备外框";
            if(scene.LoadModel==null){display.Items.Clear();display.Items.AddRange(new[]{"设备外框","仅看路径"});display.SelectedIndex=0;}
            footer.Controls.Add(progress);footer.Controls.Add(modelStatus);footer.Controls.Add(buttons);
            status.Dock=DockStyle.Bottom;status.Height=43;
            panel.Controls.Add(work);panel.Controls.Add(legend);panel.Controls.Add(status);panel.Controls.Add(footer);
            panel.Controls.Add(settings);panel.Controls.Add(PlanningBar());panel.Controls.Add(bar);
        }
        TableLayoutPanel Settings() {
            var settings=new TableLayoutPanel{Dock=DockStyle.Top,Height=76,ColumnCount=8,RowCount=2,Padding=new Padding(2,5,1,4)};
            for(int i=0;i<4;i++) {
                settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,73));
                settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
            }
            settings.RowStyles.Add(new RowStyle(SizeType.Absolute,32));settings.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
            var items=new Control[]{TextLabel("汇线平面"),plane,TextLabel("主干位置"),side,TextLabel("统一出线"),direction,depthLabel,depth,
                TextLabel("直出 mm"),exit,TextLabel("间隙 mm"),gap,TextLabel("对齐 mm"),align};
            for(int i=0;i<items.Length;i++)settings.Controls.Add(items[i],i%8,i/8);
            prefer.Checked=true;settings.Controls.Add(prefer,6,1);settings.SetColumnSpan(prefer,2);
            tips.SetToolTip(plane,"自动时优先按安装面。若两端无法汇合，会尝试另两个平面。");
            tips.SetToolTip(depth,"汇线平面的绝对坐标（mm），留空自动。");
            tips.SetToolTip(direction,"按实际连接点方向或本次统一方向。左下角的单点设置优先。");
            tips.SetToolTip(exit,"从连接点沿出线方向预留的直线长度。自动或留空时以 10 mm 为起点，结合设备边界和间隙调整。");
            tips.SetToolTip(gap,"路径中心线与设备外框的间隙。");
            tips.SetToolTip(align,"同向出口在此容差内向外对齐。填 0 取消对齐。");
            tips.SetToolTip(side,"左、右、上、下按汇线平面两个坐标轴的正视图确定。");
            tips.SetToolTip(prefer,"离开接线口后，优先沿部件中定义的布线方向寻找路径。");
            exit.Enter+=(s,e)=>exit.SelectAll();
            return settings;
        }
        static void Legend(FlowLayoutPanel bar,string text,Color color) {
            bar.Controls.Add(new Label{Text=text,AutoSize=true,ForeColor=color,Margin=new Padding(5,7,6,0)});
        }
        void ShowLayers() {
            int mode=display.Items.Count==2 && display.SelectedIndex==1?2:display.SelectedIndex;
            showHidden.Enabled=hasModel && mode!=2;
            view.Display(mode,showPins.Checked,showExisting.Checked,showTrace.Checked,showHidden.Checked);
        }
        void ShowRenderer(string adapter,string reason) {
            string label=adapter==null?"CPU 兼容模式":"GPU  "+adapter.Replace("NVIDIA GeForce ","").Replace(" Laptop GPU"," Laptop");
            string detail=adapter==null?"CPU 兼容模式    "+reason:"Direct3D 11    "+adapter;
            modelStatus.Text=label+"    左拖旋转    右拖平移    滚轮缩放";
            tips.SetToolTip(modelStatus,detail+"\n"+modelInfo+"\n点选设备或接线口，双击恢复全图。");
            Module.Log("无槽布线路径 预览 "+detail+"    "+modelInfo);
        }
        void ReportProgress(string stage,int percent) {
            // Native progress callbacks and the planner publish values only.
            // A single UI timer coalesces them, keeping Close ahead of repaints.
            if(InvokeRequired){job.Report(stage,percent);return;}
            if(IsDisposed || Disposing)return;
            modelStatus.Visible=false;progress.Report(stage,percent);
        }
        void PauseInput(Control parent) {
            foreach(Control c in parent.Controls) {
                if(c==close || !c.Enabled)continue;
                if(c is ButtonBase || c is ComboBox || c is TextBoxBase || c is DataGridView || c==view) {
                    paused.Add(c);c.Enabled=false;
                }else PauseInput(c);
            }
        }
        void BeginWork() {
            busy=true;refresh.Stop();
            job.Report("");poll.Start();
            PauseInput(this);
        }
        void EndWork() {
            poll.Stop();
            foreach(var c in paused)c.Enabled=true;
            paused.Clear();
            busy=false;EndProgress();
            if(job.Stopping)DialogResult=DialogResult.Cancel;
            else if(loadPending){loadPending=false;BeginInvoke(new Action(LoadOriginal));}
        }
        void StopWork() {
            job.Stop();refresh.Stop();poll.Stop();
            close.Text="正在停止";close.Enabled=false;
            ReportProgress("正在停止，等待当前操作安全结束…",progress.Value);
        }
        protected override void OnFormClosing(FormClosingEventArgs e) {
            if(busy || loading){e.Cancel=true;StopWork();}
            else {refresh.Stop();poll.Stop();}
            base.OnFormClosing(e);
        }
        void EndProgress() {
            progress.Visible=false;modelStatus.Visible=true;
        }
        async void LoadOriginal() {
            if(IsDisposed || Disposing || loading || job.Stopping || scene.LoadModel==null)return;
            if(busy){loadPending=true;return;}
            // The initial preview needs only the geometry snapshot. Exporting
            // the original model must not lock the grid, search or camera.
            loading=true;display.Enabled=apply.Enabled=compare.Enabled=mountingTools.Enabled=false;
            job.Report("");poll.Start();
            try {
                ReportProgress("正在导出原模型",0);Update();
                // Export3D must run on EPLAN's calling thread. A form owns
                // exactly one detached snapshot, shared by all previews.
                var model=host==null?scene.LoadModel(ReportProgress):
                    await host.Call(job,()=>scene.LoadModel(ReportProgress),"无槽布线路径 载入模型");
                job.Check();
                if(model==null || model.Meshes.Count==0)throw new InvalidOperationException("原模型没有可显示的几何数据。");
                modelInfo="当前布局空间原模型    "+model.Objects+" 个实体    "+model.TriangleCount+" 个三角面";
                ReportProgress("正在绘制原模型",95);
                modelStatus.Text="原模型已载入";
                tips.SetToolTip(modelStatus,modelInfo);
                view.SetModel(model);hasModel=true;modelStatus.ForeColor=PluginTheme.Muted;
                display.Items[0]="原模型";display.Items[1]="淡化模型";display.SelectedIndex=0;
                if(display.Items.Count==3) {
                    display.Items.Add("所选设备");
                    if(scene.Enclosures.Count!=0)display.Items.Add("柜内设备");
                }
                ShowLayers();view.Update();
                ReportProgress("原模型已载入",100);
            }catch(OperationCanceledException) {
                job.Stop();
            }catch(Exception e) {
                if(job.Stopping)return;
                if(hasModel){view.SetModel(null);hasModel=false;}
                display.Items[0]="设备外框";display.Items[1]="重试原模型";display.SelectedIndex=0;
                while(display.Items.Count>3)display.Items.RemoveAt(display.Items.Count-1);
                modelStatus.Text="原模型未载入，当前显示外框。可在视图列表重试。";
                modelStatus.ForeColor=PluginTheme.Warning;
                tips.SetToolTip(modelStatus,e.Message);
                Module.Log("无槽布线路径 原模型读取失败 "+e.Message);
                ShowLayers();
            }finally{
                loading=false;poll.Stop();EndProgress();display.Enabled=mountingTools.Enabled=true;
                if(job.Stopping)DialogResult=DialogResult.Cancel;
                else if(previewPending)Rebuild();
                else if(!refresh.Enabled){
                    apply.Enabled=!readOnly && generate!=null && Plan!=null && Plan.CanCreate;
                    compare.Enabled=Options!=null && Chosen!=null && Chosen.Count>=2;
                }
            }
        }
        static double Read(string text,string label) {
            double value;
            if(!Double.TryParse(text.Trim().Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out value) || Math.Abs(value)>10000000)
                throw new ArgumentException("请检查"+label+"。使用毫米数值，不要带单位。");
            return XYZ.Mm(value);
        }
        void Schedule() {
            if(changing || busy || job.Stopping)return;
            apply.Enabled=save.Enabled=false;
            refresh.Stop();refresh.Start();
        }
        static string[] Cells(Run3D l) {
            return new[]{l.Existing?"已有覆盖":"新增",l.A.ToString(),l.B.ToString(),XYZ.Number(l.Length)};
        }
        RouteOptions SettingsForPreview() {
            bool auto=String.IsNullOrWhiteSpace(exit.Text) || exit.Text.Trim()=="自动";
            var o=new RouteOptions{Normal=plane.SelectedIndex==0?-1:3-plane.SelectedIndex,
                Forced=Directions[direction.SelectedIndex],Side=side.SelectedIndex,AutoExit=auto,
                Clearance=Read(gap.Text,"避让间隙"),Alignment=Read(align.Text,"并排容差"),UsePreference=prefer.Checked,
                Depth=String.IsNullOrWhiteSpace(depth.Text)?(double?)null:Read(depth.Text,"深度")};
            o.Exit=auto?Math.Max(10,o.Clearance):Read(exit.Text,"出线距离");
            o.Goal=(RouteGoal)strategy.SelectedIndex;o.Pitch=pitch;
            foreach(var entry in overrides)o.Individual.Add(entry.Key,entry.Value);
            return o;
        }
        RoutePlan CalculatePreview() {
            // Keep quick row changes free of flashes. The final merge and
            // obstacle checks still run after the last connection or branch.
            int start=Environment.TickCount,last=-1;
            return RoutePlanner.Build(scene,Chosen,Options,(done,total)=>{
                job.Check();
                if(loading || unchecked(Environment.TickCount-start)<120)return;
                if(done==total){ReportProgress("正在合并并校验路径",99);return;}
                int percent=done*100/total;
                if(last==percent)return;
                last=percent;
                string stage=byConnection?"正在计算连接路径":"正在汇合路径分支";
                ReportProgress(stage+"    "+done+" / "+total,percent);
            });
        }
        async void Rebuild() {await RefreshPreview();}
        async Task RefreshPreview() {
            if(changing || busy || job.Stopping)return;
            refresh.Stop();apply.Enabled=save.Enabled=false;
            previewPending=false;
            var selected=SelectedLinks();
            Chosen=byConnection?selected.SelectMany(l=>new[]{l.From,l.To}).Distinct().ToArray():
                pointRows.Where(Checked).Select(r=>(Port)r.Tag).ToArray();
            Options=null;
            try {
                Options=SettingsForPreview();
                Options.Connections.AddRange(selected);
                bool background=host!=null && (selected.Length>1 || Chosen.Count>8);
                if(background && loading){
                    // Coalesce edits while the native exporter owns the command
                    // thread. Never leave an old plan attached to a new selection.
                    previewPending=true;
                    Plan=new RoutePlan{Normal=RoutePlanner.Plane(Chosen),Error="模型载入后将按当前选择计算路径。"};
                    lines.Rows.Clear();UpdateRows();FilterRows();UpdateView();
                    status.Text=Plan.Error;metrics.Text="";view.Bundle(null);
                    return;
                }
                if(background)BeginWork();
                try {
                    Plan=background?await Task.Run((Func<RoutePlan>)CalculatePreview):CalculatePreview();
                    job.Check();
                    if(!loading && progress.Visible)ReportProgress("路径计算完成",100);
                }finally{
                    if(background)EndWork();
                    else if(!loading && progress.Visible)EndProgress();
                }
                if(byConnection && selected.Length==0)Plan.Error=batch.Checked?"请勾选要生成路径的连接。":"没有匹配的连接，请调整筛选条件。";
            }catch(OperationCanceledException){return;}
            catch(Exception e){Plan=new RoutePlan{Normal=RoutePlanner.Plane(Chosen),Error=e.Message};}
            depthLabel.Text="深度 "+"XYZ"[Plan.Normal];
            UpdateRows();FilterRows();UpdateView();
            ShowBundle();
            if(byConnection && !batch.Checked && !selected.SequenceEqual(SelectedLinks())) {
                // A resolved conflict can disappear under the conflict
                // filter. Never enable a write against the previous row.
                Schedule();
                return;
            }
            lines.Rows.Clear();
            if(Plan.Lines.Count!=0) {
                var rows=Plan.Lines.Select(line=>{
                    var row=(DataGridViewRow)lines.RowTemplate.Clone();
                    row.CreateCells(lines,Cells(line));return row;
                });
                lines.Rows.AddRange(rows.ToArray());
            }
            lines.ClearSelection();
            save.Enabled=Plan.Lines.Count!=0 && Plan.Error==null && Plan.Issues.Count==0;
            apply.Enabled=!loading && !readOnly && generate!=null && Plan.CanCreate;
            status.ForeColor=Plan.Issues.Count==0 && (Plan.Error==null || Chosen.Count<2)?PluginTheme.Ink:PluginTheme.Warning;
            string where=Plan.Detour || (Plan.Paths.Count==1 && Plan.MultipleLevels)?"三维绕行":
                Plan.MultipleLevels?"逐条汇线":Planes[Plan.Normal]+" 平面    "+"XYZ"[Plan.Normal]+" = "+XYZ.Number(Plan.Depth)+" mm";
            status.Text=Plan.Error??(Plan.Issues.Count!=0?Plan.Issues.Count+" 个点无法接入。选择「有冲突」查看并调整。":
                (byConnection?selected.Length+" 条连接    ":Chosen.Count+" 个点    ")+where+"    已有覆盖 "+Plan.Lines.Count(q=>q.Existing)+" 段    "+
                (Plan.CanCreate?"新增 "+Plan.Additions.Count()+" 段，合计 "+XYZ.Number(Plan.Additions.Sum(l=>l.Length))+" mm":"路径已完整覆盖。"));
            status.Text+="\r\n"+(readOnly?"当前工程或布局空间只读，可预览和导出。":"仅新增路径，保留导线和线长。")+
                "按设备外框避让，请复核实际净距和弯曲半径。";
            tips.SetToolTip(status,status.Text);
        }
        async void Accept() {
            if(busy || loading || job.Stopping)return;
            (byConnection?links:ports).EndEdit();await RefreshPreview();
            if(busy || loading || job.Stopping || !apply.Enabled)return;
            int hidden=byConnection && !batch.Checked?0:(byConnection?linkRows:pointRows).Count(r=>Checked(r) && r.DataGridView==null);
            string what=Chosen.Count+" 个出线点";
            if(byConnection)what=Options.Connections.Count==1?"连接 "+Options.Connections[0].Number+"    "+
                Options.Connections[0].From.Terminal+" → "+Options.Connections[0].To.Terminal:Options.Connections.Count+" 条连接";
            if(!ToolUi.Confirm(space+"    "+what+(hidden>0?"（含隐藏 "+hidden+" 个）":"")+
                "\r\n"+strategy.Text+"    新增 "+Plan.Additions.Count()+" 段布线路径，共 "+XYZ.Number(Plan.Additions.Sum(l=>l.Length))+
                " mm。保留现有路径、导线和线长。\r\n确认生成？",DuctlessRoutes.Title))return;
            // Keep the footer visible until the existing EPLAN transaction
            // finishes. Return failures to the command's error handler.
            BeginWork();
            try {
                ReportProgress("正在复核布局空间",0);Update();
                if(host==null)generate(Chosen,Options,Plan,ReportProgress);
                else await host.Call(()=>{
                    job.Check();generate(Chosen,Options,Plan,ReportProgress);return true;
                });
                ReportProgress("布线路径已生成",100);
            }catch(OperationCanceledException) {
                job.Stop();return;
            }catch(Exception e) {
                GenerationError=ExceptionDispatchInfo.Capture(e);
                DialogResult=DialogResult.Abort;return;
            }finally{EndWork();}
            DialogResult=DialogResult.OK;
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if((busy || loading) && (keyData==Keys.Escape || keyData==(Keys.Alt|Keys.F4))){StopWork();return true;}
            if(keyData==(Keys.Control|Keys.F)){search.Focus();search.SelectAll();return true;}
            if(keyData==Keys.Escape && search.TextLength>0){ClearFilter();return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void Dispose(bool disposing) {
            if(disposing){poll.Dispose();refresh.Dispose();tips.Dispose();}
            base.Dispose(disposing);
        }
    }
}
