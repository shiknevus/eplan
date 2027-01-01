using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ZBPlugins.Edz;

// Optional, local read-only benchmark. Never invalidate a user's existing
// index, modify a source package, or emit identifying paths to the build log.
internal static class EdzBench {
    public static int Main(string[] input){
        if(input.Length==0)return 2;
        using(var scratch=new EdzWork()){
            var ct=CancellationToken.None;
            var sw=Stopwatch.StartNew();
            var first=Catalogue.Scan(input,scratch.Folder,ct);
            long cold=sw.ElapsedMilliseconds;
            if(first.Rows.Count==0){Console.Error.WriteLine("No readable EDZ sample.");return 1;}
            long bytes=first.Rows.Select(x=>x.Source).Distinct().Sum(x=>x.Size);
            int errors=first.Rows.Count(x=>x.Error!="");
            Console.WriteLine("EDZ scan   files {0}   bytes {1}   parts {2}   issues {3}   flagged rows {4}   cold {5} ms",
                first.Files,bytes,first.Rows.Count,first.Issues.Count,errors,cold);
            sw.Restart();
            var second=Catalogue.Scan(input,scratch.Folder,ct);
            Console.WriteLine("EDZ reopen   cache hits {0}/{1}   elapsed {2} ms",second.Cached,second.Files,sw.ElapsedMilliseconds);
            if(first.Rows.Count!=second.Rows.Count || first.Issues.Count!=second.Issues.Count ||
                !first.Rows.Zip(second.Rows,(x,y)=>x.Index==y.Index && x.Source.Digest==y.Source.Digest &&
                    x.Picture==y.Picture && x.Cells().SequenceEqual(y.Cells())).All(x=>x)){
                Console.Error.WriteLine("EDZ cache differs from the source scan.");return 1;
            }
            var times=new long[21];
            for(int i=0;i<times.Length;i++){
                string query=i%3==0?"__ZB_NO_MATCH__":second.Rows[(i*12503)%second.Rows.Count].Number;
                if(i%3==1 && query.Length>3)query=query.Substring(0,3);
                sw.Restart();
                var result=PartSelection.Filter(second,second.Rows,new[]{query},0,-1,false,ct);
                times[i]=sw.ElapsedMilliseconds;
                if(result.Count==0 && i%3!=0)throw new InvalidOperationException("EDZ search omitted the requested part.");
            }
            Array.Sort(times);
            Console.WriteLine("EDZ search   21 queries   median {0} ms   p95 {1} ms   process peak {2} MiB",
                times[10],times[19],Process.GetCurrentProcess().PeakWorkingSet64/1048576);
            return 0;
        }
    }
}
