using System;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace ZBPlugins {
    // Only the progress/cancel UI runs on another STA. All work that touches
    // EPLAN runs on the original command thread via its modal message loop.
    // In particular no input is pumped inside an export or transaction.
    internal sealed class CommandHost {
        readonly Form dispatcher;
        [ThreadStatic] static JobStatus current;
        CommandHost(Form form){dispatcher=form;}
        // Deep scans run synchronously inside the active command. Keep the
        // check scoped to that thread and restore it even on an API exception.
        internal static void Checkpoint(){if(current!=null)current.Check();}
        // ProjectSettings cannot be rolled back with a page transaction. Check
        // once before import and always finish the matching field registration.
        internal static void FinishSettings(Action persist) {
            var status=current;
            Checkpoint();
            current=null;
            try{persist();}
            finally{current=status;}
        }
        static T Execute<T>(JobStatus status,Func<JobStatus,T> operation){
            var prior=current;
            current=status;
            try{status.Check();return operation(status);}
            finally{current=prior;}
        }
        internal static T Read<T>(string title,Func<T> work) {
            return Run(title,job=>{var value=work();job.Check();return value;});
        }
        internal Task<T> Call<T>(Func<T> operation) {
            var result=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            dispatcher.BeginInvoke(new Action(()=>{
                try{result.SetResult(operation());}
                catch(OperationCanceledException){result.SetCanceled();}
                catch(Exception ex){result.SetException(ex);}
            }));
            return result.Task;
        }
        internal static T Show<T>(Func<CommandHost,T> display) {
            T result=default(T);
            ExceptionDispatchInfo error=null;
            // This modal owner keeps the host disabled while its message loop
            // dispatches our API work. Do not join a UI waiting for an API call.
            using(var form=new Form {ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,
                Opacity=0,Size=new Size(1,1),ControlBox=false,StartPosition=FormStartPosition.CenterScreen}) {
                var host=new CommandHost(form);
                bool finished=false;
                var thread=new Thread(()=>{
                    try {result=display(host);}
                    catch(Exception e){error=ExceptionDispatchInfo.Capture(e);}
                    finally {
                        form.BeginInvoke(new Action(()=>{finished=true;form.Close();}));
                    }
                }) {Name="ZBPlugins dialog",IsBackground=true};
                thread.SetApartmentState(ApartmentState.STA);
                form.FormClosing+=(s,e)=>{if(!finished)e.Cancel=true;};
                form.Shown+=(s,e)=>thread.Start();
                form.ShowDialog();
                thread.Join();
            }
            if(error!=null)error.Throw();
            return result;
        }
        internal static T Run<T>(string title,Func<JobStatus,T> operation) {
            return Show(host=>{
                T value=default(T);
                ExceptionDispatchInfo error=null;
                var status=new JobStatus();
                using(var dialog=new JobDialog(title,status)){
                    dialog.Shown+=async (s,e)=>{
                        try{value=await host.Call(()=>Execute(status,operation));}
                        catch(Exception ex){error=ExceptionDispatchInfo.Capture(ex);}
                        finally{dialog.Finish();}
                    };
                    dialog.ShowDialog();
                }
                if(error!=null)error.Throw();
                return value;
            });
        }
    }

    // Cancellation is latched for one operation. A nested native progress
    // reset may not clear a request made with Close, Esc or the title bar.
    internal sealed class JobStatus {
        volatile bool stop;
        internal volatile string Message="";
        internal volatile int Percent=-1;
        internal bool Stopping {get{return stop;}}
        internal void Stop(){stop=true;}
        internal void Check(){if(stop)throw new OperationCanceledException();}
        internal void Report(string message,int percent=-1){
            Message=message;Percent=percent;
        }
    }

    internal sealed class JobDialog : PluginForm {
        readonly JobStatus status;
        readonly Button cancel=ToolUi.Btn("关闭");
        readonly Label message=ToolUi.Intro("",47);
        readonly Timer poll=new Timer {Interval=80};
        readonly ProgressBar bar=new ProgressBar{Dock=DockStyle.Top,Height=7,Style=ProgressBarStyle.Marquee};
        bool finished;
        internal JobDialog(string title,JobStatus state) {
            status=state;
            Text=ToolUi.Caption("ZBPlugins",title);
            ShowInTaskbar=true;
            ClientSize=new Size(500,125);
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
            Padding=new Padding(15,10,15,6);
            message.Text=title;
            var bottom=ToolUi.Buttons();bottom.Controls.Add(cancel);
            Controls.Add(bar);Controls.Add(message);Controls.Add(bottom);
            cancel.CausesValidation=false;
            cancel.Click+=(s,e)=>{DialogResult=DialogResult.None;RequestStop();};
            CancelButton=cancel;
            poll.Tick+=(s,e)=>{
                if(status.Stopping)return;
                var label=status.Message;
                if(label.Length!=0 && message.Text!=label)message.Text=label;
                int progress=status.Percent;
                if(progress>=0) {
                    bar.Style=ProgressBarStyle.Continuous;
                    bar.Value=Math.Min(100,progress);
                }
            };
            poll.Start();
        }
        void RequestStop(){
            status.Stop();poll.Stop();
            cancel.Enabled=false;cancel.Text="正在停止";
            message.Text="正在停止，等待当前操作安全结束…";
        }
        protected override void OnFormClosing(FormClosingEventArgs e){
            if(!finished){RequestStop();e.Cancel=true;}
            base.OnFormClosing(e);
        }
        internal void Finish(){finished=true;Close();}
        protected override void Dispose(bool disposing){if(disposing)poll.Dispose();base.Dispose(disposing);}
    }
}
