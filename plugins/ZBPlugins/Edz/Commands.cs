using System;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Gui;

namespace ZBPlugins.Edz {
    internal static class EdzTools {
        internal const string Group="EDZ 管理",Parameter="ZBEDZ";
        internal static readonly string[] Ids={"ZBEdzBrowse","ZBEdzExtract","ZBEdzPreview","ZBEdzStandardize",
            "ZBEdzImport","ZBEdzCompare","ZBEdzCheck","ZBStepToEdz"};
        internal static readonly string[] Titles={"EDZ 资源浏览器","EDZ 多部件提取","EDZ 可视化预览","EDZ 批量标准化",
            "EDZ 批量导入","EDZ 版本比较","EDZ 质量检查","STEP 转 EDZ 向导"};
        internal static readonly string[] Help={
            "添加 EDZ 或目录，按部件编号、订货号、型号、制造商、名称和资源筛选。",
            "勾选所需部件，按编号分别提取全部变型、引用资源和必要关联件。",
            "双击当前行查看图片、二维与三维宏变体、连接点投影、功能模板和部件属性。",
            "勾选部件后编辑字段、统一资源路径、补齐外部图样并输出新包。",
            "勾选部件，先核对目标部件库、资源路径及冲突，确认后逐项导入和回读。",
            "先后勾选两个版本，比较属性、变型、图样、宏和图片等资源的差异。",
            "核对包清单、引用文件、宏表达类型、连接点、图样、功能模板和尺寸。",
            "选择 STEP，指定安装面与安装基准，预览尺寸，按需附加二维宏、图片和接点表。"};
        internal static string Compatible(string id){return PackageExport.Id+" /"+Parameter+":"+id;}
        internal static int Add(RibbonTab tab){
            var cli=new CommandLineInterpreter();
            var group=tab.GetCommandGroup(Group)??tab.AddCommandGroup(Group);
            int found=0;
            for(int i=0;i<Ids.Length;i++){
                string id=Ids[i],line=cli.IsExecutable(id)?id:Compatible(id);
                var old=group.GetCommand(line==id?Compatible(id):id);
                if(old!=null && old.IsCustom && old.Text==Titles[i])old.Remove();
                if(group.GetCommand(line)==null)group.AddCommand(Titles[i],line,Titles[i],Help[i]);
                if(group.GetCommand(line)!=null && cli.IsExecutable(line))found++;
            }
            return found;
        }
        internal static bool Dispatch(string id){
            int mode=Array.FindIndex(Ids,x=>String.Equals(x,id,StringComparison.OrdinalIgnoreCase));
            if(mode<0)return false;
            try {
                return CommandHost.Show(host=>{
                    using(Form dialog=mode==7?(Form)new StepDialog(host):new Browser(host,mode))dialog.ShowDialog();
                    return true;
                });
            }catch(Exception e){
                Module.Log(Titles[mode]+"  "+e);
                ToolUi.Notice(e.Message,Titles[mode],null,true);
                return false;
            }
        }
    }

    public sealed class EdzBrowseAction:IEplAction {
        const string Id="ZBEdzBrowse";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class EdzExtractAction:IEplAction {
        const string Id="ZBEdzExtract";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class EdzPreviewAction:IEplAction {
        const string Id="ZBEdzPreview";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class EdzStandardizeAction:IEplAction {
        const string Id="ZBEdzStandardize";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class EdzImportAction:IEplAction {
        const string Id="ZBEdzImport";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class EdzCompareAction:IEplAction {
        const string Id="ZBEdzCompare";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class EdzCheckAction:IEplAction {
        const string Id="ZBEdzCheck";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }

    public sealed class StepToEdzAction:IEplAction {
        const string Id="ZBStepToEdz";
        public bool OnRegister(ref string name,ref int n){name=Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return EdzTools.Dispatch(Id);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
