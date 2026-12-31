using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ZBPlugins {
    // Minimal x64 D3D11 interop. EPLAN shadow copies the add-in DLL alone.
    // Own a separate device and immediate context, never change host state.
    // The slot numbers below include IUnknown and the inherited SDK methods.
    internal sealed partial class GpuRaster {
        [DllImport("dxgi.dll",ExactSpelling=true)]
        static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
        [DllImport("d3d11.dll",ExactSpelling=true)]
        static extern int D3D11CreateDevice(IntPtr adapter,int driverType,IntPtr software,int flags,
            ref int levels,int count,int sdk,out IntPtr device,out int level,out IntPtr context);
        [DllImport("kernel32.dll",EntryPoint="RtlMoveMemory",ExactSpelling=true)]
        static extern void CopyMemory(IntPtr to,IntPtr from,UIntPtr bytes);

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct AdapterDesc {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
            public int Vendor,Device,Subsystem,Revision;
            public UIntPtr VideoMemory,SystemMemory,SharedMemory;
            public long Luid;
            public int Flags;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BufferDesc {public int Bytes,Usage,Bind,Access,Misc,Stride;}
        [StructLayout(LayoutKind.Sequential)]
        struct InitialData {public IntPtr Data;public int RowPitch,SlicePitch;}
        [StructLayout(LayoutKind.Sequential)]
        struct TextureDesc {
            public int Width,Height,Mips,Layers,Format,Samples,Quality,Usage,Bind,Access,Misc;
        }
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Ansi)]
        struct InputElement {
            [MarshalAs(UnmanagedType.LPStr)] public string Semantic;
            public int Index,Format,Slot,Offset,Classification,Step;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct RasterDesc {
            public int Fill,Cull,Front,DepthBias;
            public float Clamp,Slope;
            public int DepthClip,Scissor,Multisample,LineAA;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Viewport {public float X,Y,Width,Height,MinDepth,MaxDepth;}
        [StructLayout(LayoutKind.Sequential)]
        struct Mapped {public IntPtr Data;public int Pitch,SlicePitch;}
        [StructLayout(LayoutKind.Sequential)]
        struct Pair {public IntPtr First,Second;}

        delegate int EnumAdapter(IntPtr factory,int index,int preference,ref Guid iid,out IntPtr adapter);
        delegate int GetDesc(IntPtr adapter,out AdapterDesc desc);
        delegate int CreateBuffer(IntPtr dev,ref BufferDesc desc,ref InitialData data,out IntPtr buffer);
        delegate int CreateTexture(IntPtr dev,ref TextureDesc desc,IntPtr data,out IntPtr texture);
        delegate int CreateView(IntPtr dev,IntPtr texture,IntPtr desc,out IntPtr view);
        delegate int CreateShader(IntPtr dev,byte[] code,UIntPtr size,IntPtr link,out IntPtr shader);
        delegate int CreateLayout(IntPtr dev,[In] InputElement[] layout,int count,byte[] code,UIntPtr size,out IntPtr value);
        delegate int CreateState(IntPtr dev,ref RasterDesc desc,out IntPtr state);
        delegate void SetConstants(IntPtr ctx,int start,int count,ref IntPtr buffer);
        delegate void SetTextures(IntPtr ctx,int start,int count,ref Pair textures);
        delegate void SetShader(IntPtr ctx,IntPtr shader,IntPtr instances,int count);
        delegate void DrawIndexed(IntPtr ctx,int count,int start,int baseVertex);
        delegate void Draw(IntPtr ctx,int count,int start);
        delegate int MapTexture(IntPtr ctx,IntPtr resource,int index,int type,int flags,out Mapped data);
        delegate void UnmapTexture(IntPtr ctx,IntPtr resource,int index);
        delegate void SetObject(IntPtr ctx,IntPtr value);
        delegate void SetVertices(IntPtr ctx,int start,int count,ref IntPtr buffer,ref int stride,ref int offset);
        delegate void SetIndices(IntPtr ctx,IntPtr buffer,int format,int offset);
        delegate void SetTopology(IntPtr ctx,int primitive);
        delegate void SetTargets(IntPtr ctx,int count,ref Pair targets,IntPtr depth);
        delegate void SetViewport(IntPtr ctx,int count,ref Viewport rect);
        delegate void CopyResource(IntPtr ctx,IntPtr dst,IntPtr src);
        delegate void UpdateBuffer(IntPtr ctx,IntPtr dst,int index,IntPtr box,ref Frame data,int row,int slice);
        delegate void ClearTarget(IntPtr ctx,IntPtr target,ref Vector rgba);
        delegate void ClearDepth(IntPtr ctx,IntPtr target,int flags,float depth,byte stencil);
        delegate void ClearState(IntPtr ctx);

        // Cache all hot calls. In particular, drawing multiple device ranges
        // must not do a COM lookup or allocate a delegate for each range.
        SetConstants vsConstants,psConstants;
        SetTextures psTextures;
        SetShader vertexShader,pixelShader;
        DrawIndexed drawIndexed;
        Draw draw;
        MapTexture map;
        UnmapTexture unmap;
        SetObject inputLayout,rasterState;
        SetVertices setVertices;
        SetIndices setIndices;
        SetTopology topology;
        SetTargets setTargets;
        SetViewport viewport;
        CopyResource copy;
        UpdateBuffer update;
        ClearTarget clear;
        ClearDepth clearDepth;
        ClearState clearState;

        static T Method<T>(IntPtr instance,int slot) where T:class {
            var address=Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),IntPtr.Size*slot);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
        }
        static void Check(int hr,string call) {
            if(hr<0)throw new COMException(call+" (0x"+hr.ToString("X8")+")",hr);
        }
        static void Release(ref IntPtr obj) {
            if(obj!=IntPtr.Zero){Marshal.Release(obj);obj=IntPtr.Zero;}
        }
        static void ReleaseAll(List<IntPtr> list) {
            for(int i=list.Count-1;i>=0;i--)Marshal.Release(list[i]);
            list.Clear();
        }
        readonly List<IntPtr> resources=new List<IntPtr>(),surfaces=new List<IntPtr>();
        IntPtr device,context;
        internal string Adapter {get;private set;}
        void OpenDevice() {
            var factoryId=new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17"); // IDXGIFactory6
            var adapterId=new Guid("29038f61-3839-4626-91fd-086879011a05"); // IDXGIAdapter1
            IntPtr factory;
            Check(CreateDXGIFactory1(ref factoryId,out factory),"DXGI 1.6");
            try {
                var enumerate=Method<EnumAdapter>(factory,29);
                int result=unchecked((int)0x887A0002);
                for(int i=0;;i++) {
                    IntPtr adapter;
                    // DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, then the next
                    // available hardware adapter if the preferred one fails.
                    int hr=enumerate(factory,i,2,ref adapterId,out adapter);
                    if(hr==unchecked((int)0x887A0002))break;
                    Check(hr,"EnumAdapterByGpuPreference");
                    try {
                        AdapterDesc desc;
                        if(Method<GetDesc>(adapter,10)(adapter,out desc)<0 || (desc.Flags&2)!=0)continue;
                        int required=0xb000,level; // Feature level 11.0, Shader Model 5
                        result=D3D11CreateDevice(adapter,0,IntPtr.Zero,0x20,ref required,1,7,
                            out device,out level,out context);
                        if(result>=0){Adapter=desc.Name.Trim();return;}
                        Release(ref context);Release(ref device);
                    }finally{Release(ref adapter);}
                }
                Check(result,"D3D11CreateDevice");
            }finally{Release(ref factory);}
        }
        void BindMethods() {
            vsConstants=Method<SetConstants>(context,7);
            psTextures=Method<SetTextures>(context,8);
            pixelShader=Method<SetShader>(context,9);
            vertexShader=Method<SetShader>(context,11);
            drawIndexed=Method<DrawIndexed>(context,12);
            draw=Method<Draw>(context,13);
            map=Method<MapTexture>(context,14);
            unmap=Method<UnmapTexture>(context,15);
            psConstants=Method<SetConstants>(context,16);
            inputLayout=Method<SetObject>(context,17);
            setVertices=Method<SetVertices>(context,18);
            setIndices=Method<SetIndices>(context,19);
            topology=Method<SetTopology>(context,24);
            setTargets=Method<SetTargets>(context,33);
            rasterState=Method<SetObject>(context,43);
            viewport=Method<SetViewport>(context,44);
            copy=Method<CopyResource>(context,47);
            update=Method<UpdateBuffer>(context,48);
            clear=Method<ClearTarget>(context,50);
            clearDepth=Method<ClearDepth>(context,53);
            clearState=Method<ClearState>(context,110);
        }

        const int VertexBuffer=1,IndexBuffer=2,ConstantBuffer=4,ShaderResource=8,RenderTarget=32,DepthStencil=64;
        const int RgbaFloat=2,RgbFloat=6,RgFloat=16,RgUint=17,Depth32=40,Uint=42,Bgra8=87;
        IntPtr Buffer(Array values,int stride,int bind) {
            // Immutable mesh buffers, one small mutable frame buffer.
            var desc=new BufferDesc{Bytes=checked(values.Length*stride),Usage=bind==ConstantBuffer?0:1,Bind=bind};
            var pin=GCHandle.Alloc(values,GCHandleType.Pinned);
            try {
                var initial=new InitialData{Data=pin.AddrOfPinnedObject()};
                IntPtr buffer;
                Check(Method<CreateBuffer>(device,3)(device,ref desc,ref initial,out buffer),"CreateBuffer");
                resources.Add(buffer);return buffer;
            }finally{pin.Free();}
        }
        IntPtr Texture(int width,int height,int format,int bind) {
            var desc=new TextureDesc{Width=width,Height=height,Mips=1,Layers=1,Format=format,Samples=1,Bind=bind};
            if(bind==0){desc.Usage=3;desc.Access=0x20000;} // STAGING, CPU_ACCESS_READ
            IntPtr texture;
            Check(Method<CreateTexture>(device,5)(device,ref desc,IntPtr.Zero,out texture),"CreateTexture2D");
            surfaces.Add(texture);return texture;
        }
        IntPtr View(IntPtr texture,int bind) {
            int slot=bind==ShaderResource?7:bind==RenderTarget?9:10;
            IntPtr view;
            Check(Method<CreateView>(device,slot)(device,texture,IntPtr.Zero,out view),"CreateView");
            surfaces.Add(view);return view;
        }
        IntPtr Shader(string entry,bool vertex=false) {
            string name="ZBPlugins."+entry+".cso";
            byte[] code;
            using(var file=typeof(GpuRaster).Assembly.GetManifestResourceStream(name)) {
                if(file==null)throw new FileNotFoundException(name);
                using(var reader=new BinaryReader(file))code=reader.ReadBytes(checked((int)file.Length));
            }
            IntPtr shader;
            Check(Method<CreateShader>(device,vertex?12:15)(device,code,(UIntPtr)code.Length,IntPtr.Zero,out shader),entry);
            resources.Add(shader);
            if(entry=="Project") {
                var fields=new[]{new InputElement{Semantic="POSITION",Format=RgbFloat},
                    new InputElement{Semantic="COLOR",Format=RgUint,Offset=12}};
                Check(Method<CreateLayout>(device,11)(device,fields,fields.Length,code,(UIntPtr)code.Length,out layout),
                    "CreateInputLayout");
                resources.Add(layout);
            }
            return shader;
        }
        IntPtr TwoSided() {
            var desc=new RasterDesc{Fill=3,Cull=1,DepthClip=1}; // Solid, no back-face culling
            IntPtr value;
            Check(Method<CreateState>(device,22)(device,ref desc,out value),"CreateRasterizerState");
            resources.Add(value);return value;
        }
    }
}
