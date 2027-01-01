using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.HEServices;
using ZBPlugins.Mounting;

namespace ZBPlugins {
    public sealed class RailInsertAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=RailTools.Insert;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return RailTools.Execute(RailMode.Insert);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class RailMoveAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=RailTools.Move;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return RailTools.Execute(RailMode.Move);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class RailCheckAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=RailTools.Check;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return RailTools.Execute(RailMode.Inspect);}
        public void GetActionProperties(ref ActionProperties p){}
    }
    public sealed class RailDiffAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=RailTools.Diff;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return RailTools.Execute(null);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}

namespace ZBPlugins.Mounting {
    internal static class RailTools {
        internal const string Group="3D安装",Insert="ZBRailInsert",Move="ZBRailMove",Check="ZBWireBeforeMove",Diff="ZBWireDiff";
        internal const string InsertTitle="导轨智能插入",MoveTitle="成组移动",CheckTitle="移位前接线核对",DiffTitle="布线差异检查";
        // P8 can keep a previously registered action list even when it
        // successfully loads a new DLL. Use a parameter on the existing
        // 3D action for those profiles. Never re-register a live add-in.
        internal const string Parameter="ZBMOUNT";
        internal static readonly string[] Actions={Insert,Move,Check,Diff};
        internal static string Compatible(string id){return DuctlessRoutes.Id+" /"+Parameter+":"+id;}
        internal static string Command(string id,Func<string,bool> available) {
            return available(id)?id:Compatible(id);
        }
        internal static bool Dispatch(string id,Func<RailMode?,bool> execute) {
            if(String.Equals(id,Insert,StringComparison.OrdinalIgnoreCase))return execute(RailMode.Insert);
            if(String.Equals(id,Move,StringComparison.OrdinalIgnoreCase))return execute(RailMode.Move);
            if(String.Equals(id,Check,StringComparison.OrdinalIgnoreCase))return execute(RailMode.Inspect);
            if(String.Equals(id,Diff,StringComparison.OrdinalIgnoreCase))return execute(null);
            return false;
        }
        internal static string Title(RailMode? mode){
            return mode==RailMode.Insert?InsertTitle:mode==RailMode.Move?MoveTitle:mode==RailMode.Inspect?CheckTitle:DiffTitle;
        }
        internal static bool Execute(RailMode? mode) {
            return ToolUi.Execute(Title(mode),(project,ss)=>Run(mode,project,ss));
        }
        internal static bool FromPreview(RailMode? mode,InstallationSpace space,StorableObject[] selection) {
            return ToolUi.Execute(Title(mode),(project,ss)=>RunInSpace(mode,project,space,selection));
        }
        static InstallationSpace Of(Placement3D part){
            return part==null?null:(part as InstallationSpace)??part.InstallationSpace;
        }
        internal static InstallationSpace Choose(string title,Project project,SelectionSet ss,StorableObject[] selection) {
            var spaces=new List<InstallationSpace>();
            foreach(var obj in selection){
                var group=obj as Group3D;
                var wire=obj as Connection3D;
                if(wire==null && obj is Connection)wire=((Connection)obj).Connection3D;
                var parts=wire!=null?new Placement3D[]{wire.StartObject,wire.EndObject}:
                    group==null?new[]{RailNative.AsPart(obj)}:group.SubPlacement3Ds;
                foreach(var part in parts){
                    var s=Of(part);
                    if(s!=null && s.IsValid && !spaces.Any(x=>x.Equals(s)))spaces.Add(s);
                }
            }
            ToolUi.Require(spaces.Count<=1,"选中元件分属多个布局空间，请在一个布局空间内操作。");
            if(spaces.Count!=0)return spaces[0];
            var current=Of(ss.CurrentlyEdited as Placement3D);
            if(current!=null && current.IsValid && project.Equals(current.Project))return current;
            var opened=(ss.OpenedInstallationSpaces??new InstallationSpace[0]).Where(x=>x.IsValid && project.Equals(x.Project)).ToArray();
            if(opened.Length==1)return opened[0];
            var list=project.InstallationSpaces;
            ToolUi.Require(list.Length>0,"工程中没有布局空间。");
            if(list.Length==1)return list[0];
            var names=list.Select(s=>s.VisibleName+"  ["+s.ObjectIdentifier+"]").ToArray();
            var answer=ToolUi.Options(ToolUi.Caption(project.ProjectName,title),
                "请选择本次操作的布局空间。也可以在 EPLAN 中先选中目标导轨或元件。",
                new ToolUi.Input("布局空间",names[0],choices:names));
            return answer==null?null:list[Array.IndexOf(names,answer[0])];
        }
        static void ShowDiff(Project project,InstallationSpace space,RailRecord record,string notice) {
            var scope=new RailNative(project,space);
            var result=CommandHost.Run(DiffTitle,job=>scope.Compare(record,job));
            long[] review;
            using(var dlg=new RailDiffDialog(scope.Book,record,result,notice,(owner,row)=>{
                var wire=row.After??row.Before;
                var points=ToolUi.Children(space).OfType<Function3D>().Where(x=>x.ObjectIdentifier==wire.A.Device ||
                    x.ObjectIdentifier==wire.B.Device).Select(x=>Navigation.Point(x,x.ObjectIdentifier==wire.A.Device?"源连接点":"目标连接点",
                    x.ObjectIdentifier==wire.A.Device?wire.A.Label:wire.B.Label)).ToArray();
                Navigation.Go(owner,points,target=>Navigation.Open(project,target));
            })){
                dlg.ShowDialog();review=dlg.ReviewIds;
            }
            if(review!=null)WireTools.Open(project,space,new StorableObject[0],WireMode.Reroute,review);
        }
        static string Run(RailMode? mode,Project p,SelectionSet ss) {
            string title=Title(mode);
            var selection=(ss.Selection??new StorableObject[0]).Where(s=>s!=null && s.IsValid && p.Equals(s.Project)).ToArray();
            var s3=Choose(title,p,ss,selection);
            if(s3==null)return null;
            return RunInSpace(mode,p,s3,selection);
        }
        static string RunInSpace(RailMode? mode,Project p,InstallationSpace s3,StorableObject[] selection) {
            var native=new RailNative(p,s3,selection);
            return Process(mode,p,s3,native,RailRecord.Location(native.Book));
        }
        static string Process(RailMode? mode,Project p,InstallationSpace s3,RailNative native,string path) {
            string title=Title(mode);
            var book=native.Book;
            if(!mode.HasValue) {
                var last=RailRecord.Load(path,book);
                ToolUi.Require(last!=null,book.Space+" 还没有移位前记录。请先使用「移位前接线核对」保存记录，或使用安装工具移动现有元件。");
                ShowDiff(p,s3,last,"");
                return null;
            }
            CommandHost.Run(title,job=>{
                var scan=native.Scan(mode.Value,job);job.Check();return scan;
            });
            RailPlan plan;
            using(var dlg=new RailDialog(book,mode.Value,native.ReadAnchors)){
                if(dlg.ShowDialog()!=DialogResult.OK)return null;
                plan=dlg.Approved;
            }
            if(plan==null)return null;
            if(mode==RailMode.Inspect){
                var snapshot=RailRecord.Capture(book,plan.Items.Select(x=>x.Part));
                snapshot.Save(path);
                return "已在本机保存 "+book.Space+" 的 "+snapshot.Devices.Count+" 个元件和 "+snapshot.Wires.Count+
                    " 条连接。工程未修改。\r\n移位后可在同一布局空间运行「布线差异检查」。";
            }
            var before=CommandHost.Run(title,job=>native.Apply(plan,title,job));
            int added=plan.Changes.Count(x=>x.Part.Pending);
            string message="已在 "+plan.Target.Name+" "+
                (added==0?"":"新装 "+added+" 个")+(added>0 && before.Devices.Count>0?"，":"")+
                (before.Devices.Count==0?"":"移动 "+before.Devices.Count+" 个")+"。";
            Module.Log(title+" "+message);
            if(before.Devices.Count==0)return message+" 请按需更新三维连接。";
            // The project transaction has committed. Report file or review
            // errors separately and never imply that the move was undone.
            try{before.Save(path);}
            catch(Exception e){
                Module.Log("保存移位前记录失败 "+e);
                message+=" 本机记录保存失败，本次仅即时核对。";
                ToolUi.Notice(message+"\r\n"+e.Message,title,warning:true);
            }
            try{ShowDiff(p,s3,before,message);}
            catch(System.OperationCanceledException){return message+" 已停止差异检查。";}
            catch(Exception e){
                Module.Log("移位后差异检查失败 "+e);
                ToolUi.Notice(message+"\r\n差异检查未完成。"+e.Message,title,warning:true);
            }
            return null;
        }
    }
}
