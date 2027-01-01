using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ZBPlugins.Edz {
    // Rows stay shared in the grid. Selection belongs to the data, so filtering
    // and sorting cannot silently change either the batch or comparison order.
    internal sealed class PartSelection {
        internal static readonly string[] Filters={"全部部件","编号重复","有 2D 宏","有 3D 宏","有图片","有连接点","有开孔图样",
            "有文档","缺 2D 宏","缺 3D 宏","缺图片","缺连接点","无订货号","索引提示","引用外部图样","仅已勾选"};
        readonly Dictionary<PartRow,long> selected=new Dictionary<PartRow,long>();
        long sequence;
        internal int Count {get{return selected.Count;}}
        internal bool Has(PartRow row){return selected.ContainsKey(row);}
        internal void Set(PartRow row,bool on){
            if(!on)selected.Remove(row);else if(!Has(row))selected.Add(row,++sequence);
        }
        internal void Clear(){selected.Clear();sequence=0;}
        internal List<PartRow> Selected(){return selected.OrderBy(x=>x.Value).Select(x=>x.Key).ToList();}
        internal void Restore(Catalogue next){
            if(Count==0)return;
            var files=selected.GroupBy(x=>x.Key.Source.Path,EdzPath.Names).ToDictionary(g=>g.Key,
                g=>g.ToDictionary(x=>x.Key.Index,x=>x),EdzPath.Names);
            selected.Clear();
            foreach(var group in next.Rows.GroupBy(x=>x.Source)){
                Dictionary<int,KeyValuePair<PartRow,long>> rows;
                if(!files.TryGetValue(group.Key.Path,out rows))continue;
                foreach(var row in group) {
                    KeyValuePair<PartRow,long> match;
                    if(rows.TryGetValue(row.Index,out match) && match.Key.Number==row.Number &&
                        match.Key.Source.Digest==row.Source.Digest)selected.Add(row,match.Value);
                }
            }
        }
        static bool Match(PartRow r,Catalogue c,int filter) {
            switch(filter) {
                case 1:return c.ByNumber[r.Number].Count()>1;
                case 2:return r.Has(Resources.Schematic);
                case 3:return r.Has(Resources.Model);
                case 4:return r.Has(Resources.Picture);
                case 5:return r.Has(Resources.Pattern);
                case 6:return r.Has(Resources.Drilling);
                case 7:return r.Has(Resources.Documents);
                case 8:return !r.Has(Resources.Schematic);
                case 9:return !r.Has(Resources.Model);
                case 10:return !r.Has(Resources.Picture);
                case 11:return !r.Has(Resources.Pattern);
                case 12:return String.IsNullOrEmpty(r.Order);
                case 13:return r.Error!="";
                case 14:return (r.Pattern!="" && !r.Has(Resources.Pattern)) || (r.Drill!="" && !r.Has(Resources.Drilling));
                default:return true;
            }
        }
        internal static List<PartRow> Filter(Catalogue c,List<PartRow> scope,string[] words,int filter,int sort,bool descending,CancellationToken ct) {
            if(words.Length==0 && filter==0 && sort<0)return scope;
            var rows=new List<PartRow>(Math.Min(scope.Count,8192));
            int visited=0;
            foreach(var row in scope){
                if((visited++&255)==0)ct.ThrowIfCancellationRequested();
                if(Match(row,c,filter) && row.Matches(words))rows.Add(row);
            }
            ct.ThrowIfCancellationRequested();
            if(sort<0)return rows;
            var sorted=descending?rows.OrderByDescending(r=>r.Cell(sort),EdzPath.Names):rows.OrderBy(r=>r.Cell(sort),EdzPath.Names);
            return sorted.ToList();
        }
        // A contact sheet doesn't need a full integrity scan of the macros.
        // Stream exactly one image. Full preview and writes verify the archive.
        internal static byte[] Thumbnail(PartRow row,CancellationToken ct){
            if(row.Picture=="")return null;
            string name=EdzPath.Member(row.Picture);
            if(!name.StartsWith(@"items\picture\",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("图片路径无效。");
            using(var held=new FileStream(row.Source.Path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                row.Source.Check();
                return EdzArchive.WithCancellation(()=>ct.IsCancellationRequested,()=>EdzArchive.Pipe(
                    Path.GetTempPath(),stream=>{
                        using(var b=new MemoryStream()){
                            var data=new byte[32768];
                            int n;
                            while((n=stream.Read(data,0,data.Length))!=0){
                                ct.ThrowIfCancellationRequested();
                                if(b.Length+n>8*Archive.MB)throw new InvalidDataException("大图请打开完整预览");
                                b.Write(data,0,n);
                            }
                            var image=b.ToArray();
                            if(!Review.LooksLikePicture(image))throw new InvalidDataException("未找到可显示的图片");
                            return image;
                        }
                    },"e","-so","-y","-spd",row.Source.Path,name));
            }
        }
    }
}
