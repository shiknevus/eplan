using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed partial class RouteView {
        WireRun traced,was;
        WireRun[] background=new WireRun[0];
        readonly HashSet<long> wireBodies=new HashSet<long>();
        readonly HashSet<long> ducts=new HashSet<long>();
        static readonly RouteStrokes.Ink DuctOutline=new RouteStrokes.Ink(Color.FromArgb(208,196,144,255),.95f,1,8,4);
        static readonly RouteStrokes.Ink EndOutline=new RouteStrokes.Ink(Color.FromArgb(215,80,216,177),.9f,1);
        bool diameter;
        XYZ? marker;
        internal event Action<WireRun> TracePicked;
        internal void TraceTargets(IEnumerable<WireRun> rows){
            wireBodies.Clear();
            foreach(var w in rows){
                if(w.Source!=0)wireBodies.Add(w.Source);
                if(w.Destination!=0)wireBodies.Add(w.Destination);
                foreach(var node in w.Nodes)if(node.Parent!=0)wireBodies.Add(node.Parent);
            }
        }
        internal void Trace(WireRun row,WireRun original,WireRun[] context,bool actual,Port[] available){
            traced=row;was=original;background=context;diameter=actual;marker=null;
            ducts.Clear();
            if(row!=null)ducts.UnionWith(row.Nodes.Where(n=>n.Duct && n.Parent>0).Select(n=>n.Parent));
            var ends=row==null?new Port[0]:new[]{row.A,row.B}.Where(p=>p!=null).Distinct().ToArray();
            var empty=new RoutePlan{Normal=front};
            var link=row==null?null:row.Link;
            Preview(ends,empty,null,link,ends.Length==1?ends[0]:null,available);
            if(frame.Count==0 && row!=null && row.Points.Length>0)Frame(true);
        }
        internal void Mark(XYZ? point,bool locate=false){
            marker=point;
            if(locate && point.HasValue){
                frame.Clear();frame.AddRange(Corners(new Body(0,"",point.Value,point.Value).Inflate(45)));
                located=false;zoom=1;fitScale=0;pan=PointF.Empty;Redraw();
            }else Invalidate();
        }
        void DrawInspection(Graphics g){
            if(!marker.HasValue)return;
            var pt=camera.Map(marker.Value);
            using(var edge=new Pen(Color.FromArgb(25,24,24),5))
            using(var pen=new Pen(Color.FromArgb(255,106,73),2.8f)){
                g.DrawEllipse(edge,pt.X-10,pt.Y-10,20,20);
                g.DrawEllipse(pen,pt.X-10,pt.Y-10,20,20);
            }
        }
        bool IsShown(Body b){
            return (display!=3 || selected.Count==0 || selected.Contains(b.Id)) &&
                (display!=5 || wireBodies.Count==0 || wireBodies.Contains(b.Id)) &&
                (display!=4 || !scene.Enclosures.Contains(b.Id));
        }
        // With the detailed model still loading, intersect the orthographic
        // ray with the same boxes that were drawn. A projected rectangle
        // alone includes dead corners in a rotated view.
        internal long PickBox(Point mouse){
            if(camera.Scale<=0 || wireBodies.Count==0 || display==2 || dirty)return 0;
            double u=(mouse.X-camera.Left)/camera.Scale,v=(mouse.Y-camera.Top)/camera.Scale;
            double best=Double.NegativeInfinity;
            long result=0;
            foreach(var body in scene.Bodies){
                if(!wireBodies.Contains(body.Id) || !IsShown(body))continue;
                double far=Double.NegativeInfinity,near=Double.PositiveInfinity;
                for(int k=0;k<3;k++){
                    double center=k==0?camera.XX*u+camera.YX*v:k==1?camera.XY*u+camera.YY*v:camera.XZ*u+camera.YZ*v;
                    double axis=k==0?camera.ZX:k==1?camera.ZY:camera.ZZ;
                    if(Math.Abs(axis)<1e-7){
                        if(center<body.Lo[k] || center>body.Hi[k]){near=Double.NegativeInfinity;break;}
                        continue;
                    }
                    double a=(body.Lo[k]-center)/axis,b=(body.Hi[k]-center)/axis;
                    far=Math.Max(far,Math.Min(a,b));near=Math.Min(near,Math.Max(a,b));
                    if(near<far)break;
                }
                if(near>=far && near>best){best=near;result=body.Id;}
            }
            return result;
        }
        void DrawTraces(){
            if(display!=2)foreach(var body in scene.Bodies){
                if(!IsShown(body))continue;
                bool duct=ducts.Contains(body.Id);
                if(!duct && !selected.Contains(body.Id))continue;
                var corners=Corners(body).ToArray();
                for(int i=0;i<8;i++)for(int bit=1;bit<=4;bit*=2)
                    if((i&bit)==0)strokes.Line(corners[i],corners[i+bit],duct?DuctOutline:EndOutline);
            }
            foreach(var other in background)if(other!=traced && other.Id>0)DrawTrace(other,0);
            if(was!=null)DrawTrace(was,1);
            DrawTrace(traced,traced.Id==0?3:2);
        }
        float Radius(WireRun r){
            return Math.Max(.75f,(float)(camera.Scale*r.Diameter/2));
        }
        void DrawTrace(WireRun r,int level) {
            if(r.Points.Length<2)return;
            bool actual=diameter && r.Diameter>0 && (level==2 || level==0);
            var ink=level==3?new RouteStrokes.Ink(PluginTheme.Warning,2,5,4,2):level==1?RouteStrokes.Trace:
                new RouteStrokes.Ink(level==0?Color.FromArgb(155,166,184,204):NewLine,
                    actual?Radius(r):level==2?1.9f:.85f,level==2?6:1,round:actual,emphasize:level==2);
            for(int i=1;i<r.Points.Length;i++)strokes.Line(r.Points[i-1],r.Points[i],ink);
        }
        // Click on an actual visible polyline, not its bounding box. Sort
        // coincident traces deterministically so another click cycles the core.
        internal WireRun[] HitTraces(Point mouse){
            if(traced==null || camera.Scale<=0 || dirty)return new WireRun[0];
            var hits=new List<Tuple<WireRun,double,float>>();
            foreach(var w in background.Concat(new[]{traced}).Distinct()){
                double nearest=diameter && w.Diameter>0?Math.Max(5,Radius(w)+2):5;
                float frontZ=Single.NegativeInfinity;
                for(int i=1;i<w.Points.Length;i++){
                    var start=w.Points[i-1];var end=w.Points[i];
                    var a=camera.Map(start);var b=camera.Map(end);
                    double dx=b.X-a.X,dy=b.Y-a.Y,len=dx*dx+dy*dy;
                    double t=len<1e-8?(camera.Depth(start)>camera.Depth(end)?0:1):
                        Math.Max(0,Math.Min(1,((mouse.X-a.X)*dx+(mouse.Y-a.Y)*dy)/len));
                    double x=a.X+t*dx-mouse.X,y=a.Y+t*dy-mouse.Y,d=Math.Sqrt(x*x+y*y);
                    if(d>nearest+.001)continue;
                    var point=new XYZ(start.X+(end.X-start.X)*t,start.Y+(end.Y-start.Y)*t,start.Z+(end.Z-start.Z)*t);
                    if(!showHidden && !strokes.Visible(point))continue;
                    float z=camera.Depth(point);
                    if(d<nearest-.001 || z>frontZ){nearest=d;frontZ=z;}
                }
                if(!Single.IsNegativeInfinity(frontZ))hits.Add(Tuple.Create(w,nearest,frontZ));
            }
            return hits.OrderBy(x=>Math.Round(x.Item2,1)).ThenByDescending(x=>x.Item3).ThenBy(x=>x.Item1.Id).Select(x=>x.Item1).ToArray();
        }
        bool SelectTrace(Point mouse){
            if(TracePicked==null || traced==null)return false;
            var hits=HitTraces(mouse);
            if(hits.Length==0)return false;
            int at=Array.IndexOf(hits,traced);
            TracePicked(hits[(at+1)%hits.Length]);return true;
        }
    }
}
