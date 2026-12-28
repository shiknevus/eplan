using System;
using System.IO;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.Gui;
using Eplan.EplApi.HEServices;
[assembly: System.Reflection.AssemblyTitle("Eplan.EplAddIn.ZBLabels11")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
namespace ZB.NativeLabels {
 public class Module : IEplAddIn {
   internal const string Tab="自动出图", Group="Y044 配电分机", Check="ZBLabelCheck", Run="ZBLabelApply";
   internal static void Log(string s){
     try{File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZBLabels.log"),DateTime.Now.ToString("s")+" "+s+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}
   }
   static void Bind(){
     new RibbonBar().AddDelayedAction(bar=>{
       try{
         var t=bar.GetTab(Tab)??bar.AddTab(Tab);var g=t.GetCommandGroup(Group)??t.AddCommandGroup(Group);
         if(g.GetCommand(Check)==null)g.AddCommand("检查标注",Check,"检查当前布局页","只读核对设备位号、引线和可用空间");
         if(g.GetCommand(Run)==null)g.AddCommand("自动标注",Run,"生成或更新原生标注","更新过期视图，排列断路器位号和引线");
         Log("v1.1 ribbon check="+(g.GetCommand(Check)!=null)+" apply="+(g.GetCommand(Run)!=null));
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
       string result;
       if(!write)result=Layout.Apply(page,false);
       else{
         if(page==null||page.Project.IsReadOnly)throw new InvalidOperationException("请打开可编辑的 Y044 布局图第 7 页。");
         using(var undo=new UndoManager().CreateUndoStep()){
           undo.SetUndoDescription("Y044 配电分机自动标注");
           using(var sp=SafetyPoint.Create()){
             result=Layout.Apply(page,true);sp.Commit();
           }
         }
       }
       Log("v1.1 "+(write?"apply ":"check ")+result);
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
