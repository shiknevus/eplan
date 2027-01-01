using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZBPlugins.Mounting;

internal static partial class RouteDialogTests {
    static void ClickCell(DataGridView table,int col,int row,bool twice=false){
        typeof(DataGridView).GetMethod(twice?"OnCellDoubleClick":"OnCellClick",BindingFlags.Instance|BindingFlags.NonPublic)
            .Invoke(table,new object[]{new DataGridViewCellEventArgs(col,row)});
    }
    static void TestMountSwitch(ZBPlugins.Wiring.RouteScene scene) {
        Check(ZBPlugins.Module.MountPosition(new[]{"2D布局标注","3D布线","项目核查","文件导出","接线与报表","宏管理"})==1,
            "add mounting before routing in the saved six-group workspace");
        Check(ZBPlugins.Module.MountPosition(new[]{"自定义","2D布局标注"})==2 &&
            ZBPlugins.Module.MountPosition(new[]{"3D布线"})==0,"mount in fresh or customized workspaces");
        Check(ZBPlugins.Module.MountButtonOwned(RailTools.Compatible(RailTools.Move),RailTools.MoveTitle) &&
            ZBPlugins.Module.MountButtonOwned(RailTools.Insert,RailTools.InsertTitle) &&
            !ZBPlugins.Module.MountButtonOwned(RailTools.Insert,"自定义按钮") &&
            !ZBPlugins.Module.MountButtonOwned("OtherCommand",RailTools.InsertTitle),"preserve user-modified groups");
        foreach(var mode in new RailMode?[]{RailMode.Insert,RailMode.Move,RailMode.Inspect,null}) {
            bool written=false;
            using(var dlg=new ZBPlugins.RouteDialog("测试","A4",scene,false,false,(h,r)=>"",delegate{written=true;})) {
                dlg.Size=dlg.MinimumSize;
                Exception failure=null;
                dlg.Shown+=(s,e)=>dlg.BeginInvoke(new Action(()=>{
                    try {
                        var mount=Btn(dlg,"3D安装  ▾");
                        Check(mount.Parent.ClientRectangle.Contains(mount.Bounds) &&
                            mount.Parent.Controls.Cast<Control>().All(x=>x==mount || !x.Bounds.IntersectsWith(mount.Bounds)),
                            "mounting tab fits narrow window");
                        mount.PerformClick();
                        var open=Btn(dlg,RailTools.Title(mode));
                        Check(open.Parent.ClientRectangle.Contains(open.Bounds),"mounting tool visible "+open.Text);
                        open.PerformClick();
                    }catch(Exception ex){failure=ex;dlg.Close();}
                }));
                var result=dlg.ShowDialog();
                if(failure!=null)throw failure;
                Check(result==DialogResult.Retry && dlg.MountingMode==mode && !written,"mounting transfer without creating routes "+mode);
            }
        }
    }
    static void TestRailDialogs(){
        int which=0;
        var modes=new RailMode?[]{RailMode.Insert,RailMode.Move,RailMode.Inspect,null};
        foreach(var action in RailTools.Actions) {
            Check(RailTools.Command(action,id=>true)==action,"directly registered "+action);
            var line=RailTools.Command(action,id=>false);
            Check(line=="ZBDuctlessRoutes /ZBMOUNT:"+action && RailTools.Dispatch(line.Split(':')[1],m=>m==modes[which]),
                "existing 3D registration dispatches "+action);
            which++;
        }
        Check(!RailTools.Dispatch("unknown",m=>true),"unknown mounting option is rejected");
        var data=new RailBook{Project="P",Space="S",Path=@"D:\P.elk",Guid="test",SpaceId=110};
        var src=new RailLine{Id=101,Name="=P+C-DR1",Length=400,Direction="向左",Origin="400,0,0",End="0,0,0",StartsAtRight=true};
        var dest=new RailLine{Id=102,Name="=P+C-DR2",Length=140,Direction="向右",Origin="0,0,50",End="140,0,50"};
        data.Rails.Add(src);data.Rails.Add(dest);
        var a=new RailPart{Key="M",Name="=P+C-X1:2",Number="DEVICE",ObjectId=1,Width=5.15,Left=20,Source=101,
            Members=new long[]{1},Picked=true,Shape="original"};
        src.Obstacles.Add(new RailBlock{Left=20,Right=25.15,Key=a.Key,Name=a.Name});
        var plate=new RailPart{Key="E",Name="=P+C-X1",Number="END",ObjectId=2,Width=2,Left=25.2,Source=101,
            Members=new long[]{2},Plate=true,Shape="end"};
        src.Obstacles.Add(new RailBlock{Left=25.2,Right=27.2,Key=plate.Key,Name=plate.Name});
        var add=new RailPart{Key="N",Name="=P+Cabinet.Long.Structure-X4:2",Number="ABC",ObjectId=3,Pending=true,Width=12.1,Remaining=1};
        data.Parts.AddRange(new[]{a,plate,add,new RailPart{Key="B",Name="X",Problem="无三维模型",Pending=true}});
        var wire=new RailWire{Id=31,Number="68",Length="1.8 m",Routed=true,Route="a",
            A=new WireEnd{Device=1,Label="X1:2 / 1",Pin="1",Position="20,0,0"},
            B=new WireEnd{Device=9,Label="TA / 3",Pin="3",Position="20,30,0"}};
        data.Wires.Add(wire);
        using(var d=new RailDialog(data,RailMode.Move)){
            d.Show();Pump();CheckFonts(d);
            Check(d.Text=="ZBPlugins - P - S - 成组移动" && d.Preview.Items.Count==2 && !d.Preview.Ready,"move initial selection");
            var strip=Field<RailStrip>(d,"strip");
            Check(strip.Position(10)==400 && strip.Position(strip.Width-10)==0,"horizontal strip follows negative X");
            Check(Field<DataGridView>(d,"wires").RowCount==1 && Btn(d,"导出接线 CSV").Enabled,"wire impact preview");
            Field<TextBox>(d,"distance").Text="-8";
            Check(d.Preview.Ready && d.Preview.Items[0].Start==12 && Btn(d,"应用移位").Enabled,"live negative move");
            Field<CheckBox>(d,"plates").Checked=false;
            Check(d.Preview.Items.Count==1,"toggle plate");
            Field<ComboBox>(d,"target").SelectedItem=dest;
            Check(d.Preview.Ready && d.Preview.Request.Position==RailPosition.FromStart,"cross-rail defaults to automatic");
            Check(strip.Position(10)==0 && strip.Position(strip.Width-10)==140,"horizontal strip follows positive X");
            Field<RailStrip>(d,"strip").Pick(30.25);
            Check(d.Preview.Items[0].Start==30.25 && d.Preview.Request.Position==RailPosition.At,"strip to position");
            Field<TextBox>(d,"gap").Text="bad";
            Check(!d.Preview.Ready && !Btn(d,"应用移位").Enabled,"reject invalid spacing");
            Field<TextBox>(d,"gap").Text="2";
            Modal(Btn(d,"应用移位"),"成组移动",f=>Btn(f,"取消").PerformClick());
            Check(d.Approved==null && d.Visible && d.Preview.Ready,"decline leaves preview intact");
            Modal(Btn(d,"应用移位"),"成组移动",f=>Btn(f,"确定").PerformClick());
            Check(d.Approved!=null && d.Approved.Target==dest && d.Approved.Wires.Count==1,"approve reviewed move");
            d.Close();
        }
        a.Picked=false;
        using(var d=new RailDialog(data,RailMode.Insert)){
            d.Show();Pump();CheckFonts(d);
            var grid=Field<DataGridView>(d,"list");
            Check(grid.RowCount==1 && ((string)grid.Rows[0].Cells[1].Value).StartsWith("X4:2"),"pending filter and useful suffix");
            ClickCell(grid,0,0);
            Check(d.Preview.Ready && (bool)grid.Rows[0].Cells[0].Value,"checkbox selects pending component");
            var filter=Field<TextBox>(d,"find");
            Field<ComboBox>(d,"category").SelectedIndex=0;filter.Text="DEVICE";
            Check(grid.RowCount==1 && d.Preview.Items.Count==1,"search retains hidden selection");
            ClickCell(grid,1,0,true);
            Check(d.Preview.Ready && d.Preview.Items.Count==3 && d.Preview.Wires.Count==1,"mix existing and pending with end plate");
            Btn(d,"取消全部").PerformClick();Btn(d,"勾选可见").PerformClick();
            Check(!d.Preview.Items.Any(v=>v.Part.Pending) && d.Preview.Items.Count==2,"select only visible plus plate");
            d.Size=new Size(1024,640);Pump();
            Check(Btn(d,"关闭").Visible && Field<DataGridView>(d,"wires").Height>70,"compact layout");
            d.Close();
        }
        a.Picked=true;data.ReadOnly=true;
        using(var d=new RailDialog(data,RailMode.Move)){
            d.Show();Pump();Field<TextBox>(d,"distance").Text="5";
            Check(d.Preview.Ready && !Btn(d,"应用移位").Enabled,"read-only preview");
            Btn(d,"关闭").PerformClick();Check(d.Approved==null,"close without writing");
        }
        using(var d=new RailDialog(data,RailMode.Inspect)){
            d.Show();Pump();CheckFonts(d);
            Check(d.Preview.Ready && Btn(d,"保存移位前记录").Enabled && !All(d).Any(x=>x is RailStrip),"read-only inspection");
            Btn(d,"保存移位前记录").PerformClick();
            Check(d.Approved.Wires.Single().Number=="68","inspect selected only");
            d.Close();
        }
        var snapshot=RailRecord.Capture(data,new[]{a});
        var diff=new RailResult();diff.Moved.Add(snapshot.Devices.First());
        diff.Rows.Add(WireChange.Compare(wire,wire));diff.Rows.Add(WireChange.Compare(wire,null));
        WireChange opened=null;
        using(var d=new RailDiffDialog(data,snapshot,diff,"",(owner,row)=>opened=row)){
            d.Show();Pump();CheckFonts(d);
            var table=Field<DataGridView>(d,"grid");
            Check(table.RowCount==2 && Btn(d,"定位端点").Enabled,"diff view");
            CheckInline(Field<TextBox>(d,"search"),"清空");
            Field<CheckBox>(d,"only").Checked=true;
            Check(table.RowCount==1,"review filter");
            Field<TextBox>(d,"search").Text="no such endpoint";
            Check(table.RowCount==0 && !Btn(d,"定位端点").Enabled && !Btn(d,"导出可见 CSV").Enabled,"empty search");
            Btn(d,"清空").PerformClick();ClickCell(table,1,0,true);
            Check(opened==diff.Rows.Last(),"double click selected wiring result");
            d.Close();
        }
    }
}
