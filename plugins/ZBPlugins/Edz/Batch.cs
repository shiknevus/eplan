using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ZBPlugins.Edz {
    internal sealed class BatchReport {
        internal readonly List<string[]> Lines=new List<string[]>();
        internal string Directory="",Log="";
        internal int Done,Failed;
        internal bool Canceled;
        internal static string[] Headers={"部件编号","结果","分类","说明","源包","输出"};
        internal void Error(PartRow row,string error){
            Failed++;Lines.Add(new[]{row.Number,"失败","读取或写出",error,row.Source.Path,""});
        }
        internal void Record(PartRow row,Package pack,string output,IList<Finding> list) {
            int blocked=list.Count(x=>x.Blocking);
            if(blocked==0)Done++;else Failed++;
            if(output!="" || list.Count==0)
                Lines.Add(new[]{row.Number,output!=""?"已生成":"通过","部件",
                    pack.Number+"   变型 "+String.Join(" / ",pack.Variants)+"   包含 "+pack.Articles.Count()+" 个部件",row.Source.Path,output});
            foreach(var issue in list)Lines.Add(new[]{issue.Part,issue.Blocking?"错误":"复核",issue.Group,issue.Message,row.Source.Path,output});
        }
        internal string Summary(int total){
            return (Canceled?"已取消   ":"")+"完成 "+Done+"   失败 "+Failed+"   未处理 "+(total-Done-Failed)+
                "   复核提示 "+Lines.Count(x=>x[1]=="复核")+(Log==""?"":"\r\n"+Log);
        }
        internal void WriteLog() {
            if(Directory=="")return;
            Log=Path.Combine(Directory,"结果.csv");
            ToolRules.Csv(Log,new[]{Headers}.Concat(Lines));
        }
    }

    internal static class Batch {
        internal static void Visit(IList<PartRow> selected,bool includeAccessories,CancellationToken token,Action<string,int> report,
            Action<PartRow,Package> accept,Action<PartRow,string> failed) {
            int tick=0;
            EdzArchive.WithCancellation(()=>token.IsCancellationRequested,()=>{
                foreach(var group in selected.GroupBy(x=>x.Source)){
                    token.ThrowIfCancellationRequested();
                    if(report!=null)report("核对源包  "+group.Key.Caption,tick*100/selected.Count);
                    PackageReader source;
                    try{source=new PackageReader(group.Key);}
                    catch(OperationCanceledException){throw;}
                    catch(Exception err){foreach(var item in group){failed(item,err.Message);tick++;}continue;}
                    using(source) {
                        var all=group.ToArray();
                        for(int offset=0;offset<all.Length;offset+=64) {
                            var chunk=all.Skip(offset).Take(64).ToArray();
                            if(chunk.Length>1){
                                try{source.Warm(chunk);}
                                catch(OperationCanceledException){throw;}
                                catch(IOException){}catch(InvalidDataException){} // retry individual resources
                            }
                            foreach(var row in chunk) {
                                token.ThrowIfCancellationRequested();
                                if(report!=null)report("处理 "+(tick+1)+" / "+selected.Count+"   "+row.Number,tick*100/selected.Count);
                                try{using(var p=source.Load(row,includeAccessories))accept(row,p);}
                                catch(OperationCanceledException){throw;}
                                catch(Exception ex){failed(row,ex.Message);}
                                tick++;
                            }
                        }
                    }
                }
                return 0;
            });
        }
        internal static string NewDirectory(string parent,string label) {
            EdzPath.NoLinks(parent);
            string dir=ToolRules.NewPath(parent,label);
            if(Directory.Exists(dir))throw new IOException("输出目录已存在。");
            Directory.CreateDirectory(dir);
            return dir;
        }
        // Partition by source, never by individual parts in the same archive.
        // Each reader owns its cache. Only the file phase can run in parallel.
        internal static void ParallelVisit(IList<PartRow> rows,bool attachments,CancellationToken token,
            Action<string,int> report,Action<PartRow,Package> accept,Action<PartRow,string> failed,int limit=100){
            var groups=rows.GroupBy(r=>r.Source).Select(g=>g.ToArray()).ToArray();
            int done=0;
            var options=new ParallelOptions{MaxDegreeOfParallelism=Math.Min(3,Math.Max(1,Environment.ProcessorCount/2)),CancellationToken=token};
            using(var large=new SemaphoreSlim(1))Parallel.ForEach(groups,options,group=>{
                bool held=group[0].Source.Size>=32L*Archive.MB || group.Length>=64;
                if(held)large.Wait(token);
                try{
                    Action<string,int> update=(label,percent)=>{
                        if(report==null)return;
                        int n=Volatile.Read(ref done);
                        report("已处理 "+n+" / "+rows.Count+"    "+label,n*limit/rows.Count);
                    };
                    Visit(group,attachments,token,update,
                        (r,p)=>{accept(r,p);Interlocked.Increment(ref done);},
                        (r,error)=>{failed(r,error);Interlocked.Increment(ref done);});
                }catch(OperationCanceledException){token.ThrowIfCancellationRequested();throw;}
                finally{if(held)large.Release();}
            });
        }
        internal static BatchReport Execute(IList<PartRow> rows,string destination,bool attachments,
            Dictionary<PartRow,Standard> standards,CancellationToken token,Action<string,int> report=null) {
            if(rows.Count==0)throw new InvalidOperationException("没有选定的部件。");
            token.ThrowIfCancellationRequested();
            if(standards!=null)Standard.Validate(rows.Select(r=>standards[r]));
            var result=new BatchReport();
            var names=new Dictionary<PartRow,string>();
            if(!String.IsNullOrEmpty(destination)){
                var used=new HashSet<string>(EdzPath.Names);
                var suffix=new Dictionary<string,int>(EdzPath.Names);
                foreach(var row in rows){
                    token.ThrowIfCancellationRequested();
                    string stem;
                    try{stem=ToolRules.FileName(standards==null?row.Number:standards[row].Number);}
                    catch(InvalidOperationException){stem="未命名";}
                    if(stem.Length>120)stem=stem.Substring(0,120).TrimEnd(' ','.');
                    int i;
                    if(!suffix.TryGetValue(stem,out i))i=1;
                    string name=stem;
                    while(!used.Add(name))name=stem+"_"+(++i);
                    suffix[stem]=i;names.Add(row,name+".edz");
                }
                result.Directory=NewDirectory(destination,standards==null?"EDZ提取":"EDZ标准化");
            }
            var sources=rows.Select(r=>r.Source).Distinct().ToArray();
            var reports=sources.ToDictionary(s=>s,s=>new BatchReport());
            try {
                ParallelVisit(rows,attachments,token,report,(r,p)=>{
                    if(standards!=null)standards[r].Apply(p);
                    var list=Review.Check(p);
                    string output="";
                    if(result.Directory!="" && !list.Any(x=>x.Blocking)) {
                        output=Path.Combine(result.Directory,names[r]);
                        token.ThrowIfCancellationRequested();
                        Archive.Save(output,p.Contents());
                    }
                    reports[r.Source].Record(r,p,output,list);
                },(r,error)=>reports[r.Source].Error(r,error));
            }catch(OperationCanceledException){result.Canceled=true;}
            foreach(var source in sources){
                var group=reports[source];
                result.Lines.AddRange(group.Lines);result.Done+=group.Done;result.Failed+=group.Failed;
            }
            result.WriteLog();
            return result;
        }
    }
}
