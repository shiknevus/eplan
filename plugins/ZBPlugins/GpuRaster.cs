using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    // One immutable copy of a dialog's VRML snapshot on the hardware adapter.
    // The final BGRA bitmap fits the existing WinForms overlay and print path.
    // No host handle, swap chain, EPLAN objects or background thread required.
    internal sealed partial class GpuRaster : IDisposable {
        [StructLayout(LayoutKind.Sequential)]
        struct Vertex {public ModelVertex Position;public int Color,Owner;}
        [StructLayout(LayoutKind.Sequential)]
        struct Vector {
            public float X,Y,Z,W;
            public Vector(float x,float y,float z,float w){X=x;Y=y;Z=z;W=w;}
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Frame {public Vector X,Y,Z,Viewport,Background;}
        struct Range {internal long Owner;internal int Start,Count;}
        readonly List<Range> batches=new List<Range>();
        IntPtr layout,project,light,screen,resolve,state,vertices,indices,constants;
        IntPtr color,hits,readColor,readHits,depth;
        Pair targets,detailTargets,inputs;
        XYZ center;
        float span;
        int total,factor,frameWidth,frameHeight;
        // The batch index is already a float in the geometry pass.
        // Keep its full 64-bit owner in batches, never in a texture.
        float[] hitData;
        internal Bitmap Image {get;private set;}

        internal static GpuRaster Create(RouteModel model) {
            var raster=new GpuRaster();
            try {
                raster.OpenDevice();
                raster.BindMethods();
                raster.project=raster.Shader("Project",true);
                raster.screen=raster.Shader("Screen",true);
                raster.light=raster.Shader("Light");
                raster.resolve=raster.Shader("Resolve");
                raster.state=raster.TwoSided();
                raster.constants=raster.Buffer(new Frame[1],Marshal.SizeOf(typeof(Frame)),ConstantBuffer);
                raster.Upload(model);
                return raster;
            }catch{raster.Dispose();throw;}
        }
        void Upload(RouteModel model) {
            int count=model.Meshes.Sum(m=>m.Points.Length);
            total=model.Meshes.Sum(m=>m.Triangles.Length);
            if(count==0 || total==0)throw new InvalidOperationException("原模型没有三角面。");
            var points=new Vertex[count];
            var faces=new int[total];
            // Draw unfiltered scenes with one indexed call. Filtering just
            // changes which ranges are submitted, not the buffers themselves.
            int v=0,k=0;
            foreach(var group in model.Meshes.GroupBy(m=>m.Owner)) {
                int start=k;
                foreach(var mesh in group) {
                    foreach(int i in mesh.Triangles)faces[k++]=v+i;
                    foreach(var point in mesh.Points)
                        points[v++]=new Vertex{Position=point,Color=mesh.Color,Owner=batches.Count+1};
                }
                batches.Add(new Range{Owner=group.Key,Start=start,Count=k-start});
            }
            vertices=Buffer(points,Marshal.SizeOf(typeof(Vertex)),VertexBuffer);
            indices=Buffer(faces,sizeof(int),IndexBuffer);
            // An orientation-independent depth range also works when zoomed
            // in on just one connector or looking at the reverse side.
            var a=new XYZ(model.Meshes.Min(m=>m.Min.X),model.Meshes.Min(m=>m.Min.Y),model.Meshes.Min(m=>m.Min.Z));
            var b=new XYZ(model.Meshes.Max(m=>m.Max.X),model.Meshes.Max(m=>m.Max.Y),model.Meshes.Max(m=>m.Max.Z));
            center=new XYZ((a.X+b.X)/2,(a.Y+b.Y)/2,(a.Z+b.Z)/2);
            double dx=b.X-a.X,dy=b.Y-a.Y,dz=b.Z-a.Z;
            span=(float)Math.Sqrt(dx*dx+dy*dy+dz*dz)+2;
        }
        void Resize(Size size) {
            if(Image!=null && Image.Size==size)return;
            clearState(context);
            ReleaseAll(surfaces);
            if(Image!=null)Image.Dispose();
            int w=frameWidth=size.Width,h=frameHeight=size.Height;
            // All rendered pixels are opaque. GDI+ can copy this format
            // without converting alpha for every pixel on every repaint.
            Image=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
            hitData=new float[checked(w*h*2)];
            // Sampling stays constant through navigation and idle frames.
            factor=w*h<=1700000 && w<=8192 && h<=8192?2:1;
            int sw=w*factor,sh=h*factor;
            color=Texture(w,h,Bgra8,RenderTarget);
            hits=Texture(w,h,RgFloat,RenderTarget);
            targets=new Pair{First=View(color,RenderTarget),Second=View(hits,RenderTarget)};
            readColor=Texture(w,h,Bgra8,0);
            readHits=Texture(w,h,RgFloat,0);
            depth=View(Texture(sw,sh,Depth32,DepthStencil),DepthStencil);
            var rgb=Texture(sw,sh,Bgra8,RenderTarget|ShaderResource);
            var details=Texture(sw,sh,RgbaFloat,RenderTarget|ShaderResource);
            detailTargets=new Pair{First=View(rgb,RenderTarget),Second=View(details,RenderTarget)};
            inputs=new Pair{First=View(rgb,ShaderResource),Second=View(details,ShaderResource)};

            int stride=Marshal.SizeOf(typeof(Vertex)),offset=0;
            setVertices(context,0,1,ref vertices,ref stride,ref offset);
            setIndices(context,indices,Uint,0);
            topology(context,4); // TRIANGLELIST
            vsConstants(context,0,1,ref constants);
            psConstants(context,0,1,ref constants);
            rasterState(context,state);
        }
        void DrawModel(HashSet<long> filter,bool exclude) {
            if(filter==null) {
                drawIndexed(context,total,0,0);
                return;
            }
            int start=0,count=0;
            foreach(var batch in batches) {
                if(filter.Contains(batch.Owner)==exclude)continue;
                if(count!=0 && start+count!=batch.Start){drawIndexed(context,count,start,0);count=0;}
                if(count==0)start=batch.Start;
                count+=batch.Count;
            }
            if(count!=0)drawIndexed(context,count,start,0);
        }
        void Pass(int w,int h,IntPtr vs,IntPtr ps,ref Pair output,IntPtr z) {
            var rect=new Viewport{Width=w,Height=h,MaxDepth=1};
            viewport(context,1,ref rect);
            setTargets(context,2,ref output,z);
            vertexShader(context,vs,IntPtr.Zero,0);
            pixelShader(context,ps,IntPtr.Zero,0);
        }
        internal void Render(RouteCamera c,Size size,Color background,bool dim,
            HashSet<long> filter=null,bool exclude=false) {
            Resize(size);
            int w=size.Width,h=size.Height,f=factor;
            float s=c.Scale*f;
            var bg=new Vector(background.R/255f,background.G/255f,background.B/255f,1);
            var frame=new Frame {
                X=new Vector(c.XX*s,c.XY*s,c.XZ*s,c.Left*f),
                Y=new Vector(c.YX*s,c.YY*s,c.YZ*s,c.Top*f),
                Z=new Vector(c.ZX*s,c.ZY*s,c.ZZ*s,-c.Depth(center)*f),
                Viewport=new Vector(2f/(w*f),2f/(h*f),1/(span*s),f),
                Background=new Vector(bg.X,bg.Y,bg.Z,dim?.5f:0)
            };
            update(context,constants,0,IntPtr.Zero,ref frame,0,0);
            var zero=new Vector();
            clear(context,detailTargets.First,ref bg);
            clear(context,detailTargets.Second,ref zero);
            clearDepth(context,depth,1,1,0);
            inputLayout(context,layout);
            Pass(w*f,h*f,project,light,ref detailTargets,depth);
            DrawModel(filter,exclude);
            var none=new Pair();
            inputLayout(context,IntPtr.Zero);
            Pass(w,h,screen,resolve,ref targets,IntPtr.Zero);
            psTextures(context,0,2,ref inputs);
            draw(context,3,0);
            psTextures(context,0,2,ref none);
            setTargets(context,0,ref none,IntPtr.Zero);
            ReadFrame(w,h);
        }
        void ReadFrame(int w,int h) {
            // Queue both transfers before waiting. Copy the result and release
            // the D3D maps before GDI+ starts drawing labels. Padded texture
            // rows are common on NVIDIA, especially after a window resize.
            copy(context,readHits,hits);
            copy(context,readColor,color);
            Mapped data;
            Check(map(context,readColor,0,1,0,out data),"Map(color)");
            try {
                var bits=Image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                try {
                    if(data.Pitch==w*4 && bits.Stride==w*4)
                        CopyMemory(bits.Scan0,data.Data,(UIntPtr)(w*h*4));
                    else for(int y=0;y<h;y++)
                        CopyMemory(bits.Scan0+y*bits.Stride,data.Data+y*data.Pitch,(UIntPtr)(w*4));
                }finally{Image.UnlockBits(bits);}
            }finally{unmap(context,readColor,0);}
            Check(map(context,readHits,0,1,0,out data),"Map(hits)");
            try {
                int row=2*w;
                if(data.Pitch==row*sizeof(float))Marshal.Copy(data.Data,hitData,0,row*h);
                else for(int y=0;y<h;y++)Marshal.Copy(data.Data+y*data.Pitch,hitData,y*row,row);
            }finally{unmap(context,readHits,0);}
        }
        internal float DepthAt(int x,int y) {
            if(hitData==null || x<0 || y<0 || x>=frameWidth || y>=frameHeight)return Single.MinValue;
            int k=(y*frameWidth+x)*2;
            return hitData[k]==0?Single.MinValue:hitData[k+1];
        }
        internal long Pick(Point pt) {
            if(hitData==null || pt.X<0 || pt.Y<0 || pt.X>=frameWidth || pt.Y>=frameHeight)return 0;
            int id=(int)hitData[(pt.Y*frameWidth+pt.X)*2];
            return id>0 && id<=batches.Count?batches[id-1].Owner:0;
        }
        public void Dispose() {
            if(context!=IntPtr.Zero && clearState!=null)clearState(context);
            ReleaseAll(surfaces);ReleaseAll(resources);
            Release(ref context);Release(ref device);
            if(Image!=null)Image.Dispose();
            Image=null;hitData=null;
        }
    }
}
