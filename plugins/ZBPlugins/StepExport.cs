using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.Graphics;
using Eplan.EplApi.HEServices;

namespace ZBPlugins {
    internal static class StepExport {
        internal const string Id="ZBExportStp",Title="一键导出 STP";

        static InstallationSpace SpaceOf(StorableObject item) {
            if(item==null || !item.IsValid)return null;
            var view=item as ViewPlacement;
            if(view!=null)return view.InstallationSpace;
            var part=item as ViewPart;
            if(part!=null)item=Layout.Source(part);
            var placement=item as Placement3D;
            return placement==null?null:(placement as InstallationSpace)??placement.InstallationSpace;
        }
        internal static InstallationSpace[] Resolve(Project project,IEnumerable<StorableObject> selection,
                StorableObject edited,IEnumerable<InstallationSpace> opened,Func<InstallationSpace[],int> choose) {
            var picked=new List<InstallationSpace>();
            foreach(var item in selection) {
                var wire=item as Connection3D;
                if(wire!=null) {
                    var start=SpaceOf(wire.StartObject);
                    var end=SpaceOf(wire.EndObject);
                    ToolUi.Require(start!=null && start.Equals(end),"所选三维连接没有唯一的布局空间。请直接选择布局空间。");
                    picked.Add(start);
                }else{
                    var space=SpaceOf(item);
                    if(space!=null)picked.Add(space);
                    else if(item is Placement3D || item is ViewPart || item is ViewPlacement)
                        throw new InvalidOperationException("所选对象的布局空间已失效，请重新选择。");
                }
            }
            if(picked.Count>0) {
                ToolUi.Require(picked.All(x=>x.IsValid && project.Equals(x.Project)),"请仅选择当前工程中的布局空间。");
                return picked.GroupBy(x=>x.ObjectIdentifier).Select(g=>g.First()).ToArray();
            }
            var active=SpaceOf(edited);
            if(active!=null && active.IsValid && project.Equals(active.Project))return new[]{active};
            var list=opened.Where(o=>o!=null && o.IsValid && project.Equals(o.Project))
                .GroupBy(x=>x.ObjectIdentifier).Select(g=>g.First()).ToArray();
            ToolUi.Require(list.Length>0,"请打开或选中要导出 STP 的布局空间。");
            if(list.Length==1)return list;
            int index=choose(list);
            return index<0?new InstallationSpace[0]:new[]{list[index]};
        }
        internal static string Write(Project p,InstallationSpace[] spaces,string folder,JobStatus job) {
            ToolUi.Require(spaces.Length>0 && spaces.All(x=>x!=null && x.IsValid && p.Equals(x.Project)),
                "待导出的布局空间无效，请重新选择。");
            var time=DateTime.Now;
            var files=new List<string>();
            using(var exporter=new Export3D()) {
                foreach(var space in spaces) {
                    job.Check();
                    int index=files.Count;
                    var name=space.VisibleName;
                    if(String.IsNullOrWhiteSpace(name))name="空间_"+space.ObjectIdentifier;
                    string stage="正在导出 STP  "+(index+1)+" / "+spaces.Length+"  "+name;
                    job.Report(stage,index*100/spaces.Length);
                    try{
                        string file=PdfOutput.SaveStep(folder,p.ProjectName+"_"+name,time,path=>
                            new NativeProgress(stage,job,n=>job.Report(stage,(100*index+n*98/100)/spaces.Length))
                                .Run(()=>exporter.InstallationSpacesToStep(new[]{space},path,false)));
                        files.Add(file);
                        Module.Log("STP "+space.ObjectIdentifier+" "+Path.Combine(folder,file));
                    }catch(System.OperationCanceledException){throw;}
                    catch(Exception ex){
                        throw new InvalidOperationException("布局空间 "+name+" 导出失败。已完成 "+files.Count+" / "+spaces.Length+
                            " 份。\r\n"+folder+"\r\n"+ex.Message,ex);
                    }
                }
            }
            job.Report("STP 已导出",100);
            return "已导出 "+files.Count+" 份 STP。\r\n"+folder+"\r\n\r\n"+String.Join("\r\n",files.Take(12));
        }
        internal static string Run(Project project,SelectionSet ss) {
            var spaces=Resolve(project,ss.Selection??new StorableObject[0],ss.CurrentlyEdited,
                ss.OpenedInstallationSpaces??new InstallationSpace[0],list=>{
                    var names=list.Select(x=>x.VisibleName+"  ["+x.ObjectIdentifier+"]").ToArray();
                    var result=ToolUi.Options(Title,"已打开多个布局空间，请选择本次导出的空间。",
                        new ToolUi.Input("布局空间",names[0],choices:names));
                    return result==null?-1:Array.IndexOf(names,result[0]);
                });
            if(spaces.Length==0)return null;
            string folder=PdfOutput.DirectoryFor(project.ProjectLinkFilePath);
            return CommandHost.Run(Title,job=>Write(project,spaces,folder,job));
        }
    }
    public sealed class StepAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=StepExport.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(StepExport.Title,StepExport.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
