using System;
using Eplan.EplApi.Base;

namespace ZBPlugins {
    // Export3D runs synchronously on EPLAN's thread. Its nested progress
    // reports still arrive while a WinForms timer would be blocked.
    public sealed class NativeProgress : IEplProgress {
        const string ServiceName="ZBPluginsExportProgress";
        readonly string name;
        readonly Action<int> report;
        readonly JobStatus job;
        readonly string title;
        int last;
        // EPLAN instantiates every IEplProgress during add-in discovery, even
        // when there is no export. Its instance must be safe to call while idle.
        public NativeProgress() : this("ZBPlugins",new JobStatus(),delegate {}) {
            name=ServiceName;
        }
        internal NativeProgress(string title,JobStatus job,Action<int> report) {
            // Per-export callbacks must never replace or unregister the
            // framework-owned instance created by the parameterless constructor.
            name=ServiceName+"Task";
            this.report=report;this.job=job;this.title=title;
        }
        internal void Run(System.Action export) {
            job.Check();
            bool started=false;
            try {
                WithProgress(()=>{job.Check();started=true;export();});
            }catch(Exception e) {
                // An unavailable progress service must not disable the
                // model. Never repeat an export that has already started.
                job.Check();
                if(started)throw;
                Module.Log(title+" 进度不可用 "+e.Message);
                export();
            }
            job.Check();
        }
        void WithProgress(System.Action export) {
            // This sink belongs only to this export. Never replace one of
            // the host's standard progress windows or leave it registered.
            ProgressFactory.RegisterProgress(this);
            try {
                using(var progress=new Eplan.EplApi.Base.Progress(name)) {
                    progress.SetAllowCancel(true);
                    progress.ShowImmediately();
                    progress.BeginPart(100,title);
                    try{export();}finally{progress.EndPart(true);}
                }
            }finally{ProgressFactory.UnRegisterProgress(this);}
        }
        public bool OnRegister(ref string name,ref int ordinal,ref bool noMainFrame) {
            name=this.name;ordinal=25;noMainFrame=true;return true;
        }
        public void SetProgressStep(int level,int percent) {
            if(level!=1 || percent<=last || job.Stopping)return;
            last=percent;
            report(Math.Min(percent,100));
        }
        public int GetLevelCount(){return 1;}
        public string GetTitle(){return title;}
        public bool CancelPressed(){return job.Stopping;}
        public void CreateProgressWindow(){}
        public void DestroyProgressWindow(){}
        public void SetTitle(string title,bool onlyIfEmpty){}
        public void SetActionText(string text){}
        public void SetOverallActionText(string text){}
        public void BeginPartCalled(int level,string text){}
        public void EndPartCalled(int level,string text){}
        public void SetAllowCancel(bool allow){}
        public void ResetCanceled(){}
    }
}
