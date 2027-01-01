using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    // The view uses value snapshots only. All camera operations are local.
    internal sealed partial class RouteView : Control {
        readonly RouteScene scene;
        readonly ModelRaster raster=new ModelRaster();
        readonly RouteStrokes strokes=new RouteStrokes();
        readonly List<Rectangle> labels=new List<Rectangle>();
        readonly List<XYZ> all=new List<XYZ>(),frame=new List<XYZ>();
        readonly HashSet<Port> connected=new HashSet<Port>();
        readonly HashSet<long> selected=new HashSet<long>();
        internal event Action<Port> Picked;
        internal event Action<long> DevicePicked;
        internal event Action<string,string> RendererChanged;
        internal static readonly Color NewLine=RouteStrokes.Fresh.Color;
        internal static readonly Color Reused=RouteStrokes.Reused.Color;
        internal static readonly Color ExistingLine=RouteStrokes.Existing.Color;
        internal static readonly Color AvailablePin=Color.FromArgb(182,229,244);
        internal static readonly Color Arrow=Color.FromArgb(255,70,69);
        internal static readonly Color WireColor=RouteStrokes.Trace.Color;
        static readonly Color[] AxisColors={Color.FromArgb(250,122,108),Color.FromArgb(140,209,121),Color.FromArgb(111,180,255)};
        readonly int front;
        RouteModel model;
        GpuRaster gpu;
        bool useCpu;
        RouteCamera camera;
        RouteOptions options;
        RoutePlan plan;
        IList<Port> pins=new Port[0],targets=new Port[0];
        Port highlight,hover;
        RouteLink current;
        int view,display;
        bool showPins,showExisting,showTrace,showHidden,dirty=true,pathsDirty=true,dragging,located;
        double azimuth=.36,tilt=.23;
        float zoom=1,fitScale;
        PointF pan;
        Point drag,pressed;
        long hoverOwner;
        internal RouteView(RouteScene source) {
            scene=source;Dock=DockStyle.Fill;Margin=Padding.Empty;BackColor=Color.FromArgb(41,41,41);
            DoubleBuffered=true;ResizeRedraw=true;TabStop=true;
            AccessibleName="三维设备与出线方向";
            var hardware=scene.Ports.Where(p=>p.Owner!=null).ToArray();
            front=hardware.Length>0?RoutePlanner.Plane(hardware):1;
            foreach(var link in scene.Links){connected.Add(link.From);connected.Add(link.To);}
            foreach(var b in scene.Bodies){all.Add(b.Lo);all.Add(b.Hi);}
            if(all.Count==0)all.AddRange(scene.Ports.Select(p=>p.Point));
            MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left)Fit(view);};
        }
        internal void SetModel(RouteModel value) {
            if(gpu!=null){gpu.Dispose();gpu=null;}
            useCpu=false;model=value;Redraw();
        }
        internal void Display(int mode,bool points,bool previous,bool trace,bool hidden=false) {
            if(mode!=display) {
                bool reframe=mode==3 || display==3 || mode==5 || display==5;
                display=mode;dirty=true;
                if(reframe && plan!=null)Frame(located && (highlight!=null || current!=null));
            }
            if(showExisting!=previous || showTrace!=trace || showHidden!=hidden)pathsDirty=true;
            showPins=points;showExisting=previous;showTrace=trace;showHidden=hidden;Invalidate();
        }
        internal void Preview(IList<Port> points,RoutePlan result,RouteOptions settings,RouteLink link,
            Port focus,IList<Port> selectable) {
            bool initial=plan==null || frame.Count==0;
            bool newPair=link!=null && current!=link;
            if(view==1 && plan!=null && plan.Normal!=result.Normal)dirty=true;
            plan=result;pins=points;options=settings;current=link;highlight=focus;targets=selectable;
            pathsDirty=true;
            var owners=new HashSet<long>(points.Where(p=>p.Owner!=null).Select(p=>p.Owner.Id));
            if(link!=null) {
                if(link.From.Owner!=null)owners.Add(link.From.Owner.Id);
                if(link.To.Owner!=null)owners.Add(link.To.Owner.Id);
            }
            if(focus!=null && focus.Owner!=null)owners.Add(focus.Owner.Id);
            bool changed=!owners.SetEquals(selected);
            selected.Clear();selected.UnionWith(owners);
            hover=null;hoverOwner=0;
            if(initial || (all.Count==0 && !located))Frame(false);
            else if(display==3 && changed)Frame(located && (link!=null || focus!=null));
            else if(located && newPair)Frame(true);
            Invalidate();
        }
        void Redraw() {
            dirty=true;
            Invalidate();
        }
        internal void Fit(int mode) {
            view=mode;azimuth=.36;tilt=.23;
            Frame(false);
        }
        internal void Locate(){Frame(true);}
        void Frame(bool local) {
            located=local;
            bool pinOnly=local && current==null && highlight!=null;
            var points=new List<XYZ>();
            if(!local) {
                if(display==3 && selected.Count>0 || display==5 && wireBodies.Count>0) {
                    foreach(var body in scene.Bodies.Where(IsShown)){points.Add(body.Lo);points.Add(body.Hi);}
                    if(display==5 && traced!=null)points.AddRange(traced.Points);
                }else points.AddRange(all);
            }
            if(local && current!=null) {
                points.Add(current.From.Point);points.Add(current.To.Point);
                RoutePlan part;
                if(plan.Paths.TryGetValue(current.Key,out part))
                    foreach(var line in part.Lines){points.Add(line.A);points.Add(line.B);}
            } else {
                if(highlight!=null)points.Add(highlight.Point);
                if(!pinOnly) {
                    points.AddRange(pins.Select(p=>p.Point));
                    if(plan!=null)foreach(var line in plan.Lines){points.Add(line.A);points.Add(line.B);}
                }
            }
            if(traced!=null && (local || display==3 || points.Count==0)) {
                points.AddRange(traced.Points);
                if(was!=null)points.AddRange(was.Points);
            }
            if(points.Count==0)points.AddRange(all);
            frame.Clear();
            if(points.Count!=0) {
                var lo=new XYZ(points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z));
                var hi=new XYZ(points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z));
                // A single terminal stays centered even when other checked
                // points and their routes are on the far side of the cabinet.
                frame.AddRange(Corners(new Body(0,"",lo,hi).Inflate(pinOnly?40:local?12:1)));
            }
            zoom=1;fitScale=0;pan=PointF.Empty;Redraw();
        }
        static IEnumerable<XYZ> Corners(Body b) {
            for(int i=0;i<8;i++)
                yield return new XYZ((i&1)==0?b.Lo.X:b.Hi.X,(i&2)==0?b.Lo.Y:b.Hi.Y,(i&4)==0?b.Lo.Z:b.Hi.Z);
        }
        void Project() {
            camera=view==0?new RouteCamera(front,azimuth,tilt):new RouteCamera(view==1?plan.Normal:4-view,0,0);
            float x1=Single.MaxValue,x2=Single.MinValue,y1=x1,y2=x2;
            foreach(var p in frame) {
                var q=camera.Map(p);x1=Math.Min(x1,q.X);x2=Math.Max(x2,q.X);
                y1=Math.Min(y1,q.Y);y2=Math.Max(y2,q.Y);
            }
            // Rotation changes the projection of the bounding box. Re-fitting
            // it on every mouse move made the model zoom in and out as well.
            if(fitScale==0 || view!=0)
                fitScale=Math.Min((Width-88)/Math.Max(38,x2-x1),(Height-40)/Math.Max(38,y2-y1));
            camera.Scale=zoom*fitScale;
            camera.Left=(Width-camera.Scale*(x1+x2))/2+pan.X;
            camera.Top=(Height-camera.Scale*(y1+y2))/2+pan.Y;
        }
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);dirty=true;fitScale=0;}
        protected override void OnMouseWheel(MouseEventArgs e) {
            float next=Math.Max(.2f,Math.Min(95f,zoom*(float)Math.Pow(1.18,e.Delta/120d)));
            float k=next/zoom;
            pan=new PointF((e.X-Width/2f)*(1-k)+pan.X*k,(e.Y-Height/2f)*(1-k)+pan.Y*k);
            zoom=next;hover=null;hoverOwner=0;located=false;Redraw();
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            Focus();pressed=drag=e.Location;Capture=true;dragging=false;Cursor=Cursors.SizeAll;
        }
        internal Port Nearest(Point point) {
            if(camera.Scale<=0)return null;
            Port nearest=null;double best=Double.MaxValue;long body=At(point);
            foreach(var p in targets) {
                if(display==3 && selected.Count!=0 && p.Owner!=null && !selected.Contains(p.Owner.Id))continue;
                if(TracePicked!=null && !showPins && !pins.Contains(p) && (p.Owner==null || body!=p.Owner.Id))continue;
                if(!showPins && !pins.Contains(p) && p!=highlight &&
                    (p.Owner==null || !p.Original.Valid || (display==0 && body!=0 && body!=p.Owner.Id)))continue;
                var at=camera.Map(p.Point);
                double dx=at.X-point.X,dy=at.Y-point.Y;
                double distance=dx*dx+dy*dy;
                if(distance>=81)continue;
                // If markers overlap, prefer a solid dot within its radius.
                // A lone hidden point remains selectable from either side.
                double score=distance+(PinHidden(p)?6.25:0);
                if(score>best)continue;
                if(score==best && nearest!=null) {
                    if(nearest.Point.Equals(p.Point)) {
                        if(!connected.Contains(p) || connected.Contains(nearest))continue;
                    } else if(camera.Depth(p.Point)<=camera.Depth(nearest.Point))continue;
                }
                nearest=p;best=score;
            }
            return nearest;
        }
        long At(Point point) {
            if(display==2 || dirty)return 0;
            if(model==null)return PickBox(point);
            return gpu==null?raster.Pick(point):gpu.Pick(point);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            if(!Capture || e.Button==MouseButtons.None) {
                Port near=Nearest(e.Location);
                long owner=near!=null && near.Owner!=null?near.Owner.Id:At(e.Location);
                if(hover!=near || hoverOwner!=owner) {
                    hover=near;hoverOwner=owner;
                    Cursor=near!=null || (owner!=0 && (wireBodies.Contains(owner) || targets.Any(p=>p.Owner!=null && p.Owner.Id==owner)))?
                        Cursors.Hand:Cursors.Default;
                    Invalidate();
                }
                return;
            }
            if(!dragging && Math.Abs(e.X-pressed.X)+Math.Abs(e.Y-pressed.Y)<=3)return;
            dragging=true;hover=null;hoverOwner=0;
            int x=e.X-drag.X,y=e.Y-drag.Y;
            if(view==0 && e.Button==MouseButtons.Left) {
                azimuth-=x*.01;tilt=Math.Max(-1.56,Math.Min(1.56,tilt+y*.01));
            } else {pan.X+=x;pan.Y+=y;}
            drag=e.Location;Redraw();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=null;hoverOwner=0;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e) {
            Capture=false;Cursor=Cursors.Default;
            if(dragging)return;
            if(e.Button!=MouseButtons.Left || plan==null || e.Clicks>1)return;
            var pin=Nearest(e.Location);
            if(pin!=null && Picked!=null)Picked(pin);
            else {
                if(SelectTrace(e.Location))return;
                var id=At(e.Location);
                if(id!=0 && DevicePicked!=null)DevicePicked(id);
            }
        }
        void Boxes(Graphics g) {
            using(var pen=new Pen(Color.FromArgb(105,118,125))) {
                foreach(var b in scene.Bodies) {
                    if(!IsShown(b))continue;
                    var p=Corners(b).Select(camera.Map).ToArray();
                    for(int i=0;i<8;i++)for(int bit=1;bit<=4;bit*=2)
                        if((i&bit)==0)g.DrawLine(pen,p[i],p[i+bit]);
                }
            }
        }
        bool Outlet(Port p,out XYZ value) {
            RoutePlan path;
            if(current==null || !current.Has(p) || !plan.Paths.TryGetValue(current.Key,out path))path=plan;
            return path.Outlets.TryGetValue(p.Key,out value) && !value.Equals(p.Point);
        }
        void BuildPaths() {
            Func<int,int,float> surface=null;
            if(display!=2 && model!=null) {
                if(gpu!=null)surface=gpu.DepthAt;
                else surface=raster.DepthAt;
            }
            strokes.Begin(camera,ClientSize,surface,showHidden);
            if(traced!=null)DrawTraces();
            if(showExisting)strokes.ExistingRuns(scene.Existing);
            if(showTrace && current!=null)
                for(int i=1;i<current.Trace.Length;i++)strokes.Line(current.Trace[i-1],current.Trace[i],RouteStrokes.Trace);
            RoutePlan active=null;
            if(current!=null && plan.Paths.Count>1)plan.Paths.TryGetValue(current.Key,out active);
            if(active!=null)
                foreach(var line in plan.Lines)strokes.Line(line.A,line.B,RouteStrokes.Other);
            foreach(var line in (active??plan).Lines)
                strokes.Line(line.A,line.B,line.Existing?RouteStrokes.Reused:RouteStrokes.Fresh);
            DrawBundle();
            var endpoints=new HashSet<Port>(pins);
            if(highlight!=null)endpoints.Add(highlight);
            if(current!=null){endpoints.Add(current.From);endpoints.Add(current.To);}
            foreach(var p in endpoints) {
                XYZ outlet;
                if(Outlet(p,out outlet))strokes.Line(p.Point,outlet,RouteStrokes.Lead);
            }
            pathsDirty=false;
        }
        static void Dot(Graphics g,PointF pt,float r,Color color,bool hidden=false) {
            if(hidden) {
                using(var rim=new Pen(Color.FromArgb(220,24,29,33),3.5f))
                using(var ring=new Pen(color,1.5f)) {
                    g.DrawEllipse(rim,pt.X-r,pt.Y-r,2*r,2*r);
                    g.DrawEllipse(ring,pt.X-r,pt.Y-r,2*r,2*r);
                }
                return;
            }
            using(var brush=new SolidBrush(color))
            using(var edge=new Pen(Color.FromArgb(235,24,29,33),1.2f)) {
                g.FillEllipse(brush,pt.X-r,pt.Y-r,2*r,2*r);g.DrawEllipse(edge,pt.X-r,pt.Y-r,2*r,2*r);
            }
        }
        Direction3 DirectionOf(Port p){return options==null?p.Original:options.Vector(p);}
        internal bool PinHidden(Port p) {
            if(strokes.Visible(p.Point))return false;
            // A connector often sits inside its own terminal housing. Only
            // an intervening part should mark such a pin as obscured.
            if(p.Owner==null)return true;
            var at=camera.Map(p.Point);
            return At(new Point((int)Math.Floor(at.X),(int)Math.Floor(at.Y)))!=p.Owner.Id;
        }
        void DrawPin(Graphics g,Port p,bool active) {
            var start=camera.Map(p.Point);
            XYZ outlet;
            if(Outlet(p,out outlet)) {
                var mark=camera.Map(outlet);
                if(mark.X>=-4 && mark.X<=Width+4 && mark.Y>=-4 && mark.Y<=Height+4 && strokes.Visible(outlet))
                    Dot(g,mark,2.7f,NewLine);
            }
            if(start.X< -32 || start.X>Width+32 || start.Y< -32 || start.Y>Height+32)return;
            bool hidden=PinHidden(p);
            var axis=DirectionOf(p);
            var color=plan.Issues.ContainsKey(p.Key)?PluginTheme.Warning:Arrow;
            if(hidden)color=Color.FromArgb(162,color);
            if(axis.Valid && active) {
                var end=camera.Map(axis.Travel(p.Point,1));
                float x=end.X-start.X,y=end.Y-start.Y,len=(float)Math.Sqrt(x*x+y*y);
                using(var pen=new Pen(color,2.5f))
                using(var black=new Pen(Color.FromArgb(hidden?120:210,55,15,15),4.7f))
                using(var brush=new SolidBrush(color)) {
                    if(hidden)pen.DashStyle=DashStyle.Dash;
                    if(len>camera.Scale*.035) {
                        x/=len;y/=len;
                        var tip=new PointF(start.X+25*x,start.Y+25*y);
                        var shaft=new PointF(tip.X-7*x,tip.Y-7*y);
                        var polygon=new[]{tip,new PointF(shaft.X-4*y,shaft.Y+4*x),new PointF(shaft.X+4*y,shaft.Y-4*x)};
                        g.DrawLine(black,start,shaft);g.DrawLine(pen,start,shaft);
                        using(var edge=new Pen(Color.FromArgb(104,25,25),2))g.DrawPolygon(edge,polygon);
                        g.FillPolygon(brush,polygon);
                        labels.Add(Rectangle.FromLTRB((int)Math.Min(start.X,tip.X)-4,(int)Math.Min(start.Y,tip.Y)-4,
                            (int)Math.Max(start.X,tip.X)+5,(int)Math.Max(start.Y,tip.Y)+5));
                    }else {
                        g.DrawEllipse(black,start.X-8,start.Y-8,16,16);
                        g.DrawEllipse(pen,start.X-8,start.Y-8,16,16);
                        if(camera.Depth(axis.Travel(new XYZ(),1))<0) {
                            g.DrawLine(pen,start.X-6,start.Y-6,start.X+6,start.Y+6);
                            g.DrawLine(pen,start.X-6,start.Y+6,start.X+6,start.Y-6);
                        }
                    }
                }
            }
            Dot(g,start,active?4.8f:3.2f,p==hover?WireColor:active?Color.White:color,hidden);
            labels.Add(new Rectangle((int)start.X-6,(int)start.Y-6,12,12));
        }
        void DrawName(Graphics g,Port p) {
            var q=camera.Map(p.Point);
            if(q.X<0 || q.Y<0 || q.X>Width || q.Y>Height)return;
            string role=current!=null && current.From==p?"源  ":current!=null && current.To==p?"目标  ":"";
            var d=DirectionOf(p);
            string label=role+p.Terminal+(d.Valid?"    "+d:"");
            if(PinHidden(p)) {
                label+="    被遮挡";
                if(located && p==highlight && p.Owner!=null && display!=3)
                    label+="，可切换到所选设备";
            }
            var size=TextRenderer.MeasureText(g,label,Font);
            int w=Math.Min(Width/2,size.Width+9),h=size.Height+6,x=(int)q.X,y=(int)q.Y;
            bool left=q.X<Width/2;
            foreach(int delta in new[]{0,-1,1,-2,2,-3,3,4,-4}) {
                foreach(bool before in new[]{left,!left}) {
                    int offset=delta==0?34:16;
                    var rect=new Rectangle(before?x-offset-w:x+offset,y+delta*(h+3)-h/2,w,h);
                    if(!Rectangle.Inflate(ClientRectangle,-5,-5).Contains(rect) || labels.Any(r=>r.IntersectsWith(rect)))continue;
                    labels.Add(rect);
                    Color color=p==hover?WireColor:PluginTheme.Ink;
                    using(var line=new Pen(Color.FromArgb(216,221,230,233)))
                    using(var back=new SolidBrush(Color.FromArgb(235,29,33,37))) {
                        g.DrawLine(line,x+(before?-6:6),y,before?rect.Right:rect.Left,rect.Top+h/2);
                        g.FillRectangle(back,rect);
                        line.Color=p==hover?WireColor:Color.FromArgb(117,135,144);
                        g.DrawRectangle(line,rect);
                    }
                    TextRenderer.DrawText(g,label,Font,rect,color,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|
                        TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
                    return;
                }
            }
        }
        // Cache both markers at quarter-pixel offsets. Thousands of individual
        // anti-aliased ellipses otherwise dominate the cost of orbiting a cabinet.
        readonly Bitmap[] pinShapes=new Bitmap[32];
        void Available(Graphics g,PointF at,bool hidden) {
            int x=(int)Math.Round(at.X*4),y=(int)Math.Round(at.Y*4);
            int slot=(hidden?16:0)+4*(y&3)+(x&3);
            if(pinShapes[slot]==null) {
                var image=pinShapes[slot]=new Bitmap(11,11,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                float left=2.6f+(x&3)*.25f,top=2.6f+(y&3)*.25f;
                using(var canvas=Graphics.FromImage(image))
                using(var edge=new Pen(Color.FromArgb(hidden?185:235,24,29,33),hidden?2.6f:1.2f)) {
                    canvas.SmoothingMode=SmoothingMode.AntiAlias;
                    if(!hidden)using(var fill=new SolidBrush(AvailablePin))canvas.FillEllipse(fill,left,top,4.8f,4.8f);
                    canvas.DrawEllipse(edge,left,top,4.8f,4.8f);
                    if(hidden)using(var ring=new Pen(Color.FromArgb(195,AvailablePin),1.1f))canvas.DrawEllipse(ring,left,top,4.8f,4.8f);
                }
            }
            g.DrawImageUnscaled(pinShapes[slot],(x>>2)-5,(y>>2)-5);
        }
        void DrawPorts(Graphics g) {
            labels.Clear();
            var focus=new List<Port>();
            if(hover!=null)focus.Add(hover);
            if(current!=null){focus.Add(current.From);focus.Add(current.To);}
            if(highlight!=null)focus.Add(highlight);
            if(pins.Count<=4)focus.AddRange(pins);
            var main=focus.Distinct().ToArray();
            // The checked layer must survive every drag, pause and release.
            // A hollow ring keeps occluded points identifiable and pickable.
            if(showPins || hoverOwner!=0) {
                var marked=new HashSet<Port>(main);marked.UnionWith(pins);
                var clip=RectangleF.Inflate(ClientRectangle,3,3);
                foreach(var p in targets) {
                    if(marked.Contains(p) || (!showPins && (p.Owner==null || p.Owner.Id!=hoverOwner)))continue;
                    if(display==3 && selected.Count!=0 && p.Owner!=null && !selected.Contains(p.Owner.Id))continue;
                    var at=camera.Map(p.Point);
                    if(!clip.Contains(at))continue;
                    Available(g,at,PinHidden(p));
                }
            }
            foreach(var p in pins)if(!main.Contains(p))DrawPin(g,p,false);
            foreach(var p in main)DrawPin(g,p,true);
            foreach(var p in main)DrawName(g,p);
        }
        void Axes(Graphics g) {
            var start=new PointF(42,Height-42);
            if(zoom>1.05 || pan!=PointF.Empty || At(Point.Round(start))!=0)
                using(var bg=new SolidBrush(Color.FromArgb(168,32,32,32)))g.FillRectangle(bg,4,Height-80,76,76);
            var axes=camera;axes.Scale=24;axes.Left=start.X;axes.Top=start.Y;
            for(int i=0;i<3;i++) {
                var end=axes.Map(new XYZ().With(i,1));
                if(Math.Abs(end.X-start.X)+Math.Abs(end.Y-start.Y)<2)continue;
                using(var pen=new Pen(AxisColors[i],1.6f))g.DrawLine(pen,start,end);
                TextRenderer.DrawText(g,"XYZ"[i].ToString(),Font,
                    new Point((int)(end.X+(end.X-start.X)*.4f)-6,(int)(end.Y+(end.Y-start.Y)*.4f)-8),AxisColors[i]);
            }
            double step=Math.Pow(10,Math.Floor(Math.Log10(90/camera.Scale)));
            if(step*camera.Scale<=18)step*=5;
            else if(step*camera.Scale<=45)step*=2;
            int len=(int)Math.Round(step*camera.Scale);
            var box=new Rectangle(Width-len-20,Height-14,len,4);
            if(zoom>1.05 || pan!=PointF.Empty || At(box.Location)!=0)
                using(var bg=new SolidBrush(Color.FromArgb(168,32,32,32)))g.FillRectangle(bg,box.Left-13,box.Top-22,len+26,32);
            using(var edge=new Pen(PluginTheme.Secondary)) {
                g.DrawLine(edge,box.Left,box.Top,box.Left,box.Bottom);g.DrawLine(edge,box.Right,box.Top,box.Right,box.Bottom);
                g.DrawLine(edge,box.Left,box.Bottom,box.Right,box.Bottom);
            }
            TextRenderer.DrawText(g,XYZ.Number(step)+" mm",Font,new Rectangle(box.Left-26,box.Top-20,len+54,20),
                PluginTheme.Secondary,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
        }
        void RenderModel() {
            bool exclude=display==4;
            var filter=exclude?scene.Enclosures:display==3 && selected.Count>0?selected:
                display==5 && wireBodies.Count>0?wireBodies:null;
            if(!useCpu) {
                bool first=gpu==null;
                string error=null;
                try {
                    if(first)gpu=GpuRaster.Create(model);
                    gpu.Render(camera,ClientSize,BackColor,display==1,filter,exclude);
                }catch(Exception e) {
                    // A removed device, an unsupported driver or insufficient
                    // video memory should not break EPLAN or retry every frame.
                    if(gpu!=null){gpu.Dispose();gpu=null;}
                    useCpu=true;error=e.Message;
                }
                if((first || useCpu) && RendererChanged!=null)
                    RendererChanged(useCpu?null:gpu.Adapter,error);
                if(!useCpu)return;
            }
            var shown=model;
            if(filter!=null) {
                shown=new RouteModel();
                shown.Meshes.AddRange(model.Meshes.Where(m=>filter.Contains(m.Owner)!=exclude));
            }
            raster.Render(shown,camera,ClientSize,BackColor,display==1);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            if(plan==null || frame.Count==0 || Width<100 || Height<80) {
                TextRenderer.DrawText(g,TracePicked==null?"请选择连接点或添加坐标。":"当前没有可显示的三维几何。",Font,ClientRectangle,PluginTheme.Secondary,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                return;
            }
            if(dirty) {
                Project();
                if(model!=null && display!=2)RenderModel();
                pathsDirty=true;
                dirty=false;
            }
            if(display!=2 && model!=null) {
                var mode=g.CompositingMode;
                g.CompositingMode=CompositingMode.SourceCopy;
                g.DrawImageUnscaled(gpu==null?raster.Image:gpu.Image,0,0);
                g.CompositingMode=mode;
            }
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(display!=2 && model==null)Boxes(g);
            if(pathsDirty)BuildPaths();
            strokes.Draw(g);DrawBundleTies(g);DrawPorts(g);DrawInspection(g);Axes(g);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                raster.Dispose();if(gpu!=null)gpu.Dispose();
                foreach(var marker in pinShapes)if(marker!=null)marker.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
