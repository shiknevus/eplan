using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.Gui;
using Eplan.EplApi.HEServices;
using ZBPlugins.Mounting;
using EplanEvent=Eplan.EplApi.ApplicationFramework.EventHandler;
[assembly: System.Reflection.AssemblyTitle("ZBPlugins.2026.v50")]
[assembly: System.Reflection.AssemblyVersion("5.1.0.0")]
namespace ZBPlugins {
 public class Module : IEplAddIn, IEplAddInShadowCopy {
   // EPLAN can shadow-copy only the managed DLL. Resolve the Rust executable
   // relative to the registered assembly, never the active project's directory.
   internal static string AssemblyPath=typeof(Module).Assembly.Location;
   static readonly string Version="v"+typeof(Module).Assembly.GetName().Version.ToString(3);
   public void OnBeforeInit(string originalAssemblyPath){
     if(!string.IsNullOrEmpty(originalAssemblyPath) && Path.IsPathRooted(originalAssemblyPath))
       AssemblyPath=originalAssemblyPath;
   }
   internal const string Tab="ZBPlugins", Group="2D布局标注", Check="ZBLabelCheck", Run="ZBLabelApply";
   internal const string AuditGroup="项目核查", Audit="ZBProjectCheck", AuditTitle="核查当前工程";
   internal const string PdfGroup="文件导出", Pdf="ZBExportPdf", PdfTitle="一键导出 PDF";
   internal const string PdfOptions="ZBExportPdfOptions",PdfOptionsTitle="PDF 导出选项";
   internal const string Maintenance="接线与报表", Macros="宏管理", Routing="3D布线";
   // GetDisplayString invokes EPLAN's renderer. Plain, language-independent
   // report cells and labels already contain the saved value.
   internal static string SavedText(Eplan.EplApi.DataModel.Graphics.TextBase text){
     var value=text.Contents.GetString(Eplan.EplApi.Base.ISOCode.Language.L___);
     return String.IsNullOrEmpty(value)?(text.GetDisplayString()??""):value;
   }
   internal static void Log(string s){
     try{
       string dir=Path.Combine(Path.GetDirectoryName(AssemblyPath),"logs");
       Directory.CreateDirectory(dir);
       File.AppendAllText(Path.Combine(dir,"ZBPlugins.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);
     }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
   }
   // Older workspaces can retain commands even after the old DLL is unregistered.
   // Remove only our own actions and leave groups containing user commands intact.
   static void RemoveCommands(RibbonBar bar,string tabName,string groupName,params string[] actions){
     foreach(string action in actions){
       var tab=bar.GetTab(tabName);
       var group=tab==null?null:tab.GetCommandGroup(groupName);
       if(group==null)return;
       var command=group.GetCommand(action);
       if(command!=null)command.Remove();
     }
     var parent=bar.GetTab(tabName);
     var remaining=parent==null?null:parent.GetCommandGroup(groupName);
     if(remaining!=null && remaining.IsCustom && remaining.Commands.Count==0)remaining.Remove();
   }
   static void RemoveEmptyTab(RibbonBar bar,string name){
     var tab=bar.GetTab(name);
     if(tab!=null && tab.IsCustom && tab.CommandGroups.Length==0)tab.Remove();
   }
   static void RemoveLegacy(RibbonBar bar){
     const string old="自动出图";
     var tab=bar.GetTab(old);
     if(tab==null)return;
     // Historical group captions varied by project. Match our retired command IDs
     // on the old tab without using a drawing or project name as a selector.
     foreach(var group in tab.CommandGroups.Where(q=>q.IsCustom).ToArray()){
       var actions=group.Commands.Values.Where(c=>c.IsCustom).Select(c=>c.ActionCommandLine)
         .Where(s=>s==Check || s==Run || s=="ZBPdfByLocation" || s=="ZBPdfByPlant" ||
             (group.Name==AuditGroup && System.Text.RegularExpressions.Regex.IsMatch(s??"",@"^ZBY[0-9]{3}Check$")))
         .ToArray();
       if(actions.Length!=0)RemoveCommands(bar,old,group.Name,actions);
     }
     RemoveEmptyTab(bar,old);
   }
   static string MountButton(RibbonCommandGroup group,CommandLineInterpreter cli,string id,string name,string tip,string description) {
     var line=RailTools.Command(id,cli.IsExecutable);
     var retired=group.GetCommand(line==id?RailTools.Compatible(id):id);
     if(retired!=null && retired.IsCustom && retired.Text==name)retired.Remove();
     if(group.GetCommand(line)==null)group.AddCommand(name,line,tip,description);
     return line;
   }
   // Saved workspaces predate the installation commands. Put the new group
   // beside routing, even when all the other groups already exist.
   internal static int MountPosition(string[] groups) {
     int at=Array.IndexOf(groups,Routing);
     if(at>=0)return at;
     at=Array.IndexOf(groups,Group);
     return at>=0?at+1:groups.Length;
   }
   internal static bool MountButtonOwned(string line,string caption) {
     return RailTools.Actions.Any(id=>(id==line || RailTools.Compatible(id)==line) &&
         RailTools.Dispatch(id,mode=>caption==RailTools.Title(mode)));
   }
   static RibbonCommandGroup MountGroup(RibbonTab tab) {
     var group=tab.GetCommandGroup(RailTools.Group);
     var names=tab.CommandGroups.Select(g=>g.Name).ToArray();
     var others=names.Where(n=>n!=RailTools.Group).ToArray();
     int target=MountPosition(others);
     if(group!=null && group.IsCustom && Array.IndexOf(names,RailTools.Group)!=target) {
       // Do not recreate a group that has been extended by the user.
       if(group.GetCommands(false).Values.All(c=>c!=null && c.IsCustom && MountButtonOwned(c.ActionCommandLine,c.Text))) {
         group.Remove();
         group=tab.GetCommandGroup(RailTools.Group);
       }
     }
     if(group!=null)return group;
     if(target<others.Length) {
       try{group=tab.AddCommandGroup(RailTools.Group,target);}
       catch(Exception e){Log("3D安装组定位失败，将改为追加 "+e.Message);}
     }
     return group??tab.GetCommandGroup(RailTools.Group)??tab.AddCommandGroup(RailTools.Group);
   }
   EplanEvent workspace,mainStart;
   bool active,binding;
   void Bind(string source) {
     if(!active || binding)return;
     try {
       new RibbonBar().AddDelayedAction(ready=>{
         if(!active || binding)return;
         binding=true;
         try {
           // Refresh once when all edits are complete. Then query the native
           // bar again so the log is not just the in-progress collection.
           using(var bar=new RibbonBar(true))Populate(bar);
           using(var check=new RibbonBar()) {
             var tab=check.GetTab(Tab);
             var order=tab==null?"missing":String.Join(" / ",tab.CommandGroups.Select(g=>g.Name+"("+g.Commands.Count+")"));
             Log(Version+" ribbon verify "+source+" "+order);
           }
         }catch(Exception e){Log("功能区更新失败 "+source+" "+e);}
         finally{binding=false;}
       });
     }catch(Exception e){Log("功能区初始化失败 "+source+" "+e);}
   }
   static void Populate(RibbonBar bar){
       try{RemoveLegacy(bar);}catch(Exception e){Log("旧版功能区清理失败 "+e);}
       try{
         var t=bar.GetTab(Tab)??bar.AddTab(Tab);var g=t.GetCommandGroup(Group)??t.AddCommandGroup(Group);
         if(g.GetCommand(Check)==null)g.AddCommand("检查标注",Check,"预览标注范围","检查当前页或选中的模型视图，不写图");
         if(g.GetCommand(Run)==null)g.AddCommand("自动标注",Run,"补齐位号和箭头","优先生成原生位号和直引线。要转换手工位号，请同时选中模型视图和对应文字。");
         if(g.GetCommand(LayoutDetails.Id)==null)g.AddCommand(LayoutDetails.Title,LayoutDetails.Id,"核对模型部件和布局明细","导出当前布局页部件清单，更新嵌入报表或配置、编辑多列表格。");
         int viaRoutes=0;
         bool mounted=false;
         try {
           var rails=MountGroup(t);
           var cli=new CommandLineInterpreter();
           var mountLines=new[]{
             MountButton(rails,cli,RailTools.Insert,RailTools.InsertTitle,"根据元件占宽寻找导轨空位","把工程待安装元件或已有元件排入目标导轨，预览位置和接线。"),
             MountButton(rails,cli,RailTools.Move,RailTools.MoveTitle,"同轨移位或跨轨移动","保留组内间距、端板和原有连接。确认前核对接线。"),
             MountButton(rails,cli,RailTools.Check,RailTools.CheckTitle,"核对移位前的连接和线长","查看选中元件的两端连接点、线号和线长，可在本机保存移位前记录。"),
             MountButton(rails,cli,RailTools.Diff,RailTools.DiffTitle,"只复核移位影响的连接","与当前布局空间的上次记录比较，检查线长、端点和原路径。")};
           mounted=mountLines.All(line=>rails.GetCommand(line)!=null && cli.IsExecutable(line));
           viaRoutes=mountLines.Count(line=>line.StartsWith(DuctlessRoutes.Id,StringComparison.Ordinal));
         }catch(Exception e){Log("3D安装组更新失败 "+e);}
         var routes=t.GetCommandGroup(Routing)??t.AddCommandGroup(Routing);
         if(routes.GetCommand(DuctlessRoutes.Id)==null)routes.AddCommand(DuctlessRoutes.Title,DuctlessRoutes.Id,"在原模型中预览无槽布线路径","选择连接或点选接线口，按两端方向预览并生成原生路径。保留现有导线和线长。");
         int design=0;
         try{design=DesignTools.Add(t,routes);}catch(Exception e){Log("电气设计与布线工具更新失败 "+e);}
         var a=t.GetCommandGroup(AuditGroup)??t.AddCommandGroup(AuditGroup);
         if(a.GetCommand(Audit)==null)a.AddCommand(AuditTitle,Audit,"只读核查当前工程","按工程实际数据核对分册、目录、模型视图、报表和连接。");
         var pdf=t.GetCommandGroup(PdfGroup)??t.AddCommandGroup(PdfGroup);
         if(pdf.GetCommand(Pdf)==null)pdf.AddCommand(PdfTitle,Pdf,"按代号分册导出 PDF","按高层代号和位置代号组合分册，保存到项目的 doc\\output。文件名为 高层代号_位置代号_时间戳.pdf。");
         // Saved workspaces can retain the EDZ button in its original group.
         var oldEdz=pdf.GetCommand(PackageExport.Id);
         if(oldEdz!=null && oldEdz.IsCustom)oldEdz.Remove();
         if(pdf.GetCommand(PdfOptions)==null)pdf.AddCommand(PdfOptionsTitle,PdfOptions,"选择 PDF 范围和输出方式","合并全工程、勾选分册或页面，设置颜色、目录和文件名。");
         if(pdf.GetCommand(StepExport.Id)==null)pdf.AddCommand(StepExport.Title,StepExport.Id,"导出选中或当前布局空间","每个选中的布局空间保存为一份 STP。未选中时使用当前打开的布局空间。");
         var m=t.GetCommandGroup(Maintenance)??t.AddCommandGroup(Maintenance);
         if(m.GetCommand(TerminalDirection.Id)==null)m.AddCommand(TerminalDirection.Title,TerminalDirection.Id,"预览端子连接点说明","按三维连接点判断上下方向。保留人工说明和接线。");
         if(m.GetCommand(NativeTemplates.Id)==null)m.AddCommand(NativeTemplates.Title,NativeTemplates.Id,"提取原生报表模板","从当前工程的报表页提取模板，保留现有图纸。");
         if(m.GetCommand(ReportFields.Id)==null)m.AddCommand(ReportFields.Title,ReportFields.Id,"登记或恢复页属性","按完整页名、表格和筛选方案恢复重建页上的空白字段。");
         var h=t.GetCommandGroup(Macros)??t.AddCommandGroup(Macros);
         if(h.GetCommand(MacroAlignment.Id)==null)h.AddCommand(MacroAlignment.Title,MacroAlignment.Id,"检查工程宏路径","按宏库或所选清单核对工程引用。只更新勾选项，保留系统库。");
         var oldExport=h.GetCommand(MacroExport.Id);
         if(oldExport!=null && oldExport.IsCustom && oldExport.Text!=MacroExport.Title)oldExport.Remove();
         if(h.GetCommand(MacroExport.Id)==null)h.AddCommand(MacroExport.Title,MacroExport.Id,"生成窗口宏","按宏定义、布局空间或选中图元生成宏，保存到新目录并核对变体。");
         if(h.GetCommand(PackageExport.Id)==null)h.AddCommand(PackageExport.Title,PackageExport.Id,"按工程导出或重打包源文件","核对部件变型、宏和图片，批量生成 EDZ 和结果清单。");
         int edzTools=0;
         try{edzTools=Edz.EdzTools.Add(t);}catch(Exception e){Log("EDZ 管理工具更新失败 "+e);}
         Log(Version+" ribbon "+t.DisplayName+" groups="+t.CommandGroups.Length+" commands="+t.CommandGroups.Sum(grp=>grp.Commands.Count)
             +" edzTools="+edzTools
             +" routes="+(routes.GetCommand(DuctlessRoutes.Id)!=null)
             +" design="+design
             +" mounting="+mounted+" mountingVia3D="+viaRoutes
             +" check="+(g.GetCommand(Check)!=null)+" apply="+(g.GetCommand(Run)!=null)+" audit="+(a.GetCommand(Audit)!=null)
             +" pdf="+(pdf.GetCommand(Pdf)!=null)+" pdfOptions="+(pdf.GetCommand(PdfOptions)!=null)
             +" stp="+(pdf.GetCommand(StepExport.Id)!=null)+" edz="+(h.GetCommand(PackageExport.Id)!=null)
             +" details="+(g.GetCommand(LayoutDetails.Id)!=null)+" direction="+(m.GetCommand(TerminalDirection.Id)!=null)
             +" templates="+(m.GetCommand(NativeTemplates.Id)!=null)+" fields="+(m.GetCommand(ReportFields.Id)!=null)
             +" align="+(h.GetCommand(MacroAlignment.Id)!=null)+" generate="+(h.GetCommand(MacroExport.Id)!=null)
             +" legacyTab="+(bar.GetTab("自动出图")!=null));
       }catch(Exception e){Log(e.ToString());}
   }
   EplanEvent Listen(string name) {
     try {
       var listener=new EplanEvent("Eplan.EplApi."+name);
       listener.EplanEvent+=delegate{Bind(name);};
       return listener;
     }catch(Exception e){Log("功能区事件 "+name+" "+e);return null;}
   }
   void Disconnect() {
     active=false;
     if(workspace!=null){workspace.Dispose();workspace=null;}
     if(mainStart!=null){mainStart.Dispose();mainStart=null;}
   }
   public bool OnRegister(ref bool load){load=true;return true;}
   public bool OnInit(){return true;}
   public bool OnInitGui(){
     active=true;
     if(workspace==null)workspace=Listen("OnLoadWorkspace");
     if(mainStart==null)mainStart=Listen("OnMainStart");
     Bind("OnInitGui");return true;
   }
   public bool OnExit(){Disconnect();return true;}
   public bool OnUnregister(){
     Disconnect();
     using(var bar=new RibbonBar(true)){
       RemoveCommands(bar,Tab,Group,Check,Run,LayoutDetails.Id);
       RemoveCommands(bar,Tab,RailTools.Group,RailTools.Actions.Concat(RailTools.Actions.Select(RailTools.Compatible)).ToArray());
       RemoveCommands(bar,Tab,Routing,DesignTools.Commands(DesignTools.Routing).Concat(new[]{DuctlessRoutes.Id}).ToArray());
       RemoveCommands(bar,Tab,DesignTools.Group,DesignTools.Commands(DesignTools.Electrical));
       RemoveCommands(bar,Tab,AuditGroup,Audit);
       RemoveCommands(bar,Tab,PdfGroup,Pdf,PdfOptions,StepExport.Id,PackageExport.Id);
       RemoveCommands(bar,Tab,Maintenance,TerminalDirection.Id,NativeTemplates.Id,ReportFields.Id);
       RemoveCommands(bar,Tab,Macros,MacroAlignment.Id,MacroExport.Id,PackageExport.Id);
       RemoveCommands(bar,Tab,Edz.EdzTools.Group,Edz.EdzTools.Ids.Concat(Edz.EdzTools.Ids.Select(Edz.EdzTools.Compatible)).ToArray());
       RemoveEmptyTab(bar,Tab);
     }
     return true;
   }
   internal static bool Execute(bool write, bool silent){
     try{
       var ss=new SelectionSet{LockProjectByDefault=false,LockSelectionByDefault=false};
       var page=ss.CurrentlyEdited as Page;
       var selection=ss.Selection ?? new StorableObject[0];
       var project=ss.GetCurrentProject(false);
       ToolUi.Require(project!=null,"请先在页导航器中激活工程。");
       if(!write && !silent)page=Layout.ForCheck(project,page,ref selection);
       if(!silent && !selection.Any(s=>s is Placement) && (page==null || !page.Project.Equals(project) || !Layout.HasViews(page))){
         page=Layout.Choose(project,page,write?"自动标注":"检查标注");
         if(page==null)return true;
       }
       ToolUi.Require(page!=null && page.Project.Equals(project),"当前编辑页与激活的工程不一致，请先激活目标页。");
       var review=write || silent?null:new LabelReview();
       Func<JobStatus,string> run=job=>{
         job.Report("正在读取模型视图 - "+page.Name);
         string text=null;
         System.Action inspect=()=>{
           text=PageLabels.Inspect(page,selection,write,review,job);
           job.Check();
         };
         if(write){
           if(page.Project.IsReadOnly)throw new InvalidOperationException("请打开可编辑的模型视图页。");
           ToolUi.Commit(page.Project,"模型视图自动标注",inspect);
         }else inspect();
         return text;
       };
       var result=silent?run(new JobStatus()):CommandHost.Run(write?"自动标注":"检查标注",run);
       Log(Version+" "+(write?"apply ":"check ")+result);
       if(review!=null){
         using(var dlg=review.Dialog(page.Name,result,Navigation.Point(page,"布局页"),t=>Navigation.Open(project,t)))dlg.ShowDialog();
       }else if(!silent)ToolUi.Notice(result,Group);
       return true;
     }catch(System.OperationCanceledException){
       return true;
     }catch(Exception e){
       Log(e.ToString());if(!silent)ToolUi.Notice(e.Message,Group,warning:true);return false;
     }
   }
 }
 public class AuditAction:IEplAction {
   public bool OnRegister(ref string name,ref int n){name=Module.Audit;n=25;return true;}
   public bool Execute(ActionCallingContext ctx){
     string silent="";
     try {
       ctx.GetParameter("SILENT",ref silent);
       var selection=new SelectionSet{LockProjectByDefault=false,LockSelectionByDefault=false};
       var project=selection.GetCurrentProject(false);
       if(silent=="1"){
         ctx.AddParameter("RESULT",ProjectAudit.Read(project));
         return true;
       }
       var report=CommandHost.Run(Module.AuditTitle,job=>
         ProjectAudit.Collect(project,s=>{job.Check();job.Report(s);},job.Check));
       using(var dialog=new AuditDialog(report,t=>Navigation.Open(project,t)))dialog.ShowDialog();
       return true;
     }catch(System.OperationCanceledException){
       return true;
     }catch(Exception e){
       Module.Log(e.ToString());
       if(silent!="1")ToolUi.Notice(e.Message,Module.AuditGroup,warning:true);
       return false;
     }
   }
   public void GetActionProperties(ref ActionProperties p){}
 }
 public class CheckAction:IEplAction {
   public bool OnRegister(ref string name,ref int n){name=Module.Check;n=25;return true;}
   public bool Execute(ActionCallingContext ctx){string silent="";ctx.GetParameter("SILENT",ref silent);return Module.Execute(false,silent=="1");}
   public void GetActionProperties(ref ActionProperties p){}
 }
 public class ApplyAction:IEplAction {
   public bool OnRegister(ref string name,ref int n){name=Module.Run;n=25;return true;}
   public bool Execute(ActionCallingContext ctx){return Module.Execute(true,false);}
   public void GetActionProperties(ref ActionProperties p){}
 }
}
