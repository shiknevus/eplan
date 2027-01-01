using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Media.Media3D;
using ZBPlugins;
using ZBPlugins.Wiring;
// Optional desktop smoke tests. Exercise only our own WinForms controls and
// synthetic geometry, without opening or changing a project in EPLAN.
internal static partial class RouteDialogTests {
    static int checks;
    static T Field<T>(object obj,string name){return (T)obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(obj);}
    static void Check(bool ok,string label){checks++;if(!ok)throw new Exception(label);}
    static IEnumerable<Control> All(Control c) { foreach(Control x in c.Controls){yield return x;foreach(var child in All(x))yield return child;}}
    static void CheckFonts(Control dialog) {
        Action<Font,string> verify=(font,source)=>{
            if(font==null || font.FontFamily.GetName(1033)!=PluginTheme.Typeface || (font.Style & ~FontStyle.Bold)!=0)
                throw new Exception(dialog.Text+" - unexpected font on "+source+" - "+font);
        };
        verify(dialog.Font,"window");
        foreach(var item in All(dialog)) {
            verify(item.Font,item.GetType().Name);
            var grid=item as DataGridView;
            if(grid==null)continue;
            verify(grid.ColumnHeadersDefaultCellStyle.Font,"column heading");
            verify(grid.RowHeadersDefaultCellStyle.Font,"row heading");
            verify(grid.DefaultCellStyle.Font,"table");
            if(grid.Rows.Count>0)foreach(DataGridViewCell cell in grid.Rows[0].Cells)
                verify(cell.InheritedStyle.Font,"cell "+cell.ColumnIndex);
        }
        Check(true,"shared typeface - "+dialog.Text);
    }
    static Button Btn(Control form,string text){return All(form).OfType<Button>().First(b=>b.Visible && b.Text==text);}
    static void CheckInline(Control field,params string[] captions){
        foreach(string caption in captions){
            var button=Btn(field.Parent,caption);
            Check(button.Top==field.Top && button.Height==field.Height && button.Width>0,
                field.FindForm().Text+" / "+caption+" "+button.Bounds+" vs field "+field.Bounds);
        }
    }
    static int[] Glyphs(string text,Font font){
        using(var bitmap=new Bitmap(100,40))
        using(var graphics=Graphics.FromImage(bitmap)){
            graphics.Clear(PluginTheme.Pane);
            TextRenderer.DrawText(graphics,text,font,new Rectangle(0,0,100,40),PluginTheme.Ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
            return Enumerable.Range(0,4000).Select(i=>bitmap.GetPixel(i%100,i/100).ToArgb()).ToArray();
        }
    }
    static void CheckAuditTypeface(AuditDialog audit){
        var sample=Field<DataGridView>(audit,"main").Rows[0].Cells[0].InheritedStyle.Font;
        Check(sample.FontFamily.GetName(1033)=="Microsoft YaHei UI" && sample.Style==FontStyle.Regular,"audit category typeface");
        // The audit view can cap its pixel scale on small high-DPI desktops.
        // Compare rasterized text at the original reference scale.
        using(var screen=Graphics.FromHwnd(IntPtr.Zero)){
            if(Math.Abs(screen.DpiY-96)>0.1)return;
        }
        Check(sample.Unit==GraphicsUnit.Pixel && sample.Size==13,"category text at 100% display scaling");
        using(var form=ToolUi.Dialog("字体",820,500)){
            var grid=ToolUi.Table(new[]{"分类"},false);
            var edit=new TextBox { Dock=DockStyle.Top };
            var button=ToolUi.Btn("检查标注");button.Dock=DockStyle.Bottom;
            form.Controls.AddRange(new Control[]{grid,edit,button});
            grid.Rows.Add("布局图");
            form.Show();Pump();
            var fonts=new[]{form.Font,edit.Font,button.Font,grid.ColumnHeadersDefaultCellStyle.Font,grid.Rows[0].Cells[0].InheritedStyle.Font};
            foreach(var word in new[]{"布局图","连接","物料","工程"}){
                var reference=Glyphs(word,sample);
                foreach(var font in fonts)Check(reference.SequenceEqual(Glyphs(word,font)),"category glyphs "+word+" in "+font);
            }
            form.Close();
        }
    }
    static void Pump(){var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<250){Application.DoEvents();System.Threading.Thread.Sleep(10);}}
    static void Modal(Button button,string name,Action<Form> choose) {
        var timer=new Timer{Interval=140};Exception failure=null;
        timer.Tick+=(s,e)=>{
            timer.Stop();
            var f=Application.OpenForms[Application.OpenForms.Count-1];
            try{Check(f.Text.Contains(name),"expected "+name+" got "+f.Text);Check(f.ShowIcon,"icon "+f.Text);CheckFonts(f);choose(f);}
            catch(Exception x){failure=x;f.Close();}
        };
        timer.Start();button.PerformClick();timer.Dispose();
        if(failure!=null)throw failure;
    }
    static void Test(RouteScene scene,bool scoped,bool readOnly){
        int saved=0,writes=0;
        RouteDialog.PreviewProgress bar=null;
        RouteDialog.GenerateRoutes generate=(chosen,options,plan,report)=>{
            writes++;
            Check(!readOnly && bar.Visible && bar.Value==0 && bar.FindForm().Enabled &&
                Btn(bar.FindForm(),"关闭").Enabled && !Btn(bar.FindForm(),"生成布线路径").Enabled,"generate once with close active");
            Check(plan.CanCreate && plan.Matches(RoutePlanner.Build(scene,chosen,options)),"generate exactly the reviewed plan");
            report("正在生成布线路径",75);
            Check(bar.Visible && bar.Value==75,"show route generation progress");
        };
        using(var f=new RouteDialog("验证","面板",scene,scoped,readOnly,(h,rows)=>{saved=rows.Count();return "check.csv";},generate)){
            bar=Field<RouteDialog.PreviewProgress>(f,"progress");
            f.Show();Pump();
            CheckFonts(f);
            Check(f.ShowIcon && f.Icon==PluginTheme.TitleIcon.Value,"EPLAN icon");
            Check(f.BackColor==PluginTheme.Window && f.ForeColor==PluginTheme.Ink,"dark window");
            var ports=Field<DataGridView>(f,"ports");
            var search=Field<TextBox>(f,"search");
            var filter=Field<ComboBox>(f,"filter");
            var local=Field<ComboBox>(f,"individual");
            var depth=Field<TextBox>(f,"depth");
            var exit=Field<TextBox>(f,"exit");
            var plane=Field<ComboBox>(f,"plane");
            var side=Field<ComboBox>(f,"side");
            var apply=Field<Button>(f,"apply");
            var save=Field<Button>(f,"save");
            var grid=Field<DataGridView>(f,"lines");
            Check(ports.BackgroundColor==PluginTheme.Pane && grid.ColumnHeadersDefaultCellStyle.BackColor==PluginTheme.Header,"dark tables");
            if(scoped) {
                Check(f.Chosen.Count==6 && f.Plan.CanCreate,"preselection");
                Check(ports.Rows[0].Cells[3].Value.ToString()=="+Y","direction column");
                Check(apply.Enabled!=readOnly && save.Enabled,"read only");
                Modal(save,"路径明细",d=>{Btn(d,"确定").PerformClick();});
                Check(saved==f.Plan.Lines.Count,"export all");
                if(readOnly){f.Close();return;}
                Btn(f,"路径明细").PerformClick();Check(grid.Visible && grid.Rows.Count==f.Plan.Lines.Count,"details");
                Btn(f,"路径预览").PerformClick();Check(!grid.Visible,"preview");
                search.Text="missing";Check(f.Chosen.Count==6 && ports.Rows.GetRowCount(DataGridViewElementStates.Visible)==0,"filter hidden");
                search.Text="XT1";Check(ports.CurrentRow!=null && ports.Rows.GetRowCount(DataGridViewElementStates.Visible)==1,"filter one");
                Btn(f,"取消全部").PerformClick();Check(f.Chosen.Count==0 && !apply.Enabled,"clear hidden");
                Btn(f,"勾选可见").PerformClick();Check(f.Chosen.Count==1 && !apply.Enabled,"visible only");
                search.Clear();Btn(f,"勾选可见").PerformClick();Check(f.Chosen.Count==6 && apply.Enabled,"select available");
                exit.Text="-1";Check(!apply.Enabled && !save.Enabled,"dirty");
                Pump(); Check(!f.Plan.CanCreate && !save.Enabled && f.Plan.Lines.Count==0,"negative offset");
                exit.Text="15";depth.Text="43,2";Pump();Check(apply.Enabled && f.Plan.Depth==43.2,"parse depth");
                depth.Text="";plane.SelectedIndex=2;Pump();Check(f.Options.Normal==1,"change plane");
                plane.SelectedIndex=1;side.SelectedIndex=1;Pump();Check(f.Options.Normal==2 && f.Options.Side==1 && f.Plan.CanCreate,"set side");
                ports.CurrentCell=ports.Rows[0].Cells[1];
                local.SelectedIndex=4;Pump();Check(f.Options.Individual.Count==1 && f.Plan.Outlets["0/0"].Y==-15,"individual direction");
                search.Text="XT2";
                Check(f.Chosen.Count==6 && ports.Rows.Count==1,"hidden points kept");
                Btn(f,"勾选可见").PerformClick();
                Check(f.Options.Individual.Count==1 && f.Plan.Outlets["0/0"].Y==-15,"hidden override retained");
                search.Clear();ports.CurrentCell=ports.Rows[0].Cells[1];
                Check(local.SelectedIndex==4 && (bool)ports.Rows[0].Cells[0].Value,"row and override restored");
                local.SelectedIndex=0;Pump();Check(f.Options.Individual.Count==0,"clear override");
                filter.SelectedIndex=3;Check(ports.CurrentRow==null,"empty category");
                filter.SelectedIndex=0;Check(ports.CurrentRow!=null,"back to all");
                Modal(apply,"无槽布线路径",dlg=>{Check(dlg.AcceptButton==dlg.CancelButton,"safe default");Btn(dlg,"取消").PerformClick();});
                Check(f.Visible && writes==0,"cancel create");
                Modal(apply,"无槽布线路径",dlg=>Btn(dlg,"确定").PerformClick());
                Check(f.DialogResult==DialogResult.OK && f.GenerationError==null && writes==1 && !bar.Visible && bar.Value==100,"accept once");
            }else{
                Check(!apply.Enabled && f.Chosen.Count==0,"empty selection");
                for(int i=0;i<2;i++){
                    Modal(Btn(f,"添加坐标…"),"添加坐标点",d=>{
                        var values=All(d).OfType<TextBox>().ToArray();
                        Check(values.Length==3,"manual input");
                        for(int n=0;n<3;n++)values[n].Text=(n==0?(10+i*100):40).ToString();
                        Btn(d,"继续").PerformClick();
                    });
                }
                Check(f.Chosen.Count==2 && apply.Enabled && f.Plan.Additions.Sum(l=>l.Length)==100,"two waypoints");
                search.Text="固定点 2";
                Check(ports.Rows.Count==1,"filter manual points");
                Btn(f,"移除坐标").PerformClick();Check(!apply.Enabled && f.Chosen.Count==1,"remove waypoint");
                search.Clear();Check(ports.Rows.Count==1 && (bool)ports.Rows[0].Cells[0].Value,"manual selection survived filter");
            }
            f.Close();
        }
    }
    static void TestWriteFailure(RouteScene scene) {
        var error=new InvalidOperationException("test failure");
        using(var f=new RouteDialog("验证","测试",scene,true,false,(headers,rows)=>"",
            (chosen,options,plan,report)=>{report("正在复核布线路径",30);throw error;})) {
            f.Show();Pump();
            Modal(Field<Button>(f,"apply"),"无槽布线路径",dlg=>Btn(dlg,"确定").PerformClick());
            var bar=Field<RouteDialog.PreviewProgress>(f,"progress");
            Check(f.DialogResult==DialogResult.Abort && f.GenerationError.SourceException==error &&
                !bar.Visible && bar.Value==30 && f.Enabled && !f.UseWaitCursor,"failed write cannot report completion");
            f.Close();
        }
    }
    static void TestModel() {
        string root=Path.Combine(Path.GetTempPath(),"ZB-ModelTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string mesh=Path.Combine(root,"layout.wrl"),index=Path.Combine(root,"layout.wri");
        try {
            File.WriteAllText(index,"ID000123\t-A1\tpart\t26/180/42/0\r\nID000124\t-A2\tpart\t26/180/43/0");
            const string shape=@" Shape { appearance Appearance { material Material { diffuseColor 1 .50 0 } }
                geometry IndexedFaceSet { coord Coordinate { point [ -10 -10 0, 10 -10 0, 10 10 0, -10 10 0 ] }
                coordIndex [ 0 1 2 -1, 0 2 3 -1 ] } }
                Shape { geometry IndexedLineSet { coord Coordinate { point [ 0 1 2, 3 4 5 ] } coordIndex [ 0 1 -1 ] } } ";
            File.WriteAllText(mesh,"#VRML V2.0 utf8\nDEF ID000123 Transform { translation 100 100 0 children [ "+
                shape+" DEF ID000124 Transform { children [ "+shape+" ] } DEF ID999999 Transform { children [ "+shape+" ] } ] }");
            var m=Matrix3D.Identity;m.Translate(new Vector3D(2,3,4));
            var parts=new Dictionary<long,ModelPart>{{42,new ModelPart{Owner=3,World=Matrix3D.Identity}},
                {43,new ModelPart{Owner=5,World=m}}};
            var readings=new List<int>();
            // Cross several input buffers in the middle of a single token.
            File.AppendAllText(mesh,"\r\n#"+new string('x',220000));
            var model=ModelReader.Load(root,parts,readings.Add);
            Check(readings.First()==0 && readings.Last()==100 && readings.Count>2 &&
                readings.SequenceEqual(readings.Distinct().OrderBy(n=>n)),"measured model read progress");
            Check(model.TriangleCount==4 && model.Objects==2,"respect WRI ownership, skip lines and unknown placements");
            Check(model.Meshes[1].Color==0xff8000 && model.Meshes[1].Max.Equals(new XYZ(12,13,4)),"original diffuse color and absolute translation");
            using(var buffer=new ModelRaster()) {
                var camera=new RouteCamera(2,0,0){Left=50,Top=50,Scale=2};
                foreach(int width in new[]{100,131,100}) {
                    buffer.Render(model,camera,new Size(width,100),Color.Black,false);
                    Check(buffer.Pick(new Point(50,50))==5 && buffer.Pick(new Point(10,10))==0,"front surface picking");
                    Check(buffer.Image.GetPixel(50,50).R>180 && buffer.Image.GetPixel(2,2).R==0,"shaded part against empty space");
                }
                TestOcclusion(camera,buffer.DepthAt,"CPU");
                buffer.Render(model,camera,new Size(1600,1100),Color.Black,false);
                Check(Math.Abs(buffer.DepthAt(50,50)-8)<.01,"CPU single sample surface");
            }
            TestPinDepth(model);TestGpu(model);
            File.WriteAllText(mesh,"DEF ID000123 Transform { children [ Shape { geometry IndexedFaceSet { coordIndex [ 1 2 3 -1 ] } } ] }");
            readings.Clear();
            bool rejected=false;try{ModelReader.Load(root,parts,readings.Add);}catch(InvalidDataException){rejected=true;}
            Check(rejected && !readings.Contains(100),"invalid mesh never reports completion");
        }finally{File.Delete(index);File.Delete(mesh);Directory.Delete(root);}
    }
    static void TestGpu(RouteModel model) {
        // Same two overlapping solids used above. Preserve the full owner key
        // and handle padded texture rows, opposite faces and empty filters.
        const long front=0x100000005L;
        model.Meshes[1].Owner=front;
        GpuRaster gpu;
        try{gpu=GpuRaster.Create(model);}
        catch(System.Runtime.InteropServices.COMException e) {
            uint hr=unchecked((uint)e.ErrorCode);
            if(hr!=0x887A0002 && hr!=0x887A0004 && hr!=0x80004002)throw;
            Console.WriteLine("No D3D11 hardware adapter: "+e.Message);return;
        }
        using(gpu) {
            Console.WriteLine("3D preview tested on "+gpu.Adapter);
            Check(!String.IsNullOrWhiteSpace(gpu.Adapter),"hardware adapter name");
            var camera=new RouteCamera(2,0,0){Left=50,Top=50,Scale=2};
            var p=new Point(50,50);
            foreach(int width in new[]{119,137,119}) {
                var size=new Size(width,101);
                gpu.Render(camera,size,Color.Black,false);
                if(width==137)TestOcclusion(camera,gpu.DepthAt,"GPU");
                var color=gpu.Image.GetPixel(50,50);
                Check(gpu.Pick(p)==front && gpu.Pick(new Point(2,2))==0,"GPU depth, 64-bit pick");
                Check(color.R>180 && color.G>70 && color.B<32 && color.A==255,"GPU shaded color");
                Check(gpu.Image.GetPixel(118,100).ToArgb()==Color.Black.ToArgb(),"padded rows and clear");
                var one=new HashSet<long>{front};
                gpu.Render(camera,size,Color.Black,true,one);
                int dim=gpu.Image.GetPixel(50,50).R;
                Check(gpu.Pick(p)==front && Math.Abs(dim*2-color.R)<=2,"dim selected hardware");
                gpu.Render(camera,size,Color.Black,false,one,true);
                Check(gpu.Pick(p)==3 && Math.Abs(gpu.DepthAt(50,50))<.01,"hide front component and its depth");
                gpu.Render(camera,size,Color.Navy,false,new HashSet<long>());
                Check(gpu.Pick(p)==0 && gpu.DepthAt(50,50)==Single.MinValue && gpu.Image.GetPixel(50,50).ToArgb()==Color.Navy.ToArgb(),"empty layer clears previous frame");
            }
            camera=new RouteCamera(2,Math.PI,0){Left=81,Top=47,Scale=3};
            gpu.Render(camera,new Size(165,93),Color.Black,false);
            Check(gpu.Pick(new Point(81,47))==3 && gpu.Pick(new Point(165,47))==0 && gpu.Pick(new Point(-1,0))==0,
                "reverse side, resize and out of bounds");
            gpu.Render(camera,new Size(1600,1100),Color.Black,false);
            Check(gpu.Image.Size==new Size(1600,1100) && gpu.Pick(new Point(81,47))==3,"large single-sample target");
            Check(Math.Abs(gpu.DepthAt(81,47))<.01,"GPU single sample depth behind camera origin");
            gpu.Render(camera,new Size(165,93),Color.Black,false,new HashSet<long>{front});
            Check(Math.Abs(gpu.DepthAt(81,47)+12)<.01,"negative depth recovered after rotation and filter");
        }
        gpu.Dispose();
        Check(gpu.Image==null && gpu.Pick(Point.Empty)==0,"release preview resources once");
    }
    static void Drag(RouteView view,MouseButtons button,int dx,int dy) {
        int x=view.Width/2,y=view.Height/2;
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        foreach(string name in new[]{"OnMouseDown","OnMouseMove","OnMouseUp"}) {
            var args=new MouseEventArgs(button,1,x,y,0);
            typeof(RouteView).GetMethod(name,flags).Invoke(view,new object[]{args});
            if(name=="OnMouseDown"){x+=dx;y+=dy;}
        }
        view.Refresh();
    }
    static int[] ReadPreview(RouteView view) {
        using(var bitmap=new Bitmap(view.Width,view.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
            view.DrawToBitmap(bitmap,view.ClientRectangle);
            var data=bitmap.LockBits(view.ClientRectangle,System.Drawing.Imaging.ImageLockMode.ReadOnly,bitmap.PixelFormat);
            try {
                var pixels=new int[view.Width*view.Height];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
                return pixels;
            }finally{bitmap.UnlockBits(data);}
        }
    }
    static void TestDragLayers(RouteView view) {
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        view.Display(0,true,false,false);
        foreach(var button in new[]{MouseButtons.Right,MouseButtons.Left}) {
            var start=new MouseEventArgs(button,1,100,100,0);
            var end=new MouseEventArgs(button,1,111,102,0);
            typeof(RouteView).GetMethod("OnMouseDown",flags).Invoke(view,new object[]{start});
            typeof(RouteView).GetMethod("OnMouseMove",flags).Invoke(view,new object[]{end});
            var moving=ReadPreview(view);
            Check(moving.Contains(RouteView.AvailablePin.ToArgb()),"all points drawn while dragging "+button);
            typeof(RouteView).GetMethod("OnMouseUp",flags).Invoke(view,new object[]{end});
            Check(ReadPreview(view).SequenceEqual(moving),"no model or point layer switch on release "+button);
            view.Fit(0);view.Refresh();
        }
        view.Display(0,false,false,false);
    }
    static void TestDrag(RouteView view) {
        var start=Field<RouteCamera>(view,"camera");
        double tilt=Field<double>(view,"tilt");
        // A feature facing the user should follow horizontal drag on screen.
        var front=new XYZ(10*start.ZX,10*start.ZY,10*start.ZZ);
        Drag(view,MouseButtons.Left,30,0);
        var right=Field<RouteCamera>(view,"camera");
        Check(right.Map(front).X>right.Left && right.Scale==start.Scale && Field<double>(view,"tilt")==tilt,
            "drag right turns the visible face right without tilting or zooming");
        Drag(view,MouseButtons.Left,-60,0);
        var left=Field<RouteCamera>(view,"camera");
        Check(left.Map(front).X<left.Left,"drag left turns the visible face left");
        Drag(view,MouseButtons.Left,30,12);
        Check(Field<RouteCamera>(view,"camera").XX==start.XX && Field<double>(view,"tilt")>tilt,"vertical drag keeps its direction");
        Drag(view,MouseButtons.Right,12,-8);
        Check(Field<PointF>(view,"pan")==new PointF(12,-8),"right button still pans");
        view.Fit(2);Drag(view,MouseButtons.Left,-10,8);
        Check(Field<PointF>(view,"pan")==new PointF(-10,8),"flat view still pans with left button");
        view.Fit(0);view.Refresh();
    }
    static void TestConnections(RouteScene scene) {
        var a=scene.Ports[0];var b=scene.Ports[1];var c=scene.Ports[2];var d=scene.Ports[3];
        scene.Links.Add(new RouteLink{From=a,To=b,Number="200",Key="one"});
        scene.Links.Add(new RouteLink{From=c,To=d,Number="300",Key="two",Routed=true,Trace=new[]{c.Point,d.Point}});
        int reads=0;
        RouteDialog.PreviewProgress progress=null;
        Label renderer=null;
        scene.LoadModel=report=>{
            reads++;
            Check(progress.Visible && progress.Value==0 && !renderer.Visible,"show progress before model export");
            report("正在导出原模型",48);
            Check(progress.Value==48 && progress.Text.Contains("导出") &&
                progress.Parent.Controls.OfType<FlowLayoutPanel>().Single().Left>=progress.Right,
                "export progress fits left of the buttons");
            report("正在读取模型几何",88);
            Check(progress.Value==88 && progress.Text.Contains("几何"),"model read progress");
            var model=new RouteModel();
            model.Meshes.Add(new ModelMesh{Owner=1,Min=new XYZ(0,0,0),Max=new XYZ(10,10,0),Color=0x338899,
                Points=new[]{new ModelVertex(new Point3D()),new ModelVertex(new Point3D(10,0,0)),new ModelVertex(new Point3D(10,10,0))},
                Triangles=new[]{0,1,2}});
            return model;
        };
        using(var f=new RouteDialog("测试","A3",scene,false,false,(headers,rows)=>"")) {
            progress=Field<RouteDialog.PreviewProgress>(f,"progress");renderer=Field<Label>(f,"modelStatus");
            f.Show();Pump();
            var wires=Field<DataGridView>(f,"links");var points=Field<DataGridView>(f,"ports");
            var search=Field<TextBox>(f,"search");var display=Field<ComboBox>(f,"display");
            CheckInline(search,"清空");
            CheckInline(display,"定位","全图");
            var batch=Field<CheckBox>(f,"batch");var trace=Field<CheckBox>(f,"showTrace");
            var view=Field<RouteView>(f,"view");var local=Field<ComboBox>(f,"targetDirection");
            var gpu=Field<GpuRaster>(view,"gpu");
            Check(!progress.Visible && progress.Value==100 && renderer.Visible && renderer.Text.StartsWith(gpu==null?"CPU":"GPU"),
                "restore visible render backend after first frame");
            TestLayerButtons(f,view,display);
            TestDrag(view);
            TestDragLayers(view);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var startScale=Field<RouteCamera>(view,"camera").Scale;
            typeof(RouteView).GetField("azimuth",flags).SetValue(view,1.14);
            typeof(RouteView).GetMethod("Redraw",flags).Invoke(view,null);
            view.Refresh();
            Check(startScale>0 && Field<RouteCamera>(view,"camera").Scale==startScale,
                "orbit keeps zoom stable");
            typeof(RouteView).GetMethod("OnMouseWheel",flags).Invoke(view,
                new object[]{new MouseEventArgs(MouseButtons.None,0,view.Width/2,view.Height/2,120)});
            view.Refresh();
            Check(Field<RouteCamera>(view,"camera").Scale>startScale,"wheel still changes zoom");
            Pump();
            Check(!Field<bool>(view,"dirty"),"no timed redraw when motion stops");
            view.Fit(0);
            Check(wires.Visible && !points.Visible && !batch.Checked && !wires.Columns[0].Visible,"single connection by default");
            Check(f.Chosen.SequenceEqual(new[]{a,b}) && !trace.Enabled && f.Plan.CanCreate,"pair without checking two points");
            wires.CurrentCell=wires.Rows[1].Cells[2];
            Check(f.Chosen.SequenceEqual(new[]{c,d}) && trace.Enabled,"row switches both endpoints");
            trace.Checked=true;
            local.SelectedIndex=4;
            Check(f.Options.Individual.Single().Key==d.Key && f.Options.Direction(d)==-2 && d.Direction==2,"override applies only to target");
            Btn(f,"恢复原方向").PerformClick();
            Check(f.Options.Individual.Count==0,"reset exit overrides");
            search.Text="none";Check(f.Chosen.Count==0 && !f.Plan.CanCreate,"filter cannot leave a stale single link");
            search.Text="200";Check(f.Chosen.SequenceEqual(new[]{a,b}),"filter by number");
            Btn(f,"勾选可见").PerformClick();
            Check(batch.Checked && wires.Columns[0].Visible && f.Chosen.Count==2,"check visible switches to batch");
            search.Clear();Btn(f,"勾选可见").PerformClick();
            Check(f.Options.Connections.Count==2 && f.Plan.Paths.Count==2 && f.Plan.Lines.Count==2,"independent pair batch");
            search.Text="300";Check(f.Chosen.Count==4 && wires.Rows.Count==1,"batch retains hidden checks");
            Btn(f,"取消全部").PerformClick();
            Check(f.Chosen.Count==0 && !f.Plan.CanCreate,"no stale batch");
            batch.Checked=false;
            Check(f.Chosen.SequenceEqual(new[]{c,d}),"single mode follows visible row");
            for(int mode=0;mode<4;mode++) {display.SelectedIndex=mode;Btn(f,"定位").PerformClick();view.Refresh();}
            Check(reads==1,"orbit, fit and layer switches never re-export");
            Check(Field<GpuRaster>(view,"gpu")==gpu,"changing layers retains hardware buffers");
            Btn(f,"全图").PerformClick();Btn(f,"两端转到自由选点").PerformClick();
            Check(points.Visible && f.Chosen.SequenceEqual(new[]{c,d}),"pin mode carries only this pair");
            display.SelectedIndex=0;
            Btn(f,"取消全部").PerformClick();
            var pick=typeof(RouteDialog).GetMethod("Pick",BindingFlags.Instance|BindingFlags.NonPublic);
            pick.Invoke(f,new object[]{a});pick.Invoke(f,new object[]{d});
            Check(f.Chosen.SequenceEqual(new[]{a,d}) && f.Plan.CanCreate,"model pin selection");
            var target=points.Rows.Cast<DataGridViewRow>().Single(row=>row.Tag==d);
            Btn(f,"路径明细").PerformClick();
            foreach(int layer in new[]{0,3}) {
                display.SelectedIndex=layer;
                view.Fit(0);
                points.CurrentCell=target.Cells[1];
                typeof(DataGridView).GetMethod("OnCellClick",flags).Invoke(points,
                    new object[]{new DataGridViewCellEventArgs(1,target.Index)});
                view.Refresh();
                var at=Field<RouteCamera>(view,"camera").Map(d.Point);
                Check(view.Visible && Math.Abs(at.X-view.Width*.5)<.01 && Math.Abs(at.Y-view.Height*.5)<.01 &&
                    f.Chosen.SequenceEqual(new[]{a,d}),"single click locates only the current pin without changing checks");
            }
            display.SelectedIndex=0;view.Fit(0);
            f.Size=f.MinimumSize;Pump();
            foreach(var control in All(f).Where(x=>x.Visible && (x is Button || x is ComboBox || x is CheckBox)))
                Check(f.ClientRectangle.Contains(f.RectangleToClient(control.RectangleToScreen(control.ClientRectangle))),"small window "+control.Text);
            var reveal=Field<CheckBox>(f,"showHidden");
            Check(reveal.Parent.ClientRectangle.Contains(reveal.Bounds),"compact legend fits reveal option");
            f.Close();
        }
        scene.LoadModel=report=>{report("正在导出原模型",16);throw new InvalidDataException("test");};
        using(var f=new RouteDialog("测试","回退",scene,false,true,(headers,rows)=>"")) {
            progress=Field<RouteDialog.PreviewProgress>(f,"progress");renderer=Field<Label>(f,"modelStatus");
            f.Size=f.MinimumSize;
            f.Show();Pump();
            Check(!progress.Visible && progress.Value==16 && renderer.Visible && !f.UseWaitCursor &&
                Field<ComboBox>(f,"display").Text=="设备外框" && renderer.Text.Contains("未载入"),
                "clearly reported preview fallback");
            scene.LoadModel=report=>{
                Check(progress.Visible && progress.Value==0 && progress.Width>0 &&
                    progress.Right<=progress.Parent.Controls.OfType<FlowLayoutPanel>().Single().Left,
                    "retry resets progress and fits the minimum window");
                return new RouteModel{Meshes={new ModelMesh{Points=new ModelVertex[0],Triangles=new int[0]}}};
            };
            Field<ComboBox>(f,"display").SelectedIndex=1;Pump();
            Check(Field<ComboBox>(f,"display").Text=="原模型","retry model load");
            Check(!progress.Visible && progress.Value==100 && renderer.Visible && renderer.Text.Contains("CPU 兼容模式"),
                "unsupported model falls back without a dialog");
            f.Close();
        }
    }
    static void TestFieldButtons(){
        using(var f=ToolUi.Dialog("列宽",820,420)){
            var line=ToolUi.Buttons();line.FlowDirection=FlowDirection.LeftToRight;
            var value=new NumericUpDown{Width=78,DecimalPlaces=2};
            var settings=ToolUi.Btn("设置列与宽度");
            line.Controls.AddRange(new Control[]{value,settings});f.Controls.Add(line);
            settings.Click+=(s,e)=>ToolUi.Options("输出设置","",new ToolUi.Input("标题"),new ToolUi.Input("目录","","folder"));
            f.Show();Pump();
            CheckInline(value,settings.Text);
            Modal(settings,"输出设置",options=>{
                var folder=All(options).OfType<TextBox>().Last();
                CheckInline(folder,"浏览…");
                using(var larger=new Font(folder.Font.FontFamily,folder.Font.SizeInPoints+2)){
                    var height=folder.Height;
                    folder.Font=larger;
                    Check(folder.Height>height,"native edit tracks font size");
                    CheckInline(folder,"浏览…");
                    folder.Font=options.Font;
                }
                CheckInline(folder,"浏览…");
                Btn(options,"取消").PerformClick();
            });
            f.Close();
        }
    }
    static void TestPdfDialog(){
        var sheets=Enumerable.Range(0,7).Select(i=>new PdfPage{Index=i,Name="=测试+图纸/"+(i+1),
            Description="页名 "+(i+1),Key=new BookKey("测试",i>3?"原理图":"生产"),Current=i==1,Selected=i==0 || i==6}).ToArray();
        var plan=new PdfPlan("工程",Path.GetTempPath(),sheets);
        using(var f=new PdfOptionsDialog(plan)){
            f.Show();Pump();
            CheckFonts(f);
            var mode=Field<ComboBox>(f,"range");
            var grid=Field<DataGridView>(f,"grid");
            var search=Field<TextBox>(f,"search");
            var output=Field<Button>(f,"export");
            CheckInline(search,"清空");
            CheckInline(Field<TextBox>(f,"folder"),"选择目录…");
            Snapshot("PdfOptions",f);
            Check(grid.Rows.Count==7 && !grid.Columns[0].Visible && plan.Files().Length==1,"one merged book, all pages");
            mode.SelectedIndex=1;Check(grid.Rows.Count==2 && plan.Files().Length==2,"all books");
            Btn(f,"取消全部").PerformClick();Check(!output.Enabled,"refuse empty book selection");
            search.Text="生产";Btn(f,"勾选可见").PerformClick();Check(plan.Files().Single().Pages.Length==4,"only filtered book selected");
            search.Text="原理图";Check(Field<Label>(f,"stats").Text.Contains("隐藏的 1 册"),"hidden book count");
            mode.SelectedIndex=2;
            Check(plan.Files().Single().Pages.Select(p=>p.Index).SequenceEqual(new[]{0,6}),"selection from navigator");
            Btn(f,"仅当前页").PerformClick();Check(plan.Files().Single().Pages.Single().Index==1,"only current page");
            Btn(f,"导航器所选").PerformClick();search.Text="页名 2";
            Btn(f,"勾选可见").PerformClick();Check(plan.Files().Single().Pages.Length==3,"selected pages survive search");
            grid.Rows[0].Cells[0].Value=false;
            Check(plan.Files().Single().Pages.Length==2,"remove one visible page");
            Field<TextBox>(f,"folder").Text=@"..\invalid";Check(!output.Enabled,"reject nonabsolute folder");
            Field<TextBox>(f,"folder").Text=Path.GetTempPath();
            Field<TextBox>(f,"name").Text="成品_{工程}";
            Field<CheckBox>(f,"timestamp").Checked=false;
            Field<ComboBox>(f,"color").SelectedIndex=1;
            f.Size=f.MinimumSize;Pump();
            foreach(var control in All(f).Where(x=>x.Visible && (x is Button || x is ComboBox)))
                Check(f.ClientRectangle.Contains(f.RectangleToClient(control.RectangleToScreen(control.ClientRectangle))),"PDF compact "+control.Text);
            output.PerformClick();
            Check(f.DialogResult==DialogResult.OK && plan.Color==PdfColor.Gray && plan.Preview(plan.Files().Single())=="成品_工程.pdf","PDF output choices");
            f.Close();
        }
    }
    static void TestStopRoute(bool titleBar) {
        var job=new JobStatus();
        var scene=new RouteScene();
        int owner=Environment.CurrentManagedThreadId;
        bool observed=false;
        scene.LoadModel=report=>{
            report("正在导出原模型",16);
            var clock=Stopwatch.StartNew();
            while(!job.Stopping && clock.ElapsedMilliseconds<3000)System.Threading.Thread.Sleep(15);
            observed=job.Stopping && owner==Environment.CurrentManagedThreadId;
            job.Check();
            return null;
        };
        var result=CommandHost.Show(host=>{
            using(var timer=new Timer{Interval=150})
            using(var dlg=new RouteDialog("测试","关闭",scene,false,true,(headers,rows)=>"",null,host,job)){
                int ticks=0;
                timer.Tick+=(s,e)=>{
                    if(job.Percent==16 || ++ticks>30){
                        timer.Stop();
                        Check(Field<TextBox>(dlg,"search").Enabled && Field<RouteView>(dlg,"view").Enabled &&
                            !Field<Button>(dlg,"apply").Enabled,"model export leaves search and orbit usable, generation disabled");
                        if(titleBar)dlg.Close();else Btn(dlg,"关闭").PerformClick();
                        Check(job.Stopping,"close request latched synchronously");
                    }
                };
                dlg.Shown+=(s,e)=>timer.Start();
                return dlg.ShowDialog();
            }
        });
        Check(result==DialogResult.Cancel && observed,"route close signaled before native work returns "+titleBar);
    }
    static void TestProgressService() {
        var idle=new NativeProgress();
        var job=new JobStatus();
        var steps=new List<int>();
        var task=new NativeProgress("测试导出",job,steps.Add);
        string serviceName="",taskName="";int ordinal=0;bool offline=false;
        Check(idle.OnRegister(ref serviceName,ref ordinal,ref offline) &&
              task.OnRegister(ref taskName,ref ordinal,ref offline) &&
              !String.IsNullOrEmpty(taskName) && !String.Equals(serviceName,taskName,StringComparison.OrdinalIgnoreCase),
              "an export cannot replace the EPLAN progress service");
        idle.SetProgressStep(1,95);
        task.SetProgressStep(2,90);
        task.SetProgressStep(1,20);
        task.SetProgressStep(1,15);
        task.SetProgressStep(1,60);
        job.Stop();
        task.ResetCanceled();
        task.SetProgressStep(1,100);
        Check(steps.SequenceEqual(new[]{20,60}),"only increasing top-level progress until cancellation");
        Check(task.CancelPressed() && !idle.CancelPressed(),"cancel belongs only to the active export");
        bool started=false;
        try{task.Run(()=>started=true);Check(false,"canceled export started");}
        catch(OperationCanceledException){Check(!started,"cancellation before native work");}
        var next=new NativeProgress("再次导出",new JobStatus(),steps.Add);
        next.SetProgressStep(1,10);
        Check(!next.CancelPressed() && steps.SequenceEqual(new[]{20,60,10}),"a later export starts cleanly");
    }
    static void TestHost() {
        int command=Environment.CurrentManagedThreadId;
        Check(CommandHost.Run("测试",state=>Environment.CurrentManagedThreadId)==command,"operation stays on command thread");
        Check(CommandHost.Run("慢任务测试",state=>{
            state.Report("核对未接针脚",57);
            System.Threading.Thread.Sleep(340);
            return Environment.CurrentManagedThreadId;
        })==command,"delayed progress window returns the result to the same thread");
        try{
            CommandHost.Run<int>("异常测试",state=>{throw new InvalidOperationException("original");});
            Check(false,"lost quick failure");
        }catch(InvalidOperationException ex){Check(ex.Message=="original","quick failure is not wrapped in AggregateException");}
        bool canceled=CommandHost.Show(host=>{
            int ui=Environment.CurrentManagedThreadId;
            bool ok=false;
            var state=new JobStatus();
            state.Report("核对未接针脚  152 / 272 个元件",57);
            using(var timer=new Timer{Interval=135})
            using(var window=new JobDialog("接口管理器",state)){
                timer.Tick+=(s,e)=>{
                    timer.Stop();
                    Check(Field<Label>(window,"duration").Text.StartsWith("57%") &&
                        Field<Label>(window,"message").Text.Contains("152 / 272") &&
                        Field<ProgressBar>(window,"bar").Value==57,"live progress count and percentage");
                    Snapshot("InterfaceProgress",window);
                    Btn(window,"取消任务").PerformClick();
                };
                window.Shown+=async (s,e)=>{
                    CheckFonts(window);
                    timer.Start();
                    var seen=await host.Call(()=>{
                        var clock=Stopwatch.StartNew();
                        while(!state.Stopping && clock.ElapsedMilliseconds<2600)System.Threading.Thread.Sleep(10);
                        return Environment.CurrentManagedThreadId==command && state.Stopping;
                    });
                    ok=seen && ui!=command && ui==Environment.CurrentManagedThreadId && window.Visible &&
                       !Btn(window,"正在停止").Enabled;
                    window.Finish();
                };
                window.ShowDialog();
            }
            return ok;
        });
        Check(canceled,"close captured during blocked command, waits for cleanup");
        bool persisted=false;
        try{
            CommandHost.Run("设置检查",state=>{
                state.Stop();
                CommandHost.FinishSettings(()=>persisted=true);
                return true;
            });
            Check(false,"settings started after cancel");
        }catch(OperationCanceledException){Check(!persisted,"cancel before settings import");}
        try{
            CommandHost.Run("设置检查",state=>{
                CommandHost.FinishSettings(()=>{state.Stop();CommandHost.Checkpoint();persisted=true;});
                CommandHost.Checkpoint();
                return true;
            });
            Check(false,"cancel lost after settings import");
        }catch(OperationCanceledException){Check(persisted,"settings import completes with its fields");}
        try{CommandHost.Run<int>("测试",state=>{state.Stop();state.Check();return -1;});Check(false,"canceled result");}
        catch(OperationCanceledException){Check(true,"cancel returns to original caller");}
    }
    static void TestNavigation(){
        var a=new JumpTarget("a","A","图纸","=测试/1","端子 1");
        var b=new JumpTarget("b","B","三维","柜体","端子 2");
        var report=new AuditReport("测试","test.elk");
        var group=report.Review("连接","测试行","当前工程","行","核对端点","线号","设备");
        group.Add("112","相同").At(a);
        group.Add("12","相同").At(b);
        group.Add("13","两个对象").At(a,a,b);
        group.Add("14","无对象");
        var items=Enumerable.Range(0,14).Select(i=>new JumpTarget("key"+i,"page","设备","图纸","对象 #"+i)).ToArray();
        group.Add("15","多个对象").At(items);
        JumpTarget chosen=null;
        using(var window=new AuditDialog(report,x=>chosen=x)){
            window.Show();Pump();
            Field<TextBox>(window,"search").Text="15";
            Modal(Field<Button>(window,"locate"),"选择定位对象",d=>{
                var grid=All(d).OfType<DataGridView>().Single();
                var search=All(d).OfType<TextBox>().Single();
                CheckInline(search,"清空");
                search.Text="不存在";
                Check(grid.CurrentRow==null && !Btn(d,"定位").Enabled,"no fallback on filtered targets");
                search.Text="对象 #11";
                Check(grid.CurrentRow!=null && grid.CurrentRow.Index==11 && grid.SelectedRows.Count==1,"retain original row index");
                Btn(d,"定位").PerformClick();
            });
            Check(chosen==items[11],"navigate to the filtered object");
            window.Close();
        }
        chosen=null;
        using(var window=new AuditDialog(report,x=>chosen=x)){
            window.Show();Pump();
            CheckFonts(window);
            CheckAuditTypeface(window);
            CheckInline(Field<TextBox>(window,"search").Parent,"清空");
            Snapshot("Audit",window);
            var search=Field<TextBox>(window,"search");
            var table=Field<DataGridView>(window,"detail");
            var locate=Field<Button>(window,"locate");
            search.Text="14";Check(!locate.Enabled,"no location for global issue");
            search.Text="13";Check(locate.Enabled && locate.Text=="选择定位","choose precise target");
            Modal(locate,"选择定位对象",d=>{
                var choices=All(d).OfType<DataGridView>().Single();
                Check(choices.Rows.Count==2,"coalesce repeated identities");Btn(d,"取消").PerformClick();
            });
            Check(window.Visible && chosen==null,"cancelled target retains report");
            search.Text="12";Check(table.Rows.Count==1 && locate.Enabled,"filtered issue can be located");
            locate.PerformClick();Check(chosen==b,"filtered row opens matching identity");
            window.Close();
        }
        var review=new LabelReview();
        review.Rows.Add(new LabelReview.Entry{State=LabelReview.Skipped,Reason="视图边界",Tag="T1",Device="A-T1",View="正视 - 1",Points=new[]{a}});
        review.Rows.Add(new LabelReview.Entry{State=LabelReview.Skipped,Reason="视图边界",Tag="T1",Device="B-T1",View="右视 - 2",Points=new[]{b}});
        chosen=null;
        using(var dlg=review.Dialog("布局图","只读",a,x=>chosen=x)){
            dlg.Show();Pump();
            CheckFonts(dlg);
            var table=All(dlg).OfType<DataGridView>().Single();
            var search=All(dlg).OfType<TextBox>().Single(t=>!t.Multiline);
            search.Text="B-T1";
            Check(table.Rows.Count==1,"label search");
            typeof(DataGridView).GetMethod("OnCellDoubleClick",BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(table,new object[]{new DataGridViewCellEventArgs(1,0)});
            Check(chosen==b,"double click exact projection, not short tag");
            dlg.Close();
        }
    }
    [STAThread]
    public static int Main(string[] args){
        string sdk=Path.GetFullPath(args.Single());
        Environment.SetEnvironmentVariable("PATH",sdk+";"+Environment.GetEnvironmentVariable("PATH"));
        AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{string file=Path.Combine(sdk,new AssemblyName(e.Name).Name+".dll");return File.Exists(file)?Assembly.LoadFrom(file):null;};
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try{
            TestEdz();
            TestDesign();
            TestProgressService();TestHost();TestNavigation();TestFieldButtons();TestPdfDialog();TestRailDialogs();TestStopRoute(false);TestStopRoute(true);
            using(var title=ToolUi.Dialog(ToolUi.Caption("Y044","检查标注","选择模型视图页"),820,500))
                Check(title.Text=="ZBPlugins - Y044 - 检查标注 - 选择模型视图页","dialog title separators");
            var scene=new RouteScene();
            for(int i=0;i<6;i++){
                var box=new Body(i,"XT"+(i+1),new XYZ(50*i,0,0),new XYZ(50*i+15,20,25));
                scene.Bodies.Add(box);
                scene.Ports.Add(new Port{Key=i+"/0",Name=box.Label,Pin="1",Owner=box,Point=new XYZ(50*i+5,20,10),Direction=2,Normal=2});
            }
            Test(scene,true,true);Test(scene,true,false);Test(new RouteScene(),false,false);
            TestWriteFailure(scene);TestCrossings();TestModel();TestConnections(scene);TestMountSwitch(scene);
            Console.WriteLine("ZBPlugins desktop dialog tests passed: "+checks);return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
