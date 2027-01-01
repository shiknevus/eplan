using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal sealed class SourceFile {
        internal readonly string Path;
        internal readonly long Size,Modified;
        internal string Digest;
        internal string Caption {get{return System.IO.Path.GetFileName(Path);}}
        internal SourceFile(string path) {
            var item=new FileInfo(path);
            Path=item.FullName;Size=item.Length;Modified=item.LastWriteTimeUtc.Ticks;
        }
        internal void Check(bool content=false) {
            var info=new FileInfo(Path);
            if(!info.Exists || info.Length!=Size || info.LastWriteTimeUtc.Ticks!=Modified ||
                (content && Digest!=EdzArchive.Digest(Path)))
                throw new IOException("源包已变化，请重新扫描 "+Caption);
        }
    }

    [Flags]
    internal enum Resources { None=0, Schematic=1, Model=2, Picture=4, Pattern=8, Drilling=16, Documents=32 }
    internal sealed class PartRow {
        internal SourceFile Source;
        internal int Index;
        internal string Number="",Order="",Type="",Maker="",Description="",Variants="",Error="",Picture="";
        internal string Pattern="",Drill="";
        internal Resources Flags;
        internal bool Has(Resources kind) {return (Flags&kind)==kind;}
        internal string Cell(int column){
            switch(column){
                case 0:return Number;case 1:return Variants;case 2:return Order;
                case 3:return Type;case 4:return Maker;case 5:return Description;
                case 6:return ResourceNames;case 7:return Error;case 9:return Pattern;case 10:return Drill;default:return Source.Path;
            }
        }
        internal bool Matches(string[] tokens){
            foreach(var word in tokens) {
                if(Contains(Number,word) || Contains(Order,word) || Contains(Type,word) || Contains(Maker,word) ||
                    Contains(Description,word) || Contains(Source.Path,word) || Contains(Error,word) ||
                    Contains(Pattern,word) || Contains(Drill,word))continue;
                return false;
            }
            return true;
        }
        static bool Contains(string field,string word){return field.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0;}
        internal string ResourceNames {
            get{return labels[(int)Flags&63];}
        }
        static readonly string[] labels=Enumerable.Range(0,64).Select(i=>new PartRow{Flags=(Resources)i}.Label()).ToArray();
        string Label(){
                var values=new List<string>();
                if(Has(Resources.Schematic))values.Add("2D");
                if(Has(Resources.Model))values.Add("3D");
                if(Has(Resources.Picture))values.Add("图片");
                if(Has(Resources.Pattern))values.Add("连接点");
                if(Has(Resources.Drilling))values.Add("开孔");
                if(Has(Resources.Documents))values.Add("文档");
                return String.Join(" · ",values);
        }
        internal string[] Cells(){return new[]{Number,Variants,Order,Type,Maker,Description,ResourceNames,Error,Source.Path,Pattern,Drill};}
        internal static string[] Columns={"部件编号","变型","订货号","型号","制造商","名称","包内资源","索引提示","来源","连接点图样","开孔图样"};
    }

    internal static class Parts {
        internal static string Field(XElement e,string key){return (string)e.Attribute(key)??"";}
        internal static string Label(string value) {
            var fields=(value??"").Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries);
            foreach(var lang in new[]{"zh_CN@","??_??@","en_US@"}) {
                var match=fields.FirstOrDefault(s=>s.StartsWith(lang,StringComparison.OrdinalIgnoreCase));
                if(match!=null)return match.Substring(lang.Length);
            }
            string first=fields.FirstOrDefault()??"";
            return first.Length>=6 && first[5]=='@'?first.Substring(6):first;
        }
        internal static string Key(XElement pack) {return Field(pack,"key");}
        internal static string Kind(XElement pack) {return Field(pack,"type");}
        internal static IEnumerable<XElement> Items(XElement pack) {
            return pack.Elements("items").Elements("item").Where(x=>Field(x,"locator").Length>0);
        }
        internal static XElement[] Packages(XDocument manifest){
            return manifest.Root.Element("packages").Elements("package").Where(x=>Kind(x)=="part").ToArray();
        }
        internal static string PartPath(XElement pack) {
            var items=Items(pack).Where(x=>Field(x,"name")=="part" && Kind(x)=="partxml").ToArray();
            if(items.Length!=1)throw new InvalidDataException("部件 XML 缺失或不唯一 "+Key(pack));
            return EdzPath.Item(items[0]);
        }
        internal static XElement Verify(XDocument doc,string number) {
            if(doc.Root==null || doc.Root.Name!="partsmanagement" || doc.Root.Elements().Count()!=1 ||
                doc.Root.Element("part")==null || String.IsNullOrWhiteSpace(number))
                throw new InvalidDataException("无法确认唯一部件 "+number);
            var p=doc.Root.Element("part");
            if(Field(p,"P_ARTICLE_PARTNR")!=number)throw new InvalidDataException("部件编号与清单不符 "+number);
            return p;
        }
        internal static string[] Variants(XElement article){
            return article.Elements("variant").Select(n=>Field(n,"P_ARTICLE_VARIANT")).ToArray();
        }
        internal static void LoadFields(PartRow row,XElement article) {
            row.Order=Field(article,"P_ARTICLE_ORDERNR");
            row.Maker=Field(article,"P_ARTICLE_MANUFACTURER");
            row.Type=Field(article,"P_ARTICLE_TYPENR");
            row.Description=Label(Field(article,"P_ARTICLE_DESCR1"));
            if(row.Description.Length==0)row.Description=Label(Field(article,"P_ARTICLE_PIECETYPE"));
            row.Variants=String.Join(" / ",Variants(article));
            row.Pattern=Field(article,"P_ARTICLE_REF_TERMINAL_NAME");
            row.Drill=Field(article,"P_ARTICLE_REF_CONSTRUCTION_NAME");
        }
        internal static Resources Available(XElement pack) {
            Resources f=0;
            foreach(var item in Items(pack)) {
                switch(Field(item,"name")) {
                    case "groupsymbolmacro":f|=Resources.Schematic;break;
                    case "graphicmacro":f|=Resources.Model;break;
                    case "picturefile":f|=Resources.Picture;break;
                    case "connectionpoints":f|=Resources.Pattern;break;
                    case "construction":f|=Resources.Drilling;break;
                    default: if(Kind(item)=="document")f|=Resources.Documents;break;
                }
            }
            return f;
        }
    }

    internal sealed class Catalogue {
        internal readonly List<PartRow> Rows=new List<PartRow>();
        internal readonly List<string> Issues=new List<string>();
        internal int Cached,Files;
        internal ILookup<string,PartRow> ByNumber;
        internal static string CacheFolder {
            get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZBPlugins","Edz");}
        }
        static List<PartRow> Parse(SourceFile source,CancellationToken ct) {
            var a=new Archive(source.Path);
            var manifest=a.Manifest();
            var parts=Parts.Packages(manifest);
            var separate=new HashSet<string>(manifest.Root.Element("packages").Elements("package")
                .Where(n=>Parts.Kind(n)=="construction" || Parts.Kind(n)=="connectionpoints")
                .Select(n=>Parts.Kind(n)+"\t"+Parts.Key(n)),EdzPath.Names);
            if(parts.Length==0)throw new InvalidDataException("没有部件条目。");
            var rows=new List<PartRow>(parts.Length);
            var paths=new Dictionary<string,List<PartRow>>(EdzPath.Names);
            foreach(var pack in parts) {
                ct.ThrowIfCancellationRequested();
                var row=new PartRow{Source=source,Index=rows.Count,Number=Parts.Key(pack),Flags=Parts.Available(pack)};
                rows.Add(row);
                try{
                    var pic=Parts.Items(pack).FirstOrDefault(x=>Parts.Field(x,"name")=="picturefile" && Parts.Kind(x)=="picture");
                    if(pic!=null)row.Picture=EdzPath.Item(pic);
                }catch(Exception e){row.Error=e.Message;}
                try {
                    var path=Parts.PartPath(pack);
                    var entry=a.Entry(path);
                    if(entry.Size<=0 || entry.Size>16*Archive.MB)throw new InvalidDataException("部件 XML 大小异常。");
                    List<PartRow> targets;
                    if(!paths.TryGetValue(path,out targets))paths.Add(path,targets=new List<PartRow>());
                    targets.Add(row);
                } catch(Exception err){row.Error=err.Message;}
            }
            // One 7-Zip invocation per package, not one invocation per part.
            a.Read(paths.Keys,16*Archive.MB,1024*Archive.MB,(name,data)=>{
                ct.ThrowIfCancellationRequested();
                foreach(var row in paths[name]){
                    try{
                        Parts.LoadFields(row,Parts.Verify(EdzPath.Xml(data),row.Number));
                        if(row.Pattern!="" && separate.Contains("connectionpoints\t"+row.Pattern))row.Flags|=Resources.Pattern;
                        if(row.Drill!="" && separate.Contains("construction\t"+row.Drill))row.Flags|=Resources.Drilling;
                    }
                    catch(Exception err){row.Error=err.Message;}
                }
            });
            foreach(var g in rows.GroupBy(row=>row.Number,EdzPath.Names).Where(g=>g.Count()>1))
                foreach(var row in g)if(row.Error=="")row.Error="包内编号重复，请核对来源";
            return rows;
        }
        static void Collect(string name,HashSet<string> files,List<string> issues,CancellationToken ct) {
            ct.ThrowIfCancellationRequested();
            try {
                var full=Path.GetFullPath(name);
                var attr=File.GetAttributes(full);
                if((attr&FileAttributes.ReparsePoint)!=0){issues.Add("跳过链接 "+full);return;}
                if((attr&FileAttributes.Directory)==0) {
                    if(full.EndsWith(".edz",StringComparison.OrdinalIgnoreCase))files.Add(full);
                    return;
                }
                foreach(string file in Directory.EnumerateFiles(full,"*.edz"))Collect(file,files,issues,ct);
                foreach(string dir in Directory.EnumerateDirectories(full))Collect(dir,files,issues,ct);
            }catch(OperationCanceledException){throw;}
            catch(Exception ex){issues.Add(name+"  "+ex.Message);}
        }
        internal static Catalogue Scan(IEnumerable<string> inputs,string cacheFolder,CancellationToken ct,
            Action<string,int> report=null,bool refresh=false) {
            var list=new Catalogue();
            var names=new HashSet<string>(EdzPath.Names);
            foreach(var path in inputs)Collect(path,names,list.Issues,ct);
            if(names.Count==0 && list.Issues.Count==0)list.Issues.Add("所选范围内没有 EDZ。");
            var paths=names.OrderBy(x=>x,EdzPath.Names).ToArray();
            var entries=new List<PartRow>[paths.Length];
            var missing=new List<int>();
            using(var cache=IndexCache.Open(cacheFolder,list.Issues)) {
                // A warm scan needs neither child processes nor workers. Keep
                // one SQLite connection and publish results in stable path order.
                for(int i=0;i<paths.Length;i++) {
                    ct.ThrowIfCancellationRequested();
                    string path=paths[i];
                    try{
                        if(!refresh)entries[i]=cache.Get(new SourceFile(path));
                        if(entries[i]==null)missing.Add(i);else list.Cached++;
                    }catch(OperationCanceledException){throw;}
                    catch(Exception ex){list.Issues.Add(path+"   "+ex.Message);}
                }
                list.Files=paths.Length;
                int completed=paths.Length-missing.Count;
                var options=new ParallelOptions{MaxDegreeOfParallelism=Math.Min(4,Math.Max(1,Environment.ProcessorCount/2)),CancellationToken=ct};
                // Large solid archives consume substantial native decompression
                // memory. Bound them independently of small single-part files.
                using(var heavy=new SemaphoreSlim(2))Parallel.ForEach(missing,options,i=>{
                    string path=paths[i];
                    bool reserved=false;
                    try{
                        using(var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                            var source=new SourceFile(path);
                            if(source.Size>=64L*Archive.MB){heavy.Wait(ct);reserved=true;}
                            lock(cache)if(report!=null)report("索引 "+completed+" / "+paths.Length+"   "+source.Caption,completed*100/paths.Length);
                            var rows=EdzArchive.WithCancellation(()=>ct.IsCancellationRequested,()=>{
                                source.Digest=EdzArchive.Digest(path);
                                return Parse(source,ct);
                            });
                            source.Check();ct.ThrowIfCancellationRequested();
                            lock(cache)cache.Put(source,rows);
                            entries[i]=rows;
                        }
                    }catch(OperationCanceledException){ct.ThrowIfCancellationRequested();throw;}
                    catch(Exception ex){lock(cache)list.Issues.Add(path+"   "+ex.Message);}
                    finally{if(reserved)heavy.Release();lock(cache)completed++;}
                });
            }
            ct.ThrowIfCancellationRequested();
            foreach(var rows in entries)if(rows!=null)list.Rows.AddRange(rows);
            list.ByNumber=list.Rows.ToLookup(r=>r.Number,EdzPath.Names);
            if(report!=null)report("已检索 "+list.Rows.Count.ToString("N0")+" 条部件记录",100);
            return list;
        }
    }
}
