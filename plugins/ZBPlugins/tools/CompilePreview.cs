using System;
using System.IO;
using System.Runtime.InteropServices;

// Compile the plugin's own HLSL during the build. EPLAN shadow copies just
// the assembly, so the preview must not depend on files beside the DLL.
internal static class CompilePreview {
    [ComImport,Guid("8BA5FB08-5195-40E2-AC58-0D989C3A0102"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Blob {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] UIntPtr GetBufferSize();
    }
    [DllImport("d3dcompiler_47.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
    static extern int D3DCompile(byte[] text,UIntPtr length,string name,IntPtr defines,IntPtr include,
        string entry,string target,uint options,uint effects,out Blob code,out Blob messages);

    static void Main(string[] args) {
        byte[] text=File.ReadAllBytes(args[0]);
        foreach(string entry in new[]{"Project","Light","Screen","Resolve"}) {
            string target=entry=="Project" || entry=="Screen"?"vs_5_0":"ps_5_0";
            Blob code,messages;
            int hr=D3DCompile(text,(UIntPtr)text.Length,Path.GetFileName(args[0]),IntPtr.Zero,IntPtr.Zero,
                entry,target,1<<15,0,out code,out messages);
            try {
                if(messages!=null)Console.Error.WriteLine(Marshal.PtrToStringAnsi(messages.GetBufferPointer()));
                if(hr<0){Environment.ExitCode=1;return;}
                byte[] data=new byte[code.GetBufferSize().ToUInt32()];
                Marshal.Copy(code.GetBufferPointer(),data,0,data.Length);
                File.WriteAllBytes(Path.Combine(args[1],entry+".cso"),data);
            }finally{
                if(code!=null)Marshal.ReleaseComObject(code);
                if(messages!=null)Marshal.ReleaseComObject(messages);
            }
        }
    }
}
