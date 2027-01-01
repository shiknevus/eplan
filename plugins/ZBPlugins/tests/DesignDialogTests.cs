using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ZBPlugins;
using ZBPlugins.Electrical;
using ZBPlugins.Mounting;
using ZBPlugins.Wiring;

internal static partial class RouteDialogTests {
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window,int message,IntPtr key,IntPtr position);
    static void MouseAt(Control target,int message,int x,int y,int button){
        SendMessage(target.Handle,message,(IntPtr)button,(IntPtr)((y<<16)|(x&65535)));
    }
    static void Drag(PaneSplit split,int amount){
        var rect=split.SplitterRectangle;
        int x=rect.Left+rect.Width/2,y=rect.Top+rect.Height/2;
        bool vertical=split.Orientation==Orientation.Vertical;
        int before=split.SplitterDistance;
        MouseAt(split,0x200,x,y,0);
        MouseAt(split,0x201,x,y,1);
        for(int d=1;d<=4;d++)MouseAt(split,0x200,x+(vertical?amount*d/4:0),y+(vertical?0:amount*d/4),1);
        MouseAt(split,0x202,x+(vertical?amount:0),y+(vertical?0:amount),0);
        Application.DoEvents();
        Check(Math.Abs(split.SplitterDistance-before-amount)<=3,split.Name+" drag "+before+" -> "+split.SplitterDistance);
        rect=split.SplitterRectangle;
        x=rect.Left+rect.Width/2;y=rect.Top+rect.Height/2;
        MouseAt(split,0x203,x,y,1);MouseAt(split,0x202,x,y,0);Application.DoEvents();
        Check(Math.Abs(split.SplitterDistance-before)<=2,split.Name+" double click reset "+before+" != "+split.SplitterDistance);
    }
    static bool KeyOn(Form form,Keys keys){
        var args=new object[]{Message.Create(form.Handle,0x100,(IntPtr)(int)keys,IntPtr.Zero),keys};
        return (bool)form.GetType().GetMethod("ProcessCmdKey",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(form,args);
    }
    static void ExtendCheck(DataGridView list,int row){
        list.CurrentCell=list.Rows[row].Cells[1];
        var key=new KeyEventArgs(Keys.Shift|Keys.Space);
        typeof(DataGridView).GetMethod("OnKeyDown",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(list,new object[]{key});
        Check(key.SuppressKeyPress,"handled Shift + space in grid");
    }
    static void Snapshot(string id,Form form){
        string folder=Environment.GetEnvironmentVariable("ZB_TEST_IMAGES");
        if(String.IsNullOrEmpty(folder))return;
        Directory.CreateDirectory(folder);
        form.Refresh();Application.DoEvents();
        using(var bitmap=new Bitmap(form.Width,form.Height)){
            form.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));
            bitmap.Save(Path.Combine(folder,id+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static void CheckGrip(){
        var book=new RailBook{Project="示例",Space="A1"};
        var rail=new RailLine{Id=385,Origin="0,0,0",End="2300,0,0",Name="导轨 [385]",Direction="向右",Length=2300};
        book.Rails.Add(rail);
        for(int i=0;i<419;i++){
            var p=new RailPart{ObjectId=100+i,Key="X"+i,Name="=测试+A1-X3:"+(14+i),Number="PXC.3209510",
                Source=385,Width=4.15,Description="直插式接线端子",Left=69.2+i*5,Members=new long[]{100+i}};
            book.Parts.Add(p);
            rail.Obstacles.Add(new RailBlock{Key=p.Key,Name=p.Name,Left=p.Left,Right=p.Right});
        }
        book.Wires.Add(new RailWire{Number="W01",A=new WireEnd{Device=100,Label=book.Parts[0].Label,Pin="1",Position="71,10,0"},
            B=new WireEnd{Device=900,Label="=测试+A1-XT2:7",Pin="7",Position="40,48,0"},Length="0.1 m",Id=401});
        using(var f=new RailDialog(book,RailMode.Inspect)){
            f.Show();Pump();
            var list=Field<DataGridView>(f,"list");
            var bar=list.Controls.OfType<VScrollBar>().Single();
            var split=All(f).OfType<PaneSplit>().Single(x=>x.Name=="RailColumns");
            var other=All(f).OfType<PaneSplit>().Single(x=>x.Name=="RailTables");
            Check(list.Rows.Count==419 && bar.Visible && bar.Width>=12 && list.Columns[3].Width>=56,"419 rows with native scrollbar and width column");
            Check(bar.PointToScreen(new Point(bar.Width-1,1)).X<split.PointToScreen(split.SplitterRectangle.Location).X,"scroll bar and divider hit areas do not overlap");
            Snapshot("Rail419",f);
            Drag(split,85);Drag(other,65);
            // Feed a thumb-track notification to the same WinForms scrollbar
            // used by the grid. Do not move the system cursor or send input
            // to any other application.
            int travel=(bar.Maximum-bar.LargeChange+1)/2;
            var ev=new ScrollEventArgs(ScrollEventType.ThumbTrack,bar.Value,travel,ScrollOrientation.VerticalScroll);
            typeof(ScrollBar).GetMethod("OnScroll",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(bar,new object[]{ev});
            bar.Value=ev.NewValue;Application.DoEvents();
            Check(list.FirstDisplayedScrollingRowIndex>100 && split.SplitterDistance>0,"native thumb tracking updates the rows "+list.FirstDisplayedScrollingRowIndex);
            int first=list.FirstDisplayedScrollingRowIndex;
            list.CurrentCell=list.Rows[first+2].Cells[1];
            ClickCell(list,1,first+2,true);
            Check(list.FirstDisplayedScrollingRowIndex==first && f.Preview.Items.Count==1,"scroll stable on selection");
            var field=Field<TextBox>(f,"find");
            CheckInline(field,"清空");
            Check(KeyOn(f,Keys.Control|Keys.F) && field.Focused,"keyboard search");
            field.Text="X3:14";
            Check(Field<Label>(f,"count").Text.Contains("隐藏"),"hidden check made explicit");
            Check(KeyOn(f,Keys.Escape) && field.Text=="" && f.Visible && list.RowCount==419,"Esc clears filter before closing");
            Btn(f,"取消全部").PerformClick();
            ClickCell(list,0,0);
            Check(f.Preview.Items.Count==1 && f.Preview.Wires.Count==1,"proposal and wire update");
            ExtendCheck(list,30);
            Check(f.Preview.Items.Count==31 && f.Preview.Request.Keys.Last()=="X30","batch selection in visible order");
            var preview=Field<DataGridView>(f,"changes");
            preview.CurrentCell=preview.Rows[21].Cells[0];
            ClickCell(list,0,45);
            Check(preview.CurrentRow.Index==21,"keep review position when adding a part");
            field.Text="X3:14";ClickCell(preview,1,21,true);
            Check(list.CurrentRow.Tag==book.Parts[21] && field.Text=="","preview locates a part hidden by the filter");
            ClickCell(list,0,30);ExtendCheck(list,1);
            Check(f.Preview.Items.Count==2 && f.Preview.Request.Keys.SequenceEqual(new[]{"X0","X45"}),"reverse deselection preserves outside rows");
            field.Text="X3:14";ExtendCheck(list,1);
            Check(f.Preview.Items.Count==3,"range anchor reset when filtering");
            field.Clear();Btn(f,"取消全部").PerformClick();ClickCell(list,0,0);
            f.Size=f.MinimumSize;Pump();
            Check(list.Height>100 && list.Columns[3].Width>=56 && Btn(f,"关闭").Visible,"compact layout remains usable");
            Snapshot("RailSmall",f);f.Close();
        }
        using(var f=new RailDialog(book,RailMode.Move)){
            f.Show();Pump();
            var list=Field<DataGridView>(f,"list");ClickCell(list,0,0);
            Check(Btn(f,"推荐位置…").Enabled,"recommendation available before specifying origin");
            var results=RailRecommend.Search(book,f.Preview.Request);
            Check(results.Length>0 && results[0].Plan.Ready,"recommendation result");
            using(var choice=new RailSuggestDialog(book,results)){
                choice.Show();Pump();Snapshot("RailRecommend",choice);
                Check(choice.Selected!=null && choice.Selected.Plan.SameAs(results[0].Plan),"best candidate is initially selected");
                choice.Close();
            }
            Snapshot("RailMove",f);f.Close();
        }
    }
    static WireBook WireFixture(){
        var b=new WireBook{Project="示例",Space="A1",Scope="整个布局空间"};
        var tube=new WireNode{Id=180,Parent=77,Duct=true,Name="=P+A1-WD1",A=new XYZ(0,30,0),B=new XYZ(150,30,0),Area=30};
        b.Nodes.Add(tube.Id,tube);
        for(int i=0;i<3;i++){
            int y=i*35;
            var a=new Body(10+i,"=P+A1-X"+i,new XYZ(-36,y-8,-5),new XYZ(0,y+8,5));
            var z=new Body(20+i,"=P+A1-Q"+i,new XYZ(150,y-8,-5),new XYZ(188,y+8,5));
            var from=new Port{Key=a.Id+"/0",Owner=a,Name=a.Label,Pin="1",Point=new XYZ(0,y,0),Direction=1,Normal=2};
            var to=new Port{Key=z.Id+"/0",Owner=z,Name=z.Label,Pin="2",Point=new XYZ(150,y,0),Direction=-1,Normal=2};
            b.Scene.Bodies.AddRange(new[]{a,z});b.Scene.Ports.AddRange(new[]{from,to});
            var w=new WireRun{Id=101+i,Number="W0"+(i+1),Source=a.Id,Destination=z.Id,Complete=true,Selected=true,
                A=from,B=to,Start=from.Label,End=to.Label,Signal="PLC"+i,Group=i==0?"动力":"控制",ManualGroup=true,
                Diameter=i==2?0:4,Radius=12,Length="0.22 m",Routed=true,Routing="RoutingWithNetwork",Locked=i==2?"受保护":"",
                Points=new[]{from.Point,new XYZ(15,y,0),new XYZ(15,30,0),new XYZ(135,30,0),new XYZ(135,y,0),to.Point}};
            w.Link=new RouteLink{From=from,To=to,Number=w.Number,Key=w.Id.ToString(),Trace=w.Points,Picked=i<2};
            w.Nodes.Add(tube);w.Places.Add(new JumpTarget("X"+i,"a","测试","1","测试"));
            b.Scene.Links.Add(w.Link);b.Rows.Add(w);
        }
        WirePreflight.Run(b);b.Analyse();return b;
    }
    static void CheckWirePreview(bool cancel){
        var book=WireFixture();var preview=book.Preview();
        int owner=Environment.CurrentManagedThreadId;
        var job=new JobStatus();
        bool seen=false,ready=false,onOwner=false,stop=false;
        Exception error=null;
        using(var proceed=new System.Threading.ManualResetEvent(false)){
            Func<WireBook> finish=()=>{
                onOwner=Environment.CurrentManagedThreadId==owner;
                job.Report("正在关联原理图",41);
                if(!proceed.WaitOne(6000))throw new TimeoutException();
                stop=job.Stopping;CommandHost.Checkpoint();return book;
            };
            CommandHost.Show(host=>{
                using(var timer=new Timer{Interval=50})
                using(var f=new WireDialog(preview,WireMode.Reroute,null,host,job,finish)){
                    var list=Field<DataGridView>(f,"table");var search=Field<TextBox>(f,"search");
                    int ticks=0;
                    timer.Tick+=(s,e)=>{
                        try{
                            if(++ticks>110)throw new TimeoutException("staged wire review");
                            if(!seen && job.Percent==41){
                                seen=true;
                                Check(f.Reviewed==null && list.Enabled && list.RowCount==3 && search.Enabled,"can interact while reading 2D");
                                search.Text="W02";ClickCell(list,0,0);
                                Check(list.RowCount==1 && list.CurrentRow.Tag==preview.Rows[1] &&
                                    Object.Equals(list.CurrentRow.Cells[0].Value,true),"search and select during 2D scan");
                                Check(!Btn(f,"重布勾选").Enabled && !Btn(f,"导出明细").Enabled &&
                                    !Btn(f,"导出可见 CSV").Enabled && !Btn(f,"检查参数").Enabled,"no write, edit or export from a preview");
                                if(cancel){timer.Stop();f.Close();}
                                proceed.Set();return;
                            }
                            if(seen && f.Reviewed!=null){
                                ready=true;
                                Check(f.Reviewed==book && list.RowCount==1 && list.CurrentRow.Tag==book.Rows[1] &&
                                    Object.Equals(list.CurrentRow.Cells[0].Value,true),"current wire and check survive snapshot replacement");
                                Check(Btn(f,"重布勾选").Enabled && Btn(f,"导出明细").Enabled,"complete review enables actions");
                                timer.Stop();f.Close();
                            }
                        }catch(Exception ex){error=ex;timer.Stop();f.Close();proceed.Set();}
                    };
                    f.Shown+=(s,e)=>timer.Start();
                    return f.ShowDialog();
                }
            });
        }
        if(error!=null)throw error;
        Check(seen && onOwner && cancel==stop && ready!=cancel,"safe close or finish during staged wire review");
    }
    static void CheckRouteWhileLoading(){
        var data=WireFixture();
        var scene=data.Scene;var job=new JobStatus();
        foreach(var l in scene.Links)l.Picked=false;
        bool selected=false,finished=false;
        Exception error=null;
        using(var signal=new System.Threading.ManualResetEvent(false)){
            scene.LoadModel=report=>{
                report("准备模型",37);
                if(!signal.WaitOne(7000))throw new TimeoutException("no input during model export");
                return new RouteModel{Meshes={new ModelMesh{Points=new ModelVertex[0],Triangles=new int[0]}}};
            };
            CommandHost.Show(host=>{
                using(var timer=new Timer{Interval=50})
                using(var f=new RouteDialog("测试","三维模型",scene,false,false,(headers,rows)=>"",(a,b,c,d)=>{},host,job)){
                    var grid=Field<DataGridView>(f,"links");
                    var search=Field<TextBox>(f,"search");
                    int ticks=0;
                    timer.Tick+=(s,e)=>{
                        try{
                            if(++ticks>130)throw new TimeoutException("route loading");
                            if(!selected && job.Percent==37){
                                Check(Field<List<DataGridViewRow>>(f,"pointRows").Count==0,"free point rows not built in link mode");
                                Check(grid.Enabled && search.Enabled && !Field<Button>(f,"apply").Enabled,"interactive fast route preview");
                                search.Text="W02";
                                Check(grid.RowCount==1 && f.Options.Connections.Single().Number=="W02","filter previews the matching link during export");
                                search.Clear();
                                Field<CheckBox>(f,"batch").Checked=true;
                                grid.Rows[0].Cells[0].Value=true;grid.Rows[1].Cells[0].Value=true;
                                selected=true;
                            }else if(selected && Field<bool>(f,"previewPending")){
                                Check(!Field<Button>(f,"save").Enabled && !Field<Button>(f,"apply").Enabled,"pending batch never exports a stale result");
                                signal.Set();
                            }else if(selected && !Field<bool>(f,"loading") && !Field<bool>(f,"busy")){
                                Check(f.Options.Connections.Count==2 && !Field<bool>(f,"previewPending"),"last batch selection recalculated when model completes");
                                finished=true;timer.Stop();f.Close();
                            }
                        }catch(Exception ex){error=ex;timer.Stop();signal.Set();f.Close();}
                    };
                    f.Shown+=(s,e)=>timer.Start();
                    return f.ShowDialog();
                }
            });
        }
        if(error!=null)throw error;
        Check(finished,"route model loading completes after input");
    }
    static void CheckWireDialog(){
        CheckWirePreview(false);CheckWirePreview(true);
        CheckRouteWhileLoading();
        var b=WireFixture();JumpTarget chosen=null;
        var duct=new Body(77,"WD1",new XYZ(4,20,-6),new XYZ(146,40,6));
        b.Scene.Bodies.Add(duct);
        using(var f=new WireDialog(b,WireMode.Trace,t=>chosen=t)){
            f.Show();Pump();CheckFonts(f);
            var list=Field<DataGridView>(f,"table");var details=Field<DataGridView>(f,"detail");
            var view=Field<RouteView>(f,"view");var search=Field<TextBox>(f,"search");
            var mode=Field<PluginCombo>(f,"mode");var filter=Field<PluginCombo>(f,"filter");
            CheckInline(search,"清空");
            CheckInline(Field<PluginCombo>(f,"camera"),"定位","全图","载入模型");
            Check(Field<PluginCombo>(f,"layer").Text=="接线设备与槽" && Field<int>(view,"display")==5,"trace defaults to connected equipment inside cabinet");
            Check(list.RowCount==3 && details.RowCount>3 && !Btn(f,"重布勾选").Enabled,"trace read-only initially");
            Field<PluginCheckBox>(f,"context").Checked=true;Field<PluginCheckBox>(f,"size").Checked=true;
            ReadPreview(view);
            Check(view.PickBox(Point.Round(Field<RouteCamera>(view,"camera").Map(duct.Center)))==77,"duct in oblique box view before model is available");
            view.Fit(2);ReadPreview(view);
            var cam=Field<RouteCamera>(view,"camera");
            Check(view.PickBox(Point.Round(cam.Map(b.Rows[0].A.Owner.Center)))==10 &&
                view.PickBox(Point.Round(cam.Map(new XYZ(70,4,0))))==0,"orthographic device and empty space");
            var point=Point.Round(Field<RouteCamera>(view,"camera").Map(new XYZ(75,30,0)));
            Check(view.HitTraces(point).Length==3,"all overlapping polylines pickable");
            var mouse=typeof(RouteView).GetMethod("SelectTrace",BindingFlags.NonPublic|BindingFlags.Instance);
            mouse.Invoke(view,new object[]{point});
            Check(list.CurrentRow.Tag==b.Rows[1],"click cycles wire");
            Check(Field<Label>(f,"legend").Text.Contains("紫色线槽"),"route highlights duct");
            Snapshot("WireTrace",f);
            var clicked=typeof(RouteView).GetMethod("OnMouseUp",BindingFlags.NonPublic|BindingFlags.Instance);
            var pt=Point.Round(cam.Map(b.Rows[0].A.Owner.Center));
            clicked.Invoke(view,new object[]{new MouseEventArgs(MouseButtons.Left,1,pt.X,pt.Y,0)});
            Check(list.Rows.Count==1 && list.CurrentRow.Tag==b.Rows[0],"pick device without loading mesh");
            clicked.Invoke(view,new object[]{new MouseEventArgs(MouseButtons.Left,1,pt.X,pt.Y,0)});
            Check(list.Rows.Count==3 && search.Text=="","second click clears object filter");
            Modal(Btn(f,"线槽汇总…"),"线槽与路径段汇总",dlg=>{
                var data=Field<DataGridView>(dlg,"rows");
                var field=Field<TextBox>(dlg,"search");
                CheckInline(field,"清空");
                Check(data.RowCount==1 && data.Rows[0].Cells[2].Value.ToString()=="3","all duct members");
                field.Text="XX404";
                Check(data.RowCount==0 && !Btn(dlg,"查看途经连接").Enabled,"empty duct search");
                field.Text="W01";
                Check(data.RowCount==1 && Btn(dlg,"查看途经连接").Enabled,"duct selection by wire");
                Snapshot("DuctSummary",dlg);Btn(dlg,"查看途经连接").PerformClick();
            });
            Check(mode.SelectedIndex==(int)WireMode.Duct && list.RowCount==3 && search.Text.Contains("180"),"duct opens filtered connections");
            var sample=(WireRun)list.CurrentRow.Tag;var originalOD=sample.Diameter;var originalCategory=sample.Group;
            Modal(Btn(f,"检查参数"),"检查参数",dlg=>{
                var grid=dlg.Controls.OfType<TableLayoutPanel>().First(p=>p.RowCount>9);
                grid.GetControlFromPosition(1,5).Text="5.6";
                grid.GetControlFromPosition(1,6).Text="28";
                ((ComboBox)grid.GetControlFromPosition(1,7)).SelectedItem="模拟";
                grid.GetControlFromPosition(1,8).Text="4.5";
                ((ComboBox)grid.GetControlFromPosition(1,9)).SelectedItem="禁止 模拟";
                Snapshot("Parameters",dlg);Btn(dlg,"继续").PerformClick();
            });
            Check(sample.Diameter==5.6 && sample.Radius==28 && sample.Group=="模拟" && b.Nodes[180].Opening==4.5 &&
                sample.Findings.Any(finding=>finding.Issue.Contains("不符合通道规则")),"per-wire values and duct rule cause reanalysis");
            Check(((WireDialog.Entry)details.CurrentRow.Tag).Node==b.Nodes[180],"keep edited duct in view");
            Modal(Btn(f,"检查参数"),"检查参数",dlg=>{
                var grid=dlg.Controls.OfType<TableLayoutPanel>().First(p=>p.RowCount>9);
                grid.GetControlFromPosition(1,5).Text="0";
                grid.GetControlFromPosition(1,6).Text="0";
                ((ComboBox)grid.GetControlFromPosition(1,7)).SelectedItem="恢复推断";
                grid.GetControlFromPosition(1,8).Text="0";
                ((ComboBox)grid.GetControlFromPosition(1,9)).SelectedItem="取消限制";
                Btn(dlg,"继续").PerformClick();
            });
            Check(sample.Diameter==originalOD && sample.Radius==12 && sample.Group==originalCategory && b.Nodes[180].Denied=="",
                "restore wire and duct values without closing");
            mode.SelectedIndex=(int)WireMode.Check;
            ClickCell(list,2,list.CurrentRow.Index,true);
            Check(chosen==((WireRun)list.CurrentRow.Tag).Places.Single(),"preflight row opens native target");
            chosen=null;
            search.Text="WD1";Check(list.Rows.Count==3,"search by duct");
            search.Text="PLC2";Check(list.Rows.Count==1 && list.CurrentRow.Tag==b.Rows[2],"search by signal");
            search.Text="not-present";Check(list.Rows.Count==0 && details.RowCount==0 && !Btn(f,"定位 EPLAN").Enabled,"no stale trace after filter");
            Btn(f,"清空").PerformClick();
            foreach(WireMode k in Enum.GetValues(typeof(WireMode))){
                mode.SelectedIndex=(int)k;Check(f.Text.Contains(WireDialog.Titles[(int)k]),"wire title "+k);
                if(k==WireMode.Clearance)Check(Field<PluginCombo>(f,"layer").SelectedIndex==0,"restore neighbours for obstruction checks");
            }
            Check(f.Report(false).All(x=>x.Length==29) && f.Report(true).All(x=>x.Length==7),"summary and per-wire details");
            Btn(f,"勾选可见").PerformClick();
            mode.SelectedIndex=(int)WireMode.Reroute;ClickCell(list,0,2);
            Check(!Btn(f,"重布勾选").Enabled && !Btn(f,"取消全部").Enabled,"parameter batch independent from reroute and protected wire blocked");
            ClickCell(list,0,0);ExtendCheck(list,1);
            Check(Field<Label>(f,"count").Text.Contains("重布勾选 2"),"reroute range selected");
            mode.SelectedIndex=(int)WireMode.Trace;
            Check(Field<Label>(f,"count").Text.Contains("参数勾选 3"),"preserve parameter selection");
            mode.SelectedIndex=(int)WireMode.Reroute;search.Text="W01";
            Check(Btn(f,"重布勾选").Enabled && Field<Label>(f,"count").Text.Contains("隐藏"),"indicate hidden checked wires");
            Modal(Btn(f,"重布勾选"),"局部重布线",dlg=>Btn(dlg,"确定").PerformClick());
            Check(f.Approved==null && list.RowCount==2 && filter.SelectedIndex==6,"hidden writes require another review");
            Modal(Btn(f,"重布勾选"),"局部重布线",dlg=>Btn(dlg,"取消").PerformClick());
            Check(f.Approved==null && f.Visible,"decline reroute");
            f.Size=f.MinimumSize;Pump();Snapshot("WireSmall",f);
            Modal(Btn(f,"重布勾选"),"局部重布线",dlg=>Btn(dlg,"确定").PerformClick());
            Check(f.Approved.SequenceEqual(new long[]{101,102}),"only explicit eligible connections approved");
        }
        b.Scene.Bodies.Remove(duct);
        b.ReadOnly=true;
        using(var f=new WireDialog(b,WireMode.Trace,t=>chosen=t)){
            f.Show();Pump();Btn(f,"勾选可见").PerformClick();
            Field<PluginCombo>(f,"mode").SelectedIndex=(int)WireMode.Reroute;
            Check(!Btn(f,"重布勾选").Enabled && !Btn(f,"勾选可见").Enabled && !Btn(f,"取消全部").Enabled,
                "read-only display choices never become reroute selections");
        }
        b.ReadOnly=false;
        b.PreviousPick.Add(101);b.Review.UnionWith(new long[]{101,102});b.Reverted.Add(102,"仅路径对象更新");
        using(var f=new WireDialog(b,WireMode.Reroute,t=>chosen=t)){
            f.Show();Pump();
            var list=Field<DataGridView>(f,"table");
            Check(list.RowCount==2 && (bool)list.Rows[0].Cells[0].Value && !(bool)list.Rows[1].Cells[0].Value,
                "rollback review never selects collateral changes");
            list.CurrentCell=list.Rows[1].Cells[1];
            Check(list.Rows[1].Cells[4].ToolTipText.Contains("仅路径对象更新") &&
                f.Report(false).Last().Any(x=>x.Contains("上次联动已回滚")) &&
                f.Report(true).Any(row=>row.Contains("上次联动已回滚")),"rollback detail and exports");
        }
        b.PreviousPick.Clear();b.Review.Clear();b.Reverted.Clear();
        b.Before.Add(101,new WireRun{Id=101,Length="0.25 m",Points=new[]{new XYZ(0,0,0),new XYZ(150,0,0)}});
        using(var f=new WireDialog(b,WireMode.Reroute,t=>chosen=t)){
            f.Show();Pump();
            Check(Field<DataGridView>(f,"table").RowCount==1 && f.Report(false).Single().Contains("-30 mm"),"review only modified rows with signed length delta");
            Btn(f,"定位 EPLAN").PerformClick();Check(chosen==b.Rows[0].Places[0],"jump target from trace");
        }
        var options=new RouteOptions{Goal=RouteGoal.Bundle,Normal=2,Exit=10,Clearance=1};
        options.Connections.AddRange(b.Scene.Links);
        var solutions=BundlePlan.Compare(b.Scene,b.Scene.Ports,options,null);
        using(var dialog=new BundleDialog(solutions,options.Goal,b.Scene,b.Scene.Ports,(h,r)=>"file")){
            dialog.Show();Pump();CheckFonts(dialog);
            CheckInline(Field<TextBox>(dialog,"spacing"),"更新");
            var table=Field<DataGridView>(dialog,"list");
            Check(table.RowCount==4 && table.CurrentRow.Tag==solutions[3] && solutions[3].Valid,"four possible routes");
            Check(dialog.Report().All(r=>r.Length==15),"bundle csv width");
            Field<TextBox>(dialog,"spacing").Text="60";Btn(dialog,"更新").PerformClick();
            Check(dialog.Pitch==60,"pitch update");
            Snapshot("Bundle",dialog);
            table.CurrentCell=table.Rows[1].Cells[0];Btn(dialog,"带入路径预览").PerformClick();
            Check(dialog.Chosen==RouteGoal.Short,"choice returns to preview");
        }
        using(var r=new RouteDialog("柜","A1",b.Scene,false,false,null,null,null,null,true)){
            r.Show();Pump();CheckFonts(r);
            CheckInline(Field<PluginCombo>(r,"strategy"),"线束与方案对比…");
            Check(r.Options.Goal==RouteGoal.Bundle && r.Options.Connections.Count==2 && r.Plan.CanCreate,"direct bundle entry");
            Snapshot("Routes",r);
            Field<PluginCombo>(r,"strategy").SelectedIndex=2;Pump();
            Check(r.Options.Goal==RouteGoal.FewerTurns,"changing goal regenerates preview");r.Close();
        }
    }
    static void CheckCircuitDialog(){
        var data=new CircuitBook{Project="演示"};
        var target=new JumpTarget("abc","p","测试","2","测试");
        var src=new Contact{Function=1,Device="=P+A4-AP7-XS10",Pin="3",Direction="OUT",Kind="Plug",Connector=true,Page="=P+A4/01",Target=target,Limit=1};
        var lhs=new Contact{Function=2,Device="=P+A4-XT1:6",Pin="a",Terminal=true,Kind="Terminal",Page="=P+A4/03",Limit=2};
        var rhs=new Contact{Function=2,Device="=P+A4-XT1:6",Pin="b",Index=1,Terminal=true,Kind="Terminal",Page="=P+A4/03",Limit=2};
        var dst=new Contact{Function=3,Device="=P+A3-A1-XS10",Pin="3",Direction="IN",Kind="Plug",Connector=true,Page="=P+A3/04",Limit=1};
        var spare=new Contact{Function=4,Device="=P+A4-AP7-XS10",Pin="4",Kind="Plug",Connector=true,Page="=P+A4/01",Caption="预留",Limit=1};
        foreach(var p in new[]{src,lhs,rhs,dst,spare})data.Pins.Add(p.Key,p);
        lhs.Forward.Add(rhs.Key);rhs.Forward.Add(lhs.Key);
        data.Add(new CircuitWire{Id=31,Number="W1",A=src,B=lhs,Signal="READY",Potential="24V"});
        data.Add(new CircuitWire{Id=32,Number="W2",A=rhs,B=dst,Signal="READY",Potential="24V",Cable="=P+A4-WB1",Core="3"});
        data.Complete();
        var schedule=new InterfaceTable{File="接口表.xlsx"};
        schedule.Append(ScheduleReader.Delimited("接口代号,针脚,方向,信号,电位,对端接口,对端针脚\r\nA4/AP7/XS10,3,OUT,READY,24V,A3/A1/XS10,3\r\nA4/AP7/XS10,4,IN,ON,0V,,\r\nA3/A1/XS09,1,OUT,,,,",',',"Sheet1"));
        var match=schedule.Rows.Select(new InterfaceIndex(data).Check).ToArray();
        Check(match.Length==3 && match[0].Pass && !match[1].Pass && !match[2].Pass,"interface matching through terminal");
        JumpTarget jump=null;
        int scans=0;
        using(var f=new CircuitDialog(new CircuitBook{Project="演示"},CircuitMode.Interfaces,null,load:job=>{
            if(++scans==1)job.Stop();
            return data;
        })){
            f.Show();Pump();
            var list=Field<DataGridView>(f,"list");
            Check(scans==0 && list.RowCount==0 && Btn(f,"导入接口表…").Enabled,"choose a table before the first project scan");
            bool cancelled=false;
            try{f.Compare(schedule,new JobStatus());}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled && scans==1 && list.RowCount==0,"cancelled inventory never published");
            var results=f.Compare(schedule,new JobStatus());
            f.Use(schedule,results);
            Check(scans==2 && list.RowCount==3 && results[0].Pass,"retry reads the inventory again");
            Field<TextBox>(f,"search").Text="READY";
            Check(list.RowCount==1 && list.CurrentRow.Tag==results[0],"interface search includes the exported signal");
            var later=f.Compare(schedule,new JobStatus());
            f.Use(schedule,later);
            Check(scans==2 && list.RowCount==3 && list.Rows[0].Tag==later[0],"reimport reuses a complete snapshot in this window only");
            var cancel=new JobStatus();cancel.Stop();cancelled=false;
            try{f.Compare(schedule,cancel);}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled && list.RowCount==3 && list.Rows[0].Tag==later[0],"cancelled replacement leaves the displayed matches intact");
            f.Close();
        }
        using(var f=new CircuitDialog(data,CircuitMode.Interfaces,t=>jump=t)){
            f.Show();Pump();CheckFonts(f);f.Use(schedule,match);Pump();
            var list=Field<DataGridView>(f,"list");var links=Field<DataGridView>(f,"links");
            Check(list.RowCount==3 && links.RowCount==1 && links.CurrentRow.Tag==src,"interface row maps to exact pin");
            Snapshot("Interface",f);
            CheckInline(Field<TextBox>(f,"search"),"导入接口表…","清空");
            f.Size=f.MinimumSize;Pump();
            CheckInline(Field<TextBox>(f,"search"),"导入接口表…","清空");
            Field<PluginCombo>(f,"filter").SelectedIndex=3;
            Check(list.RowCount==1 && list.CurrentRow.Tag==match[0],"show verified only");
            ClickCell(links,1,0,true);
            Check(jump==target,"activate mapped contact");
        }
        using(var f=new CircuitDialog(data,CircuitMode.Trace,t=>jump=t,src)){
            f.Show();Pump();CheckFonts(f);
            var links=Field<DataGridView>(f,"links");var list=Field<DataGridView>(f,"list");
            Check(links.RowCount==3 && ((CircuitStep)links.Rows[2].Tag).To==dst,"trace across pages");
            Snapshot("Circuit",f);
            CheckInline(Field<TextBox>(f,"search"),"清空");
            links.CurrentCell=links.Rows[2].Cells[0];Btn(f,"从此处追踪").PerformClick();
            Check(list.CurrentRow.Tag==dst && Btn(f,"上一步").Enabled,"trace from destination");
            Btn(f,"上一步").PerformClick();
            Check(list.CurrentRow.Tag==src,"return to original trace");
            Field<PluginCheckBox>(f,"forward").Checked=false;
            Check(links.RowCount==1,"direct wires only mode");f.Close();
        }
        using(var f=new CircuitDialog(data,CircuitMode.Pins,null)){
            f.Show();Pump();CheckFonts(f);
            var list=Field<DataGridView>(f,"list");
            Check(list.RowCount==5,"inventory includes free pins");
            f.Size=f.MinimumSize;
            Field<TextBox>(f,"search").Text="WB1";
            CheckInline(Field<TextBox>(f,"search"),"清空");
            Check(list.RowCount==2,"find endpoints by cable");Btn(f,"清空").PerformClick();
            Field<PluginCombo>(f,"filter").SelectedIndex=3;
            Check(list.RowCount==1 && list.CurrentRow.Tag==spare,"reserved inventory filter");
            Snapshot("Pins",f);f.Close();
        }
    }
    static void CheckLargeLists(){
        var data=Enumerable.Range(0,3000).Select(i=>new[]{"X"+i.ToString("D4"),i%2==0?"类别甲":"类别乙"}).ToList();
        using(var pane=ToolUi.Dialog("预览",850,510)){
            var rows=new ToolUi.PreviewList(new[]{"位号","类别"},data,i=>i%3!=0,false,false);
            var grid=rows.Grid;
            pane.Controls.Add(grid);pane.Show();Pump();
            Check(grid.VirtualMode && grid.RowCount==data.Count && rows.Count==0,"large preview uses source indexes");
            grid.CurrentCell=grid.Rows[2999].Cells[0];
            grid.CurrentCell.Value=true;
            Check(rows.Count==1 && rows.Checked().Single()==2999,"check below first viewport");
            rows.Filter("X0000");
            grid.CurrentCell=grid.Rows[0].Cells[0];
            Check(!grid.BeginEdit(false),"disallowed row cannot enter edit mode");
            grid.CurrentCell.Value=true;
            Check(rows.Count==1 && !(bool)grid.CurrentCell.Value,"disallowed row cannot be checked");
            rows.Filter("X0001");
            Check(rows.Visible.SequenceEqual(new[]{1}) && (string)grid.Rows[0].Cells[1].Value=="X0001","equal-sized filter updates original index");
            rows.Mark(true);Check(rows.Checked().SequenceEqual(new[]{1,2999}),"bulk selection preserves hidden rows");
            rows.Filter("无匹配");
            Check(grid.RowCount==0 && rows.Count==2,"empty view retains previous checks");
            rows.Mark(false);Check(rows.Checked().Length==0 && rows.Count==0,"clear removes hidden rows too");
            rows.Filter("类别甲");rows.Mark(true);rows.Filter("类别乙");
            Check(rows.Count==1000 && rows.Checked().All(i=>i%2==0 && i%3!=0),"hidden and blocked rows excluded from select visible");
            rows.Filter("");
            Check(grid.RowCount==3000 && (bool)grid.Rows[2998].Cells[0].Value && !(bool)grid.Rows[2999].Cells[0].Value,
                "restore hidden checks by source index");
            pane.Close();
        }
        var group=new ToolUi.PreviewList(new[]{"位号","类别"},data,i=>i%3!=0,true,true);
        using(var grid=group.Grid){
            group.Filter("X0003");
            Check(!grid.Columns[0].Visible && group.Checked().Length==2000 && group.Visible.SequenceEqual(new[]{3}),
                "grouped report filter does not change eligible write set");
        }
        var pages=data.Select((row,i)=>new PdfPage{Index=i+20,Name=row[0],Description=row[1],Key=new BookKey("测试",row[1])}).ToArray();
        var plan=new PdfPlan("模拟",Path.GetTempPath(),pages);
        using(var f=new PdfOptionsDialog(plan)){
            f.Show();Pump();
            var grid=Field<DataGridView>(f,"grid");var search=Field<TextBox>(f,"search");
            Field<ComboBox>(f,"range").SelectedIndex=2;
            search.Text="X2999";grid.Rows[0].Cells[0].Value=true;
            search.Text="X2998";Check(!(bool)grid.Rows[0].Cells[0].Value,"page check not transferred across filters");
            Btn(f,"勾选可见").PerformClick();
            Check(plan.Files().Single().Pages.SequenceEqual(pages.Skip(2998)),"filtered PDF pages keep original order and identity");
            Check(KeyOn(f,Keys.Escape) && search.TextLength==0 && grid.Rows.Count==3000,"Esc clears PDF search");
            f.Close();
        }
    }
    static void TestDesign(){
        CheckLargeLists();CheckGrip();CheckWireDialog();CheckCircuitDialog();
    }
}
