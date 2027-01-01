using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins;
using ZBPlugins.Wiring;

internal static partial class RouteDialogTests {
    static int[] PaintLines(RouteStrokes lines,Size size) {
        using(var image=new Bitmap(size.Width,size.Height)) {
            using(var g=Graphics.FromImage(image))lines.Draw(g);
            return Enumerable.Range(0,size.Width*size.Height).Select(i=>image.GetPixel(i%size.Width,i/size.Width).ToArgb()).ToArray();
        }
    }
    static void TestOcclusion(RouteCamera camera,Func<int,int,float> surface,string name) {
        var size=new Size(100,100);
        var lines=new RouteStrokes();
        // Front plate at z=4, rear at z=0, camera looks down -Z. Both
        // providers must return scaled world depth, not post-projection Z.
        Check(Math.Abs(surface(50,50)-8)<.01 && surface(0,0)==Single.MinValue &&
            surface(-1,10)==Single.MinValue,name+" model depth convention");
        var a=new XYZ(-20,0,2);var b=new XYZ(20,0,2);
        foreach(var ink in new[]{RouteStrokes.Existing,RouteStrokes.Trace,RouteStrokes.Fresh,
            RouteStrokes.Reused,RouteStrokes.Lead,RouteStrokes.Other}) {
            lines.Begin(camera,size,surface,false);
            lines.Line(a,b,ink);
            var solid=PaintLines(lines,size);
            Check(solid[5012]!=0 && solid[5050]==0 && solid[5087]!=0 &&
                !lines.Visible(new XYZ(0,0,2)) && lines.Visible(new XYZ(0,0,4)),name+" middle of a run hidden "+ink.Priority);
            lines.Begin(camera,size,surface,true);
            lines.Line(a,b,ink);
            var ghost=PaintLines(lines,size);
            var covered=ghost.Skip(5040).Take(20).Select(value=>(int)((uint)value>>24)).ToArray();
            Check(covered.Min()==0 && covered.Max()>0 && covered.Max()<150 && ghost[5012]==solid[5012],
                name+" dotted hidden portion without changing visible parts "+ink.Priority);
        }
        lines.Begin(camera,size,surface,true);
        lines.Line(a,b,new RouteStrokes.Ink(RouteStrokes.Fresh.Color,1.9f,6,emphasize:true));
        var active=PaintLines(lines,size).Skip(5040).Take(20).Select(value=>(int)((uint)value>>24)).ToArray();
        Check(active.Min()==0 && active.Max()>220,name+" active wire remains identifiable as a bright dashed run inside a duct");
        lines.Begin(camera,size,surface,false);
        lines.Line(new XYZ(-20,0,-4),new XYZ(20,0,12),RouteStrokes.Trace);
        var changing=PaintLines(lines,size);
        Check(changing[5042]==0 && changing[5061]!=0,name+" depth interpolated within diagonal trace");
        lines.Begin(camera,size,surface,false);
        lines.Line(new XYZ(0,0,5),new XYZ(0,0,-5),RouteStrokes.Fresh);
        Check(PaintLines(lines,size)[5050]==RouteStrokes.Fresh.Color.ToArgb(),name+" end-on segment uses its nearer end");
        lines.Begin(camera,size,null,false);
        lines.Line(a,b,RouteStrokes.Fresh);
        Check(PaintLines(lines,size)[5050]==RouteStrokes.Fresh.Color.ToArgb(),name+" paths only ignores old surfaces");
        lines.Begin(camera,size,null,false);
        Check(PaintLines(lines,size).All(v=>v==0),name+" empty layer clears previous frame");
    }
    static void TestCrossings() {
        var lines=new RouteStrokes();
        var size=new Size(121,121);
        Func<double,int,bool,int[]> draw=(yaw,z,swap)=>{
            var camera=new RouteCamera(2,yaw,0){Left=60.5f,Top=60.5f,Scale=1};
            lines.Begin(camera,size,null,false);
            Action green=()=>lines.Line(new XYZ(-50,0,z),new XYZ(50,0,z),RouteStrokes.Existing);
            Action blue=()=>lines.Line(new XYZ(0,-50,0),new XYZ(0,50,0),RouteStrokes.Fresh);
            if(swap){green();blue();}else{blue();green();}
            return PaintLines(lines,size);
        };
        int center=121*60+60;
        var face=draw(0,15,false);var back=draw(Math.PI,15,false);
        Check(face.SequenceEqual(draw(0,15,true)) && back.SequenceEqual(draw(Math.PI,15,true)),
            "crossings independent of draw order on both sides");
        Check(face[center]==RouteStrokes.Existing.Color.ToArgb() && back[center]==RouteStrokes.Fresh.Color.ToArgb(),
            "turning the camera swaps crossing order");
        Check(face[center+2*121]!=RouteStrokes.Fresh.Color.ToArgb() && face[center+5*121]==RouteStrokes.Fresh.Color.ToArgb(),
            "near stroke rim separates the rear line");
        Check(face[center+3*121]==0 && back[center+4]==0,"rear route stops on both sides of a near crossing");
        Check(draw(0,0,true)[center]==RouteStrokes.Fresh.Color.ToArgb() && draw(0,0,false)[center]==RouteStrokes.Fresh.Color.ToArgb(),
            "coincident geometry keeps active color");
        lines.Begin(new RouteCamera(2,0,0){Left=60.5f,Top=60.5f},size,null,false);
        lines.Line(new XYZ(-55,0,0),new XYZ(55,0,0),RouteStrokes.Fresh);
        lines.Line(new XYZ(0,-55,0),new XYZ(0,55,0),RouteStrokes.Fresh);
        var same=PaintLines(lines,size);
        Check(same[center+2]==RouteStrokes.Fresh.Color.ToArgb(),"junction at the same depth is continuous");
        var context=new[]{new Run3D(new XYZ(-50,-15,-60),new XYZ(50,-15,-60)),
            new Run3D(new XYZ(-50,15,60),new XYZ(50,15,60))};
        foreach(double yaw in new[]{0d,Math.PI}){
            lines.Begin(new RouteCamera(2,yaw,0){Left=60.5f,Top=60.5f},size,null,false);
            lines.ExistingRuns(context);
            var drawn=PaintLines(lines,size);
            int left=Color.FromArgb(drawn[center-121*15]).G,right=Color.FromArgb(drawn[center+121*15]).G;
            Check((yaw==0?left-right:right-left)>40,"context depth contrast reverses with camera");
        }
        lines.Begin(new RouteCamera(2,0,0){Left=11.5f,Top=11.5f,Scale=50},new Size(23,23),null,false);
        lines.Line(new XYZ(-10000,-10000,0),new XYZ(10000,10000,0),RouteStrokes.Reused);
        var zoomed=PaintLines(lines,new Size(23,23));
        Check(zoomed[22]!=0 && zoomed[22*23]!=0 && zoomed[11*23+11]!=0 && zoomed[0]==0 && zoomed.Last()==0,
            "clipped diagonal after resize, full bounds and no ghosts");
        var small=new Size(23,23);
        lines.Begin(new RouteCamera(2,0,0){Scale=900},small,(x,y)=>{throw new Exception("off-screen depth lookup");},true);
        foreach(int sign in new[]{-1,1}) {
            lines.Line(new XYZ(10000000*sign,0,0),new XYZ(10000000*sign,5,0),RouteStrokes.Fresh);
            lines.Line(new XYZ(0,10000000*sign,0),new XYZ(5,10000000*sign,0),RouteStrokes.Fresh);
        }
        Check(PaintLines(lines,small).All(v=>v==0),"extreme pan and zoom skip distant manual points safely");
    }
    static void TestPinDepth(RouteModel model) {
        var scene=new RouteScene();
        foreach(var mesh in model.Meshes) {
            var body=new Body(mesh.Owner,"part",mesh.Min,mesh.Max);
            scene.Bodies.Add(body);
            scene.Ports.Add(new Port{Key="P"+mesh.Owner,Pin="1",Name=body.Label,Point=new XYZ(0,0,0),Owner=body,Normal=2});
        }
        var rear=scene.Ports[0];var recessed=scene.Ports[1];
        using(var view=new RouteView(scene)) {
            view.Size=new Size(360,200);
            view.SetModel(model);
            view.Preview(new[]{rear},new RoutePlan(),new RouteOptions(),null,rear,scene.Ports);
            view.Fit(2);ReadPreview(view);
            Check(view.PinHidden(rear) && !view.PinHidden(recessed),"another part occludes a pin but its own housing does not");
            view.Display(0,true,false,false);ReadPreview(view);
            var projected=Point.Round(Field<RouteCamera>(view,"camera").Map(rear.Point));
            Check(view.Nearest(projected)==recessed,"overlapping ports prefer the visible device");
            view.Preview(new[]{rear},new RoutePlan(),new RouteOptions(),null,rear,new[]{rear});
            ReadPreview(view);
            Check(view.Nearest(projected)==rear,"a hidden port remains pickable when visible neighbors are filtered out");
            view.Display(3,true,false,false);ReadPreview(view);
            Check(!view.PinHidden(rear),"isolating a rear device removes its cover");
            view.Display(2,true,false,false);ReadPreview(view);
            Check(!view.PinHidden(recessed) && !view.PinHidden(rear),"no stale hidden pin after switching to paths only");
        }
    }
    static void TestLayerButtons(RouteDialog dialog,RouteView view,ComboBox display) {
        var hidden=Field<CheckBox>(dialog,"showHidden");
        var existing=Field<CheckBox>(dialog,"showExisting");
        Check(hidden.Visible && hidden.Enabled && !hidden.Checked,"model occlusion is the default");
        hidden.Checked=true;existing.Checked=true;view.Refresh();
        Check(Field<bool>(view,"showHidden") && Field<bool>(view,"showExisting"),"hidden and existing layers independent");
        display.SelectedIndex=2;view.Refresh();
        Check(!hidden.Enabled && hidden.Checked,"remember but disable the hidden option without the model");
        display.SelectedIndex=0;view.Refresh();
        Check(hidden.Enabled && hidden.Checked,"restore reveal option with solid model");
        hidden.Checked=false;existing.Checked=false;
    }
}
