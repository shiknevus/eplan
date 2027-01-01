using System;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using ZBPlugins.Mounting;

namespace ZBPlugins {
    internal static class WireTools {
        internal static bool Execute(WireMode mode){
            string title=WireDialog.Titles[(int)mode];
            return ToolUi.Execute(title,(p,ss)=>{
                var selection=ss.Selection??new StorableObject[0];
                ToolUi.Require(selection.All(s=>s!=null && s.IsValid && (p.Equals(s) || p.Equals(s.Project))),
                    "选区已失效或包含不同工程，请重新选择。");
                var space=RailTools.Choose(title,p,ss,selection);
                if(space!=null)Open(p,space,selection,mode);
                return null;
            });
        }
        internal static void Open(Project p,InstallationSpace space,StorableObject[] selection,WireMode mode,long[] ids=null){
            var native=new WireNative(p,space,selection,ids);
            JobStatus snapshot=null;
            WireBook book=null;
            Func<JobStatus,WireBook> read=job=>{snapshot=job;return native.Capture(job,last:book);};
            Func<WireBook> finish=null;
            book=CommandHost.Run(WireDialog.Titles[(int)mode],job=>{snapshot=job;return native.Begin(job,out finish);});
            if(ids!=null){
                book.Scope="移位差异中的可见连接";
                ToolUi.Require(book.Visible.Count(w=>w.Id>0)==ids.Distinct().Count(),"移位复核中的三维连接已变化，请重新检查。");
            }
            while(true){
                long[] chosen=CommandHost.Show(host=>{
                    Action<JumpTarget> go=target=>host.Call(()=>{Navigation.Open(p,target);return true;}).GetAwaiter().GetResult();
                    using(var dialog=new WireDialog(book,mode,go,host,snapshot,finish)){
                        if(dialog.ShowDialog()!=DialogResult.Retry)return null;
                        book=dialog.Reviewed;
                        return dialog.Approved;
                    }
                });
                if(chosen==null)return;
                finish=null;
                mode=WireMode.Reroute;
                try{
                    book=CommandHost.Run(WireDialog.Titles[2],job=>{snapshot=job;return native.Reroute(book,chosen,job);});
                }catch(WireSideEffect error){
                    var fresh=CommandHost.Run("回滚后重新读取连接",read);
                    error.ReviewRollback(book,fresh,chosen);
                    book=fresh;
                    int extra=error.Ids.Except(book.Visible.Select(w=>w.Id)).Count();
                    ToolUi.Notice(error.Message+"\r\n已回滚，回读确认所有连接及路径网络与写入前一致。请手动核对联动项。"+
                        (extra>0?"其中 "+extra+" 条在当前选区之外。":""),"局部重布线",warning:true);
                }catch(System.OperationCanceledException){
                    book=CommandHost.Run("取消后重新检查",read);
                }
            }
        }
    }
}
