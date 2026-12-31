using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    // Orthographic projection shared by the part pixels, path overlay and
    // hit testing. Positive depth points towards the observer. XZ faces -Y.
    internal struct RouteCamera {
        internal float XX,XY,XZ,YX,YY,YZ,ZX,ZY,ZZ,Left,Top,Scale;
        internal RouteCamera(int normal,double yaw,double pitch) : this() {
            float a=(float)Math.Cos(yaw),b=(float)Math.Sin(yaw);
            float c=(float)Math.Cos(pitch),s=(float)Math.Sin(pitch);
            if(normal==1) {
                XX=a;XY=b;YX=b*s;YY=-a*s;YZ=-c;ZX=b*c;ZY=-a*c;ZZ=s;
            } else if(normal==0) {
                XY=a;XX=-b;YY=b*s;YX=a*s;YZ=-c;ZY=b*c;ZX=a*c;ZZ=s;
            } else {
                XX=a;XZ=-b;YX=b*s;YZ=a*s;YY=-c;ZX=b*c;ZZ=a*c;ZY=s;
            }
            Scale=1;
        }
        internal PointF Map(XYZ p) {
            return new PointF(Left+Scale*(float)(XX*p.X+XY*p.Y+XZ*p.Z),Top+Scale*(float)(YX*p.X+YY*p.Y+YZ*p.Z));
        }
        internal float Depth(XYZ p){return Scale*(float)(ZX*p.X+ZY*p.Y+ZZ*p.Z);}
    }

    // Rasterize the indexed triangles once per camera, not on every hover,
    // row selection or route edit. Keep a depth and part index for picking.
    internal sealed class ModelRaster : IDisposable {
        struct PixelPoint {internal float X,Y,Z;}
        PixelPoint[] projected=new PixelPoint[0];
        int[] pixels,ids,normals,output;
        float[] z;
        int width,height,factor;
        RouteModel source;
        RouteCamera camera;
        internal Bitmap Image {get;private set;}
        // Match the GPU resolve, including pixels partly covered by narrow parts.
        int FrontSample(int x,int y) {
            x*=factor;y*=factor;
            if(source==null || x<0 || x>=width || y<0 || y>=height)return -1;
            int k=y*width+x,nearest=k;
            if(factor==2) {
                if(z[k+1]>z[nearest])nearest=k+1;
                if(z[k+width]>z[nearest])nearest=k+width;
                if(z[k+width+1]>z[nearest])nearest=k+width+1;
            }
            return nearest;
        }
        internal float DepthAt(int x,int y) {
            int k=FrontSample(x,y);
            return k<0 || ids[k]==0?Single.MinValue:z[k]/factor;
        }
        internal long Pick(Point pt) {
            int k=FrontSample(pt.X,pt.Y);
            int id=k<0?0:ids[k];
            return id==0?0:source.Meshes[id-1].Owner;
        }
        bool Outside(ModelMesh mesh) {
            XYZ lo=mesh.Min,hi=mesh.Max;
            double x=hi.X+lo.X,y=hi.Y+lo.Y,v=hi.Z+lo.Z;
            double dx=hi.X-lo.X,dy=hi.Y-lo.Y,dz=hi.Z-lo.Z;
            double u=(camera.XX*x+camera.XY*y+camera.XZ*v)*camera.Scale+2*camera.Left;
            double du=(Math.Abs(camera.XX*dx)+Math.Abs(camera.XY*dy)+Math.Abs(camera.XZ*dz))*camera.Scale;
            if(u+du<0 || u-du>width*2)return true;
            double h=(camera.YX*x+camera.YY*y+camera.YZ*v)*camera.Scale+2*camera.Top;
            double dh=(Math.Abs(camera.YX*dx)+Math.Abs(camera.YY*dy)+Math.Abs(camera.YZ*dz))*camera.Scale;
            return h+dh<0 || h-dh>height*2;
        }
        void Draw(ModelMesh mesh,int id) {
            if(Outside(mesh))return;
            if(projected.Length<mesh.Points.Length)projected=new PixelPoint[mesh.Points.Length];
            float scale=camera.Scale;
            for(int i=0;i<mesh.Points.Length;i++) {
                var v=mesh.Points[i];
                projected[i].X=(camera.XX*v.X+camera.XY*v.Y+camera.XZ*v.Z)*scale+camera.Left-.5f;
                projected[i].Y=(camera.YX*v.X+camera.YY*v.Y+camera.YZ*v.Z)*scale+camera.Top-.5f;
                projected[i].Z=(camera.ZX*v.X+camera.ZY*v.Y+camera.ZZ*v.Z)*scale;
            }
            var ix=mesh.Triangles;
            for(int i=0;i<ix.Length;i+=3)Triangle(id,mesh.Color,projected[ix[i]],projected[ix[i+1]],projected[ix[i+2]]);
        }
        static int Byte(float c){return c>255?255:(int)c;}
        void Triangle(int id,int color,PixelPoint a,PixelPoint b,PixelPoint c) {
            float minX=a.X<b.X?a.X:b.X,minY=a.Y<b.Y?a.Y:b.Y,maxX=a.X>b.X?a.X:b.X,maxY=a.Y>b.Y?a.Y:b.Y;
            if(c.X<minX)minX=c.X;if(c.Y<minY)minY=c.Y;if(c.X>maxX)maxX=c.X;if(c.Y>maxY)maxY=c.Y;
            if(maxX<0 || minX>=width || maxY<0 || minY>=height)return;
            int left=minX<=0?0:(int)Math.Ceiling(minX),right=maxX>=width?width-1:(int)maxX;
            int top=minY<=0?0:(int)Math.Ceiling(minY),bottom=maxY>=height?height-1:(int)maxY;
            if(left>right || top>bottom)return;
            float bx=b.X-a.X,by=b.Y-a.Y,bz=b.Z-a.Z,cx=c.X-a.X,cy=c.Y-a.Y,cz=c.Z-a.Z;
            float nx=by*cz-bz*cy,ny=bz*cx-bx*cz,nz=bx*cy-by*cx;
            if(Math.Abs(nz)<.00001f)return;
            float inverse=1/nz;
            float unit=(nz>0?1:-1)/(float)Math.Sqrt(nx*nx+ny*ny+nz*nz);
            nx*=unit;ny*=unit;nz*=unit;
            float light=Math.Max(0,-nx*.38f-ny*.48f+nz*.79f);
            float shade=.54f+.47f*light+.08f*nz;
            float shine=4+10*light*light*light;
            int argb=unchecked((int)0xff000000)|(Byte((color>>16)*shade+shine)<<16)|
                (Byte(((color>>8)&255)*shade+shine)<<8)|Byte((color&255)*shade+shine);
            int normal=((int)(nx*100+101)<<8)|(int)(ny*100+101);
            float ux=cy*inverse,uy=-cx*inverse,vx=-by*inverse,vy=bx*inverse;
            // Use the same subpixel convention on both sides of a shared
            // edge. The small tolerance avoids seams on long, thin faces.
            for(int y=top;y<=bottom;y++) {
                float u0=(y-a.Y)*uy,v0=(y-a.Y)*vy;
                int row=y*width;
                for(int x=left;x<=right;x++) {
                    float u=u0+(x-a.X)*ux,v=v0+(x-a.X)*vx;
                    if(u<-.00001f || v<-.00001f || u+v>1.00001f)continue;
                    float depth=a.Z+u*bz+v*cz;
                    int k=row+x;
                    if(depth<z[k])continue;
                    z[k]=depth;ids[k]=id;pixels[k]=argb;normals[k]=normal;
                }
            }
        }
        bool Edge(int a,int b) {
            if(Math.Abs(z[a]-z[b])>3.5f)return true;
            int normal=normals[a],next=normals[b];
            return normal!=next && (Math.Abs((normal>>8)-(next>>8))>65 || Math.Abs((normal&255)-(next&255))>65);
        }
        int Shade(int k) {
            int color=pixels[k];
            if(ids[k]==0)return color;
            // CAD outlines at depth and crease discontinuities, never at
            // triangle boundaries. A small contact shadow separates parts.
            int shade=256;
            if(Edge(k,k-1) || Edge(k,k-width))shade=factor==2?135:182;
            else if(factor==2 && (Edge(k,k+1) || Edge(k,k+width)))shade=181;
            int gap=factor*4;
            if(k>=gap*width && k+gap*width<width*height && k%width>=gap && k%width<width-gap) {
                float nearest=z[k]+gap*.72f;
                if(z[k-gap]>nearest)shade-=17;
                if(z[k+gap]>nearest)shade-=12;
                if(z[k-gap*width]>nearest)shade-=22;
                if(z[k+gap*width]>nearest)shade-=12;
            }
            if(shade==256)return color;
            return unchecked((int)0xff000000)|((((color&0xff00ff)*shade)>>8)&0xff00ff)|((((color&0x00ff00)*shade)>>8)&0xff00);
        }
        void Finish(int w,int h) {
            for(int y=0;y<h;y++) {
                int start=y*factor*width;
                for(int x=0;x<w;x++) {
                    int k=start+x*factor;
                    bool edge=x==0 || y==0 || x==w-1 || y==h-1;
                    if(factor==1)output[y*w+x]=edge?pixels[k]:Shade(k);
                    else {
                        int a=edge?pixels[k]:Shade(k),b=edge?pixels[k+1]:Shade(k+1);
                        int c=edge?pixels[k+width]:Shade(k+width),d=edge?pixels[k+width+1]:Shade(k+width+1);
                        output[y*w+x]=unchecked((int)0xff000000)+((a&0xfcfcfc)>>2)+((b&0xfcfcfc)>>2)+
                            ((c&0xfcfcfc)>>2)+((d&0xfcfcfc)>>2);
                    }
                }
            }
            var data=Image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try {Marshal.Copy(output,0,data.Scan0,w*h);}
            finally {Image.UnlockBits(data);}
        }
        internal void Render(RouteModel model,RouteCamera projection,Size size,Color background,bool dim) {
            source=model;
            int w=size.Width,h=size.Height;
            if(Image==null || Image.Size!=size) {
                if(Image!=null)Image.Dispose();
                Image=new Bitmap(w,h,PixelFormat.Format32bppArgb);
                output=new int[w*h];
            }
            factor=w*h<=1700000?2:1;
            width=w*factor;height=h*factor;
            int count=width*height;
            if(z==null || z.Length<count) {
                z=new float[count];pixels=new int[count];ids=new int[count];normals=new int[count];
            }
            camera=projection;
            camera.Scale*=factor;camera.Left*=factor;camera.Top*=factor;
            int bg=background.ToArgb();
            for(int i=0;i<count;i++){z[i]=Single.MinValue;pixels[i]=bg;ids[i]=0;}
            for(int i=0;i<model.Meshes.Count;i++)Draw(model.Meshes[i],i+1);
            if(dim) {
                for(int k=0;k<count;k++)if(ids[k]!=0)
                    pixels[k]=unchecked((int)0xff000000)+((pixels[k]&0xfefefe)>>1)+((bg&0xfefefe)>>1);
            }
            Finish(w,h);
        }
        public void Dispose(){if(Image!=null)Image.Dispose();Image=null;source=null;pixels=ids=normals=output=null;z=null;}
    }
}
