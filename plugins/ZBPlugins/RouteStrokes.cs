using System;
using System.Drawing;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    // All routes share a transparent depth-tested layer. No frame-wide sort:
    // a single run may pass in front of a rail and behind its next support.
    internal sealed class RouteStrokes {
        internal struct Ink {
            internal readonly Color Color;
            internal readonly float Radius,Dash,Period;
            internal readonly int Priority;
            internal readonly bool Round,Emphasize;
            internal Ink(Color color,float radius,int priority,float dash=0,float gap=0,bool round=false,bool emphasize=false) {
                Color=color;Radius=radius;Priority=priority;Dash=dash;Period=dash+gap;Round=round;Emphasize=emphasize;
            }
        }
        internal static readonly Ink Existing=new Ink(Color.FromArgb(55,239,152),1.25f,1,10,6);
        internal static readonly Ink Trace=new Ink(Color.FromArgb(255,195,91),1.25f,2,7,4);
        internal static readonly Ink Other=new Ink(Color.FromArgb(190,27,193,255),.85f,3);
        internal static readonly Ink Lead=new Ink(Color.FromArgb(251,227,200),.85f,4,5,3);
        internal static readonly Ink Reused=new Ink(Color.FromArgb(64,232,162),1.5f,5);
        internal static readonly Ink Fresh=new Ink(Color.FromArgb(27,193,255),1.5f,6);
        RouteCamera camera;
        Func<int,int,float> surface;
        bool reveal;
        float bias,tie,front,falloff;
        int width,height;
        int[] pixels;
        float[] depth;
        byte[] weight;
        Rectangle bounds;

        internal void Begin(RouteCamera view,Size size,Func<int,int,float> modelDepth,bool showHidden) {
            camera=view;surface=modelDepth;reveal=showHidden;
            front=falloff=0;
            // Tolerate quantization on a contact surface, not a device's
            // thickness. Both depth providers and the camera use screen units.
            bias=Math.Max(.08f,view.Scale*.02f);
            tie=Math.Max(.0005f,view.Scale*.001f);
            if(width!=size.Width || height!=size.Height) {
                width=size.Width;height=size.Height;
                pixels=null;depth=null;weight=null;
            } else if(!bounds.IsEmpty) {
                // A zero weight means no route. Old depth values are ignored.
                for(int y=bounds.Top;y<bounds.Bottom;y++) {
                    int k=y*width+bounds.Left;
                    Array.Clear(weight,k,bounds.Width);
                    Array.Clear(pixels,k,bounds.Width);
                }
            }
            bounds=Rectangle.Empty;
        }
        internal bool Visible(XYZ point) {
            if(surface==null)return true;
            var p=camera.Map(point);
            return p.X<0 || p.Y<0 || p.X>=width || p.Y>=height ||
                camera.Depth(point)+bias>=surface((int)p.X,(int)p.Y);
        }
        internal void ExistingRuns(IList<Run3D> lines) {
            if(lines.Count==0)return;
            // Keep the whole network as the reference when zooming or
            // panning. Only distant context lines lose a little intensity.
            float back=Single.MaxValue;
            front=Single.MinValue;
            foreach(var line in lines) {
                float a=camera.Depth(line.A),b=camera.Depth(line.B);
                front=Math.Max(front,Math.Max(a,b));
                back=Math.Min(back,Math.Min(a,b));
            }
            falloff=1/Math.Max(front-back,60*camera.Scale);
            foreach(var line in lines)Line(line.A,line.B,Existing);
        }
        static float Clamp(float x){return x<0?0:x>1?1:x;}
        // Premultiplied edge + core. A subdued spine through each dash gap
        // keeps the nearer route unbroken at a crossing, even between dashes.
        static int Shade(Ink ink,float distance,float along,bool hidden,float far) {
            float r=ink.Radius,light=1,opacity=ink.Color.A/255f;
            if(hidden && ink.Emphasize){
                // The active conductor often runs inside an opaque duct.
                // Retain a strong dashed centreline through occluded parts.
                if(along%10>=6.5f)return 0;
                r=Math.Min(1.55f,r);opacity*=.96f;
            }else if(hidden) {
                float phase=along%8;
                if(phase>=3.5f)return 0;
                r=.75f;opacity*=.52f;
            } else if(ink.Period>0) {
                float phase=along%ink.Period;
                float gap=Clamp(Math.Min(phase-ink.Dash,ink.Period-phase)+.5f);
                light-=.56f*gap;r-=.48f*gap;
                light*=1-.31f*far;r-=.24f*far;
            }
            if(!hidden && ink.Round && r>=1.5f)light*=.65f+.35f*(float)Math.Sqrt(Clamp(1-distance*distance/(r*r)));
            float edge=Clamp(r+(hidden?1.15f:1.6f)-distance);
            float core=Clamp(r+.5f-distance)*light;
            float dark=edge-core;
            var c=ink.Color;
            int a=(int)(255*edge*opacity+.5f);
            int red=(int)((c.R*core+12*dark)*opacity+.5f);
            int green=(int)((c.G*core+27*dark)*opacity+.5f);
            int blue=(int)((c.B*core+33*dark)*opacity+.5f);
            return a<<24 | red<<16 | green<<8 | blue;
        }
        internal void Line(XYZ start,XYZ end,Ink ink) {
            var a=camera.Map(start);var b=camera.Map(end);
            float z=camera.Depth(start),dz=camera.Depth(end)-z;
            float dx=b.X-a.X,dy=b.Y-a.Y;
            float length=(float)Math.Sqrt(dx*dx+dy*dy);
            // When looking along a segment, the visible cap is the near end.
            if(length<.001f){z+=Math.Max(0,dz);dz=0;dx=dy=0;length=0;}
            // Scan the short cross-section along the dominant screen axis.
            // Cropping here keeps work proportional to the on-screen length,
            // even when zoomed far into a long diagonal.
            bool steep=Math.Abs(dy)>Math.Abs(dx);
            float u=steep?a.Y:a.X,v=steep?a.X:a.Y,du=steep?dy:dx,dv=steep?dx:dy;
            float rim=ink.Radius+1.6f,radius=rim+1.25f;
            // After locating a pin, distant manual coordinates can project
            // beyond Int32. Reject off-screen runs before any pixel conversion.
            if(Math.Min(a.X,b.X)>=width+radius || Math.Max(a.X,b.X)<=-radius ||
               Math.Min(a.Y,b.Y)>=height+radius || Math.Max(a.Y,b.Y)<=-radius)return;
            int left=(int)Math.Max(0,Math.Floor(Math.Min(a.X,b.X)-radius));
            int top=(int)Math.Max(0,Math.Floor(Math.Min(a.Y,b.Y)-radius));
            int right=(int)Math.Min(width,Math.Ceiling(Math.Max(a.X,b.X)+radius));
            int bottom=(int)Math.Min(height,Math.Ceiling(Math.Max(a.Y,b.Y)+radius));
            if(left>=right || top>=bottom)return;
            if(pixels==null) {
                int count=checked(width*height);
                pixels=new int[count];depth=new float[count];weight=new byte[count];
            }
            var area=Rectangle.FromLTRB(left,top,right,bottom);
            bounds=bounds.IsEmpty?area:Rectangle.Union(bounds,area);
            int first=steep?top:left,last=steep?bottom:right;
            int low=steep?left:top,high=steep?right:bottom;
            float slope=du==0?0:dv/du,scale=length==0?0:1/(length*length);
            float span=radius*(float)Math.Sqrt(1+slope*slope);
            for(int i=first;i<last;i++) {
                float x=i+.5f-u,mid=v+x*slope;
                if(mid+span<=low || mid-span>=high)continue;
                int from=Math.Max(low,(int)Math.Floor(mid-span)),to=Math.Min(high,(int)Math.Ceiling(mid+span));
                for(int j=from;j<to;j++) {
                    float y=j+.5f-v;
                    float t=Clamp((x*du+y*dv)*scale);
                    float off=x-du*t,cross=y-dv*t,dist2=off*off+cross*cross;
                    if(dist2>=radius*radius)continue;
                    int px=steep?j:i,py=steep?i:j,k=py*width+px;
                    float here=z+dz*t;
                    if(ink.Round && dist2<ink.Radius*ink.Radius)
                        here+=(float)Math.Sqrt(ink.Radius*ink.Radius-dist2);
                    bool hidden=surface!=null && here+bias<surface(px,py);
                    if(hidden && !reveal)continue;
                    float distance=(float)Math.Sqrt(dist2);
                    float far=ink.Priority==Existing.Priority?Clamp((front-here)*falloff):0;
                    int color=distance>=rim?0:Shade(ink,distance,t*length,hidden,far);
                    // Keep a narrow break in the rear line outside the near
                    // outline. Leave true junctions and end caps connected.
                    bool margin=color==0;
                    if(margin && (hidden || t*length<radius || (1-t)*length<radius))continue;
                    // Depth wins regardless of insertion order. Only coincident
                    // paths use style priority, and cores win over adjoining rims.
                    int rank=margin?1:(distance<=ink.Radius?128:0)+ink.Priority*16+15-Math.Min(15,(int)(distance*4));
                    float tolerance=margin || weight[k]==1?Math.Max(2,2*camera.Scale):tie;
                    if(weight[k]!=0 && (depth[k]>here+tolerance ||
                        (depth[k]>=here-tolerance && weight[k]>=rank)))continue;
                    pixels[k]=color;depth[k]=here;weight[k]=(byte)rank;
                }
            }
        }
        internal void Draw(Graphics graphics) {
            if(bounds.IsEmpty)return;
            // GDI+ only borrows this cropped region for the synchronous blit.
            // Reuse it on hover; pins and labels remain separate annotations.
            var pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
            try {
                var start=pin.AddrOfPinnedObject()+(bounds.Top*width+bounds.Left)*4;
                using(var layer=new Bitmap(bounds.Width,bounds.Height,width*4,PixelFormat.Format32bppPArgb,start))
                    graphics.DrawImageUnscaled(layer,bounds.Location);
            }finally{pin.Free();}
        }
    }
}
