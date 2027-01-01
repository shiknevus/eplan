using System;
using System.Linq;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.Gui;
using ZBPlugins.Electrical;

namespace ZBPlugins {
    internal static class DesignTools {
        internal const string Group="电气设计",Parameter="ZBTOOL";
        internal static readonly string[] Routing={"ZBRouteCheck","ZBWireTrace","ZBRouteSelected","ZBWireReview","ZBBundlePlan"};
        internal static readonly string[] Electrical={"ZBInterfaceCheck","ZBPinMap","ZBCircuitTrace"};
        internal static readonly string[] Titles={"布线前检查","三维查线","局部重布线","布线工艺检查","智能线束规划","接口管理器","连接器针脚管理","跨页电路追踪"};
        static readonly string[] Help={
            "核对图纸、安装件、三维连接点、出线方向和路径断点。",
            "按线号、设备、针脚和路径查找实际三维导线与端点。",
            "明确勾选后按原布线方式重布，核对端点、路径、线长和其他连接。",
            "切换外径干涉、线槽占用、槽口、弯曲半径和强弱电分离检查。",
            "比较短路径、少弯、共用主干和均衡方案，预览分支与扎带。",
            "导入接口表，核对多线图上的设备、插头、针脚、信号、电位、方向和对端。",
            "查找空闲、已用、重名、预留、超接针脚，按连接点定位。",
            "沿连接和对应针脚追踪分支、端子、电缆芯和终点。"};
        internal static string Compatible(string id){return DuctlessRoutes.Id+" /"+Parameter+":"+id;}
        internal static string[] Commands(string[] ids){return ids.Concat(ids.Select(Compatible)).ToArray();}
        internal static int Add(RibbonTab tab,RibbonCommandGroup routes){
            var cli=new CommandLineInterpreter();
            var electric=tab.GetCommandGroup(Group)??tab.AddCommandGroup(Group);
            int i=0,count=0;
            foreach(var id in Routing.Concat(Electrical)){
                var group=i<Routing.Length?routes:electric;
                var line=cli.IsExecutable(id)?id:Compatible(id);
                var prior=group.GetCommand(line==id?Compatible(id):id);
                if(prior!=null && prior.IsCustom && prior.Text==Titles[i])prior.Remove();
                if(group.GetCommand(line)==null)group.AddCommand(Titles[i],line,Titles[i],Help[i]);
                if(group.GetCommand(line)!=null && cli.IsExecutable(line))count++;
                i++;
            }
            return count;
        }
        static bool Circuit(CircuitMode kind){
            string title=CircuitDialog.Titles[(int)kind];
            return ToolUi.Execute(title,(p,ss)=>{
                bool importing=kind==CircuitMode.Interfaces;
                Func<JobStatus,CircuitBook> read=job=>{
                    var selection=ss.Selection??new StorableObject[0];
                    return new CircuitNative(p,selection,job,true).Capture(p,importing?8:0,importing?86:100,deferLocations:true);
                };
                // Without an input table the interface window has no rows to
                // compare. Keep file selection and parsing ahead of the API scan.
                var data=importing?new CircuitBook{Project=p.ProjectName,Path=p.ProjectLinkFilePath}:CommandHost.Run(title,read);
                using(var dialog=new CircuitDialog(data,kind,target=>Navigation.Open(p,target),load:importing?read:null,
                    locations:wire=>CircuitNative.ModelPoints(p,wire)))
                    dialog.ShowDialog();
                return null;
            });
        }
        internal static bool Dispatch(string id){
            switch((id??"").ToUpperInvariant()){
                case "ZBROUTECHECK":return WireTools.Execute(WireMode.Check);
                case "ZBWIRETRACE":return WireTools.Execute(WireMode.Trace);
                case "ZBROUTESELECTED":return WireTools.Execute(WireMode.Reroute);
                case "ZBWIREREVIEW":return WireTools.Execute(WireMode.Clearance);
                case "ZBBUNDLEPLAN":return DuctlessRoutes.Execute(true);
                case "ZBINTERFACECHECK":return Circuit(CircuitMode.Interfaces);
                case "ZBPINMAP":return Circuit(CircuitMode.Pins);
                case "ZBCIRCUITTRACE":return Circuit(CircuitMode.Trace);
                default:return false;
            }
        }
    }

    public sealed class RouteCheckAction:IEplAction {
        const string Id="ZBRouteCheck";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class WireTraceAction:IEplAction {
        const string Id="ZBWireTrace";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class RouteSelectedAction:IEplAction {
        const string Id="ZBRouteSelected";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class WireReviewAction:IEplAction {
        const string Id="ZBWireReview";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class BundlePlanAction:IEplAction {
        const string Id="ZBBundlePlan";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class InterfaceCheckAction:IEplAction {
        const string Id="ZBInterfaceCheck";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class PinMapAction:IEplAction {
        const string Id="ZBPinMap";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class CircuitTraceAction:IEplAction {
        const string Id="ZBCircuitTrace";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return DesignTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
