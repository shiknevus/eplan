using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    // A selected part, all of its variants and the resources reachable from it.
    // There is no catch-all copy of the original archive.
    internal sealed class Package : IDisposable {
        internal readonly XDocument Manifest;
        internal readonly XElement Main;
        internal readonly Dictionary<string,Payload> Files=new Dictionary<string,Payload>(EdzPath.Names);
        readonly Dictionary<Payload,string[]> types=new Dictionary<Payload,string[]>();
        internal string[] MacroTypes(Payload data){
            string[] list;
            if(!types.TryGetValue(data,out list))types.Add(data,list=Review.MacroTypes(data));
            return list;
        }
        EdzWork temp;
        public void Dispose(){if(temp!=null){temp.Dispose();temp=null;}}
        internal void Spill(Archive archive,string name){
            if(temp==null)temp=new EdzWork();
            Files.Add(name,archive.Spill(name,temp.At(Guid.NewGuid().ToString("N")+".bin")));
        }
        internal readonly Dictionary<string,XDocument> Metadata=new Dictionary<string,XDocument>(EdzPath.Names);
        internal readonly List<string> Errors=new List<string>(),Warnings=new List<string>();
        internal Package(XElement manifest,XElement main){
            Manifest=new XDocument(manifest);
            Main=main;
        }
        internal IEnumerable<XElement> Groups {get{return Manifest.Root.Element("packages").Elements("package");}}
        internal IEnumerable<XElement> Articles {get{return Groups.Where(g=>Parts.Kind(g)=="part");}}
        internal IEnumerable<XElement> Items {get{return Groups.SelectMany(Parts.Items);}}
        internal string Number {get{return Parts.Key(Main);}}
        internal XElement Article {get{return Part(Main);}}
        internal XElement Part(XElement group){
            XDocument file;
            if(!Metadata.TryGetValue(Parts.PartPath(group),out file))throw new InvalidDataException("部件 XML 不可用 "+Parts.Key(group));
            return Parts.Verify(file,Parts.Key(group));
        }
        internal string Field(string key){return Parts.Field(Article,key);}
        internal IEnumerable<XElement> ItemsNamed(string key){return Parts.Items(Main).Where(x=>Parts.Field(x,"name")==key);}
        internal IEnumerable<XElement> Points {
            get{
                string pattern=Field("P_ARTICLE_REF_TERMINAL_NAME");
                foreach(var node in Items.Where(x=>Parts.Field(x,"name")=="connectionpoints" && (pattern!="" || x.Parent.Parent==Main))){
                    XDocument xml;
                    if(!Metadata.TryGetValue(EdzPath.Item(node),out xml))continue;
                    foreach(var point in xml.Descendants("terminal").Where(t=>pattern=="" ||
                        Parts.Field(t,"P_PART_TERMINAL_NAME")==pattern).Elements("terminalPosition"))yield return point;
                }
            }
        }
        internal string[] Variants {get{return Parts.Variants(Article);}}
        internal byte[] Get(XElement item){
            var key=EdzPath.Item(item);
            XDocument md;
            return Metadata.TryGetValue(key,out md)?EdzPath.Bytes(md):Files[key].Small();
        }
        internal void Add(string name,byte[] bytes) {
            if(name.StartsWith(@"items\partxml\",StringComparison.OrdinalIgnoreCase)){
                var doc=EdzPath.Xml(bytes);
                if(doc.Root==null || doc.Root.Name!="partsmanagement")throw new InvalidDataException("无法识别部件元数据 "+name);
                doc.Root.SetAttributeValue("database",null);
                Metadata.Add(name,doc);
            } else Files.Add(name,new Payload(bytes));
        }
        internal Dictionary<string,Payload> Contents(){
            var files=new Dictionary<string,Payload>(Files,EdzPath.Names);
            foreach(var kv in Metadata)files.Add(kv.Key,new Payload(EdzPath.Bytes(kv.Value)));
            var expected=new HashSet<string>(Items.Select(EdzPath.Item),EdzPath.Names);
            if(!expected.SetEquals(files.Keys))throw new InvalidDataException("清单与包内资源不一致。");
            files.Add("manifest.xml",new Payload(EdzPath.Bytes(Manifest)));
            return files;
        }
        internal void Save(string path){
            var check=Review.Check(this);
            var errors=check.Where(x=>x.Blocking).Select(x=>x.Message).ToArray();
            if(errors.Length>0)throw new InvalidDataException(String.Join("；",errors.Distinct().Take(6)));
            Archive.Save(path,Contents());
        }
        internal void NormalizeSeparators() {
            foreach(var item in Items){
                string locator=Parts.Field(item,"locator").Replace('/','\\');
                if(!locator.Contains(@"\\"))continue;
                string old=EdzPath.Item(item),next=EdzPath.Canonical(locator);
                item.SetAttributeValue("locator",next);
                string key=EdzPath.Item(item);
                if(Files.ContainsKey(old)){Files.Add(key,Files[old]);Files.Remove(old);}
                if(Metadata.ContainsKey(old)){Metadata.Add(key,Metadata[old]);Metadata.Remove(old);}
                foreach(var attr in Metadata.Values.SelectMany(x=>x.Descendants("part").Attributes())){
                    string path=attr.Value.Replace('/','\\');
                    if(EdzPath.Names.Equals(path,locator) || (path.StartsWith("$(MD_",StringComparison.OrdinalIgnoreCase)
                        && path.EndsWith("\\"+locator,StringComparison.OrdinalIgnoreCase)))
                        attr.Value=EdzPath.Canonical(path);
                }
                Warnings.Add("已规范包内重复的目录分隔符 "+locator);
            }
        }
    }

    // Keep one directory and manifest for the life of a batch. Holding the file
    // open prevents a producer from swapping it between metadata and blob reads.
    internal sealed class PackageReader : IDisposable {
        readonly FileStream held;
        readonly SourceFile source;
        readonly Archive store;
        readonly XDocument manifest;
        readonly XElement[] parts;
        readonly ILookup<string,XElement> groups;
        readonly Dictionary<string,byte[]> cache=new Dictionary<string,byte[]>(EdzPath.Names);
        long cached;
        internal PackageReader(SourceFile file,bool verify=true){
            source=file;
            held=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
            try{
                file.Check(verify);
                store=new Archive(file.Path);
                manifest=store.Manifest();
                parts=Parts.Packages(manifest);
                groups=manifest.Root.Element("packages").Elements("package").ToLookup(
                    n=>Parts.Kind(n)+"\t"+Parts.Key(n),EdzPath.Names);
            }catch{held.Dispose();throw;}
        }
        public void Dispose(){held.Dispose();}
        internal static Package Open(PartRow row,bool accessories=false,bool verify=true){
            using(var s=new PackageReader(row.Source,verify))return s.Load(row,accessories);
        }
        XElement Resolve(PartRow row){
            if(source!=row.Source || row.Index<0 || row.Index>=parts.Length || Parts.Key(parts[row.Index])!=row.Number)
                throw new InvalidDataException("索引与源包不符，请强制重扫。");
            return parts[row.Index];
        }
        internal void Warm(IEnumerable<PartRow> rows) {
            // Read several selected parts of a large package in one pass. Keep
            // the cache bounded and never allow a bad sibling to replace a row.
            if(parts.Length<=1)return;
            cache.Clear();cached=0;
            var names=new HashSet<string>(EdzPath.Names);
            long size=0;
            foreach(var row in rows) {
                try {
                    foreach(var item in Parts.Items(Resolve(row))){
                        var key=EdzPath.Item(item);
                        if(!store.Contains(key) || names.Contains(key))continue;
                        var e=store.Entry(key);
                        if(e.Size>16*Archive.MB || size+e.Size>64*Archive.MB)continue;
                        size+=e.Size;names.Add(key);
                    }
                }catch(InvalidDataException){} // detailed diagnostics are per row
            }
            if(names.Count>1)store.Read(names,16*Archive.MB,64*Archive.MB,(name,data)=>{cache[name]=data;cached+=data.Length;});
        }
        internal Package Load(PartRow row,bool includeAccessories=false) {
            var chosen=Resolve(row);
            var container=new XElement("packages",manifest.Root.Element("packages").Attributes());
            var main=Clone(chosen);
            container.Add(main);
            var result=new Package(new XElement("manifest",manifest.Root.Attributes(),container),main);
            try{
                Fill(result,chosen,includeAccessories);
                result.NormalizeSeparators();
                if(groups["part\t"+row.Number].Count()>1)result.Warnings.Add("同包有同号条目，按所选清单位置提取。");
                return result;
            }catch{result.Dispose();throw;}
        }
        void Fill(Package result,XElement chosen,bool includeAccessories) {
            var main=result.Main;
            var container=main.Parent;
            var included=new HashSet<XElement>{chosen};
            var pending=new Queue<XElement>();
            pending.Enqueue(main);
            long total=0;
            Action<string,string,bool> include=(type,key,required)=>{
                if(String.IsNullOrWhiteSpace(key))return;
                var candidates=groups[type+"\t"+key].ToArray();
                if(candidates.Length==0) {
                    if(required)result.Errors.Add("找不到关联"+(type=="part"?"部件":"图样")+" "+key);
                    else result.Warnings.Add("外部引用，未随包提供 "+key);
                    return;
                }
                if(candidates.Length>1 && !candidates.All(x=>XNode.DeepEquals(x,candidates[0]))) {
                    result.Errors.Add("关联条目不唯一 "+key);return;
                }
                if(!included.Add(candidates[0]))return;
                if(included.Count>2048)throw new InvalidDataException("关联范围超过 2048 个条目，请核对附件关系。");
                var next=Clone(candidates[0]);
                container.Add(next);pending.Enqueue(next);
            };
            while(pending.Count>0) {
                var pack=pending.Dequeue();
                var names=new HashSet<string>(EdzPath.Names);
                foreach(var item in Parts.Items(pack)){
                    string name=EdzPath.Item(item);
                    if(result.Metadata.ContainsKey(name)||result.Files.ContainsKey(name)||!names.Add(name))continue;
                    if(!store.Contains(name)) {
                        result.Errors.Add("清单引用缺失或重名 "+name);
                        names.Remove(name);continue;
                    }
                    long size=store.Entry(name).Size;
                    total+=size;
                    if(total>1536L*Archive.MB)throw new InvalidDataException("单个部件及附件超过 1.5 GB，请缩小范围。");
                    if(Parts.Kind(item)=="partxml" && size>16*Archive.MB)throw new InvalidDataException("部件 XML 过大。");
                    if(size>32*Archive.MB || (total>128L*Archive.MB && Parts.Kind(item)!="partxml")){
                        names.Remove(name);result.Spill(store,name);
                    }
                }
                Action<string,byte[]> ingest=(name,data)=>{
                    if(data.Length==0)result.Errors.Add("空资源 "+name);
                    result.Add(name,data);
                };
                foreach(string name in names.Where(cache.ContainsKey).ToArray()){
                    ingest(name,cache[name]);names.Remove(name);
                }
                store.Read(names,32*Archive.MB,768*Archive.MB,(name,data)=>{
                    ingest(name,data);
                    if(data.Length<8*Archive.MB && cached+data.Length<=64*Archive.MB) {
                        cache[name]=data;cached+=data.Length;
                    }
                });
                if(Parts.Kind(pack)=="part"){
                    var part=result.Part(pack);
                    foreach(string key in new[]{"P_ARTICLE_REF_CONSTRUCTION_NAME","P_ARTICLE_REF_TERMINAL_NAME"}) {
                        var pattern=Parts.Field(part,key);
                        if(pattern=="")continue;
                        string type=key.Contains("CONSTRUCTION")?"construction":"connectionpoints";
                        if(!Parts.Items(pack).Any(n=>Parts.Field(n,"name")==type) && groups[type+"\t"+pattern].Any())
                            include(type,pattern,true);
                    }
                }
                foreach(var item in Parts.Items(pack).Where(i=>Parts.Kind(i)=="partxml")){
                    XDocument xml;
                    if(!result.Metadata.TryGetValue(EdzPath.Item(item),out xml))continue;
                    foreach(var node in xml.Descendants().Where(n=>n.Attribute("partnr")!=null)){
                        string name=Parts.Field(node,"partnr");
                        string kind=node.Name.LocalName.ToLowerInvariant();
                        if(name.Length==0 || String.Equals(name,Parts.Key(pack),StringComparison.OrdinalIgnoreCase))continue;
                        if(kind=="accessoryposition" && Parts.Field(node,"parttype")=="13"){
                            if(!Parts.Items(pack).Any(x=>Parts.Field(x,"name")=="accessorylist") &&
                                groups["accessorylist\t"+name].Any())include("accessorylist",name,true);
                            continue;
                        }
                        bool accessory=kind.StartsWith("accessory",StringComparison.Ordinal);
                        if(!accessory || includeAccessories || Parts.Field(node,"necessary")=="1")
                            include("part",name,!accessory || Parts.Field(node,"necessary")=="1");
                    }
                }
            }
        }
        static XElement Clone(XElement pack) {
            var group=new XElement(pack);
            // Legacy EDZ leaves unconfigured optional slots in the manifest.
            group.Descendants("item").Where(i=>String.IsNullOrEmpty((string)i.Attribute("locator"))).Remove();
            if(group.Descendants("package").Any())throw new InvalidDataException("不支持嵌套部件包。");
            return group;
        }
    }
}
