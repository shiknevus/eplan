using System;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;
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
        static T Execute<T>(JobStatus status,Func<JobStatus,T> operation,string title){
            var prior=current;
            current=status;
            status.StartTiming();
            try{status.Check();return operation(status);}
            finally{current=prior;status.EndTiming(title);}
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
        internal Task<T> Call<T>(JobStatus status,Func<T> operation,string title="后台读取") {
            return Call(()=>Execute(status,job=>operation(),title));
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
                var status=new JobStatus();
                var elapsed=Stopwatch.StartNew();
                var work=host.Call(()=>Execute(status,operation,title));
                // Start on the command thread immediately. Only the separate
                // progress STA waits, and a quick read never flashes a window.
                if(Task.WaitAny(new Task[]{work},160)<0){
                    using(var dialog=new JobDialog(title,status,elapsed)){
                        dialog.Shown+=async (s,e)=>{
                            await Task.WhenAny(work);
                            dialog.Finish();
                        };
                        if(!work.IsCompleted)dialog.ShowDialog();
                    }
                }
                return work.GetAwaiter().GetResult();
            });
        }
    }

    // Cancellation is latched for one operation. A nested native progress
    // reset may not clear a request made with Close, Esc or the title bar.
    internal sealed class JobStatus {
        volatile bool stop;
        // Only the command thread records timings. Phase names are constants,
        // never progress messages (which can contain file paths or device tags).
        readonly Stopwatch clock=new Stopwatch();
        readonly StringBuilder phases=new StringBuilder();
        long previous;
        internal void StartTiming(){phases.Clear();previous=0;clock.Restart();}
        internal void Phase(string name){
            if(!clock.IsRunning)return;
            long now=clock.ElapsedMilliseconds;
            phases.Append("  ").Append(name).Append(' ').Append(now-previous).Append(" ms");
            previous=now;
        }
        internal void EndTiming(string title){
            clock.Stop();
            if(clock.ElapsedMilliseconds>=500)
                Module.Log("性能  "+title+"  "+clock.ElapsedMilliseconds+" ms"+(Stopping?"  已请求停止":"")+phases);
        }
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
        readonly Button cancel=ToolUi.Btn("取消任务");
        readonly Label message=ToolUi.Intro("",47);
        readonly Label duration=ToolUi.Intro("",40);
        readonly Stopwatch elapsed;
        readonly Timer poll=new Timer {Interval=80};
        readonly ProgressBar bar=new ProgressBar{Dock=DockStyle.Top,Height=7,Style=ProgressBarStyle.Marquee};
        bool finished;
        internal JobDialog(string title,JobStatus state,Stopwatch started=null) {
            status=state;elapsed=started??Stopwatch.StartNew();
            Text=ToolUi.Caption("ZBPlugins",title);
            ShowInTaskbar=true;
            ClientSize=new Size(500,125);
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
            Padding=new Padding(15,10,15,6);
            message.Text=title;
            var bottom=new Panel{Dock=DockStyle.Bottom,Height=44};
            var actions=ToolUi.Buttons();actions.Dock=DockStyle.Right;actions.Width=152;
            actions.Controls.Add(cancel);
            duration.Dock=DockStyle.Fill;duration.ForeColor=PluginTheme.Secondary;
            bottom.Controls.Add(duration);bottom.Controls.Add(actions);
            Controls.Add(bar);Controls.Add(message);Controls.Add(bottom);
            cancel.CausesValidation=false;
            cancel.Click+=(s,e)=>{DialogResult=DialogResult.None;RequestStop();};
            CancelButton=cancel;
            poll.Tick+=(s,e)=>UpdateProgress();
            UpdateProgress();poll.Start();
        }
        void UpdateProgress(){
            if(status.Stopping)return;
            var label=status.Message;
            if(label.Length!=0 && message.Text!=label)message.Text=label;
            int progress=Math.Min(100,status.Percent);
            var style=progress<0?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
            if(bar.Style!=style)bar.Style=style;
            if(progress>=0 && bar.Value!=progress)bar.Value=progress;
            string text=(progress<0?"":progress+"%    ")+"已用 "+elapsed.ElapsedMilliseconds/1000+" 秒";
            if(text!=duration.Text)duration.Text=text;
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
