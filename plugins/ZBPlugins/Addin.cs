using System;
using System.IO;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.Gui;
using Eplan.EplApi.HEServices;
[assembly: System.Reflection.AssemblyTitle("ZBPlugins")]
[assembly: System.Reflection.AssemblyVersion("2.3.0.0")]
namespace ZBPlugins {
 public class Module : IEplAddIn, IEplAddInShadowCopy {
   // EPLAN can shadow-copy only the managed DLL. Resolve the Rust executable
   // relative to the registered assembly, never the active project's directory.
   internal static string AssemblyPath=typeof(Module).Assembly.Location;
   public void OnBeforeInit(string originalAssemblyPath){
     if(!string.IsNullOrEmpty(originalAssemblyPath) && Path.IsPathRooted(originalAssemblyPath))
       AssemblyPath=originalAssemblyPath;
   }
   internal const string Tab="ZBPlugins", Group="2D布局标注", Check="ZBLabelCheck", Run="ZBLabelApply";
   internal const string AuditGroup="项目核查", Audit="ZBProjectCheck", AuditTitle="核查当前工程";
   internal const string PdfGroup="文件导出", Pdf="ZBExportPdf", PdfTitle="一键导出 PDF";
   // GetDisplayString invokes EPLAN's renderer. Plain, language-independent
   // report cells and labels already contain the saved value.
   internal static string SavedText(Eplan.EplApi.DataModel.Graphics.TextBase text){
     var value=text.Contents.GetString(Eplan.EplApi.Base.ISOCode.Language.L___);
     return String.IsNullOrEmpty(value)?(text.GetDisplayString()??""):value;
   }
   internal static void Log(string s){
     try{File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZBPlugins.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}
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
     if(bar.GetTab(old)==null)return;
     RemoveCommands(bar,old,"Y044 配电分机",Check,Run);
     RemoveCommands(bar,old,"模型视图标注",Check,Run);
     RemoveCommands(bar,old,AuditGroup,"ZBY044Check");
     RemoveCommands(bar,old,"一键导出 PDF","ZBPdfByLocation","ZBPdfByPlant");
     RemoveEmptyTab(bar,old);
   }
   static void Bind(){
     new RibbonBar().AddDelayedAction(bar=>{
       try{RemoveLegacy(bar);}catch(Exception e){Log("旧版功能区清理失败 "+e);}
       try{
         var t=bar.GetTab(Tab)??bar.AddTab(Tab);var g=t.GetCommandGroup(Group)??t.AddCommandGroup(Group);
         if(g.GetCommand(Check)==null)g.AddCommand("检查标注",Check,"预览标注范围","检查当前页或选中的模型视图，不写图");
         if(g.GetCommand(Run)==null)g.AddCommand("自动标注",Run,"补齐位号和引线","自动识别端子排和断路器。选中视图部件可指定其他设备。");
         var a=t.GetCommandGroup(AuditGroup)??t.AddCommandGroup(AuditGroup);
         if(a.GetCommand(Audit)==null)a.AddCommand(AuditTitle,Audit,"只读核查当前工程","按工程实际数据核对分册、目录、模型视图、报表和连接。");
         var pdf=t.GetCommandGroup(PdfGroup)??t.AddCommandGroup(PdfGroup);
         if(pdf.GetCommand(Pdf)==null)pdf.AddCommand(PdfTitle,Pdf,"按代号分册导出 PDF","按高层代号和位置代号组合分册，保存到项目的 doc\\output。文件名为 高层代号_位置代号_时间戳.pdf。");
         Log("v2.3 ribbon "+t.DisplayName+" groups="+t.CommandGroups.Length+" commands="+t.Commands.Count
             +" check="+(g.GetCommand(Check)!=null)+" apply="+(g.GetCommand(Run)!=null)+" audit="+(a.GetCommand(Audit)!=null)
             +" pdf="+(pdf.GetCommand(Pdf)!=null)+" legacyTab="+(bar.GetTab("自动出图")!=null));
       }catch(Exception e){Log(e.ToString());}
     });
   }
   public bool OnRegister(ref bool load){load=true;return true;}
   public bool OnInit(){return true;}
   public bool OnInitGui(){Bind();return true;}
   public bool OnExit(){return true;}
   public bool OnUnregister(){
     using(var bar=new RibbonBar()){
       RemoveCommands(bar,Tab,Group,Check,Run);
       RemoveCommands(bar,Tab,AuditGroup,Audit);
       RemoveCommands(bar,Tab,PdfGroup,Pdf);
       RemoveEmptyTab(bar,Tab);
     }
     return true;
   }
   internal static bool Execute(bool write, bool silent){
     try{
       var ss=new SelectionSet{LockProjectByDefault=false,LockSelectionByDefault=false};
       var page=ss.CurrentlyEdited as Page;
       var selection=ss.Selection ?? new StorableObject[0];
       string result;
       if(!write)result=PageLabels.Apply(page,selection,false);
       else{
         if(page==null||page.Project.IsReadOnly)throw new InvalidOperationException("请打开可编辑的模型视图页。");
         using(var undo=new UndoManager().CreateUndoStep()){
           undo.SetUndoDescription("模型视图自动标注");
           using(var sp=SafetyPoint.Create()){
             result=PageLabels.Apply(page,selection,true);sp.Commit();
           }
         }
       }
       Log("v2.3 "+(write?"apply ":"check ")+result);
       if(!silent)MessageBox.Show(result,Group,MessageBoxButtons.OK,MessageBoxIcon.Information);
       return true;
     }catch(Exception e){
       Log(e.ToString());if(!silent)MessageBox.Show(e.Message,Group,MessageBoxButtons.OK,MessageBoxIcon.Warning);return false;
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
       string report;
       using(var progress=new Eplan.EplApi.Base.Progress("SimpleProgress")){
         progress.SetAllowCancel(false);
         progress.BeginPart(100,Module.AuditTitle);
         try {
           progress.ShowImmediately();
           report=ProjectAudit.Read(project,s=>progress.SetActionText(s));
         }finally{progress.EndPart(true);}
       }
       using(var dialog=new Form{Text=project.ProjectName+" 项目核查 · 只读",Width=880,Height=640,StartPosition=FormStartPosition.CenterScreen}){
         var text=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
           Dock=DockStyle.Fill,Text=report,WordWrap=true,HideSelection=false};
         dialog.Controls.Add(text);
         dialog.Shown+=(s,e)=>text.Select(0,0);
         dialog.ShowDialog();
       }
       return true;
     }catch(Exception e){
       Module.Log(e.ToString());
       if(silent!="1")MessageBox.Show(e.Message,Module.AuditGroup,MessageBoxButtons.OK,MessageBoxIcon.Warning);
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
