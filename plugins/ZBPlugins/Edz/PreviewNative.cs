using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;

namespace ZBPlugins.Edz {
    // A 2D macro needs symbol libraries. Opening against only the parts
    // database can produce a red cross with all pin labels stacked on it.
    // Reuse the private files across views, closing the project after each
    // call. Never load a foreign macro into the user's active project.
    internal sealed class PreviewSession:IDisposable {
        EdzWork scratch;
        internal string Template {get;private set;}
        internal void Select(string path){
            if(!File.Exists(path) || !String.Equals(Path.GetExtension(path),".zw9",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择包含所需符号库的 .zw9 基础项目。");
            Dispose();Template=path;
        }
        public void Dispose(){
            if(scratch!=null)scratch.Dispose();
            scratch=null;
        }
        internal byte[] Draw(Payload data,string variant,CancellationToken token){
            token.ThrowIfCancellationRequested();
            using(var temp=new EdzWork()) {
                string name=temp.At("view.ema");
                data.Write(name);
                token.ThrowIfCancellationRequested();
                if(variant.StartsWith("10_",StringComparison.Ordinal))return PreviewNative.Draw(name,variant);
                if(String.IsNullOrEmpty(Template))Template=StepNative.Template();
                if(!File.Exists(Template))throw new FileNotFoundException("请点“二维基础项目”选择包含所需符号库的 .zw9 文件。");
                if(scratch==null)scratch=new EdzWork();
                string link=scratch.At("Preview.elk");
                var pm=new ProjectManager();
                Project project;
                try{
                    using(new LockingStep())project=File.Exists(link)?pm.OpenProject(link,ProjectManager.OpenMode.Exclusive):
                        pm.CreateProject(link,Template);
                    if(project==null || !EdzPath.Names.Equals(Path.GetFullPath(project.ProjectLinkFilePath),link))
                        throw new IOException("不能打开预览专用临时项目。");
                }catch{Dispose();throw;}
                try{
                    token.ThrowIfCancellationRequested();
                    using(var safety=SafetyPoint.Create()){
                        try{return PreviewNative.Draw(name,variant,project);}
                        finally{safety.Rollback();}
                    }
                }finally{using(new LockingStep())project.Close();}
            }
        }
    }
    internal static class PreviewNative {
        internal static byte[] Draw(string path,string variant,Project project=null) {
            var pair=variant.Split('_');
            var type=(WindowMacro.Enums.RepresentationType)Int32.Parse(pair[0]);
            if(!Enum.IsDefined(typeof(WindowMacro.Enums.RepresentationType),type))
                throw new InvalidDataException("平台不支持该宏表达类型 "+pair[0]);
            using(var drawing=new DrawingService())
            using(var macro=new WindowMacro()) {
                macro.Open(path,project,type,Int32.Parse(pair[1]),false);
                drawing.CenterView=true;drawing.DrawBackGround=false;drawing.DrawConnections=true;
                drawing.MacroPreview=true;drawing.UseThumbnail=false;
                const int w=1200,h=840;
                drawing.SetWindow(0,0,w,h);
                drawing.CreateDisplayList(macro);
                drawing.SetDefaultViewport();
                using(var image=new Bitmap(w,h))
                using(var output=new MemoryStream()){
                    using(var graphics=Graphics.FromImage(image)){
                        graphics.Clear(Color.White);
                        var region=new Rectangle(0,0,w,h);
                        using(var e=new PaintEventArgs(graphics,region))drawing.DrawDisplayList(e,region);
                    }
                    image.Save(output,ImageFormat.Png);
                    return output.ToArray();
                }
            }
        }
    }
}
