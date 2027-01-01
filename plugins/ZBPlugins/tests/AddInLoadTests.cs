using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;

// Exercise the built add-in, not a test executable with a copy of its sources.
// Assembly.GetTypes includes internal services discovered by the EPLAN loader.
internal static class AddInLoadTests {
    static void Require(bool ok,string message) {
        if(!ok)throw new InvalidOperationException(message);
    }
    [STAThread]
    public static int Main(string[] args) {
        try {
            var sdk=Path.GetFullPath(args[0]);
            Environment.SetEnvironmentVariable("PATH",sdk+";"+Environment.GetEnvironmentVariable("PATH"));
            AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
                string path=Path.Combine(sdk,new AssemblyName(e.Name).Name+".dll");
                return File.Exists(path)?Assembly.LoadFrom(path):null;
            };
            Check(Assembly.Load(File.ReadAllBytes(args[1])));
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Check(Assembly assembly) {
        var commands=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var progress=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int modules=0;
        foreach(var type in assembly.GetTypes().Where(t=>t.IsClass && !t.IsAbstract)) {
            if(!type.GetInterfaces().Any(i=>i.FullName.StartsWith("Eplan.EplApi.",StringComparison.Ordinal) &&
                i.Name.StartsWith("IEpl",StringComparison.Ordinal)))continue;
            object service;
            try{service=Activator.CreateInstance(type);}
            catch(Exception ex){throw new InvalidOperationException("EPLAN cannot construct "+type.FullName,ex);}
            var module=service as IEplAddIn;
            var action=service as IEplAction;
            var sink=service as IEplProgress;
            if(module!=null) {
                bool load=false;
                Require(module.OnRegister(ref load) && load,"Cannot register "+type.FullName);
                modules++;
            }
            if(action!=null) {
                string id="";int ordinal=0;
                Require(action.OnRegister(ref id,ref ordinal) && !String.IsNullOrWhiteSpace(id) && commands.Add(id),
                    "Invalid or duplicate action "+type.FullName);
            }
            if(sink!=null) {
                string name="";int ordinal=0;bool offline=false;
                Require(sink.OnRegister(ref name,ref ordinal,ref offline) && !String.IsNullOrWhiteSpace(name) && progress.Add(name),
                    "Invalid or duplicate progress service "+type.FullName);
                sink.CreateProgressWindow();
                try {
                    sink.ResetCanceled();
                    sink.SetAllowCancel(true);
                    sink.BeginPartCalled(1,"加载测试");
                    sink.SetProgressStep(1,50);
                    Require(!sink.CancelPressed() && sink.GetLevelCount()>0 && sink.GetTitle()!=null,"Invalid idle progress service "+type.FullName);
                    sink.EndPartCalled(1,"加载测试");
                }finally{sink.DestroyProgressWindow();}
            }
        }
        Require(modules==1 && commands.Count==34 && progress.Count==1,"Unexpected EPLAN service count");
        foreach(var name in new[]{"ZBRailInsert","ZBRailMove","ZBWireBeforeMove","ZBWireDiff",
            "ZBEdzBrowse","ZBEdzExtract","ZBEdzPreview","ZBEdzStandardize","ZBEdzImport","ZBEdzCompare","ZBEdzCheck","ZBStepToEdz",
            "ZBRouteCheck","ZBWireTrace","ZBRouteSelected","ZBWireReview","ZBBundlePlan","ZBInterfaceCheck","ZBPinMap","ZBCircuitTrace"})
            Require(commands.Contains(name),"Missing action "+name);
        Console.WriteLine("ZBPlugins add-in activation passed: {0}, {1} module, {2} actions, {3} progress service.",
            assembly.GetName().Version,modules,commands.Count,progress.Count);
    }
}
