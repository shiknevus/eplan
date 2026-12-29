using System;
using System.IO;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.Gui;
using Eplan.EplApi.HEServices;
[assembly: System.Reflection.AssemblyTitle("Eplan.EplAddIn.ZBLabels11")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
namespace ZB.NativeLabels {
 public class Module : IEplAddIn, IEplAddInShadowCopy {
   // EPLAN can shadow-copy only the managed DLL. Resolve the Rust executable
   // relative to the registered assembly, never the active project's directory.
   internal static string AssemblyPath=typeof(Module).Assembly.Location;
   public void OnBeforeInit(string originalAssemblyPath){
     if(!string.IsNullOrEmpty(originalAssemblyPath) && Path.IsPathRooted(originalAssemblyPath))
       AssemblyPath=originalAssemblyPath;
   }
   internal const string Tab="自动出图", Group="模型视图标注", Check="ZBLabelCheck", Run="ZBLabelApply";
   internal static void Log(string s){
     try{File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZBLabels.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}
   }
   static void Bind(){
     new RibbonBar().AddDelayedAction(bar=>{
       try{
         var t=bar.GetTab(Tab)??bar.AddTab(Tab);var g=t.GetCommandGroup(Group)??t.AddCommandGroup(Group);
         if(g.GetCommand(Check)==null)g.AddCommand("检查标注",Check,"预览标注范围","检查当前页或选中的模型视图，不写图");
         if(g.GetCommand(Run)==null)g.AddCommand("自动标注",Run,"补齐位号和引线","自动识别端子排和断路器。选中视图部件可指定其他设备。");
         Log("v2.0 ribbon check="+(g.GetCommand(Check)!=null)+" apply="+(g.GetCommand(Run)!=null));
       }catch(Exception e){Log(e.ToString());}
     });
   }
   public bool OnRegister(ref bool load){load=true;Bind();return true;}
   public bool OnInit(){return true;}
   public bool OnInitGui(){Bind();return true;}
   public bool OnExit(){return true;}
   public bool OnUnregister(){
     var bar=new RibbonBar();bar.UnregisterCommand(Check,Tab,Group);bar.UnregisterCommand(Run,Tab,Group);return true;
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
       Log("v2.0 "+(write?"apply ":"check ")+result);
       if(!silent)MessageBox.Show(result,Group,MessageBoxButtons.OK,MessageBoxIcon.Information);
       return true;
     }catch(Exception e){
       Log(e.ToString());if(!silent)MessageBox.Show(e.Message,Group,MessageBoxButtons.OK,MessageBoxIcon.Warning);return false;
     }
   }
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
