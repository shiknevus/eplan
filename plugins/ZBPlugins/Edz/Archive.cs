using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    // The input archive is never extracted to the file system. An item's locator
    // is a literal archive name, not a URL or an expandable Windows path.
    internal static class EdzPath {
        internal static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
        internal static string Literal(string value) {
            string path=(value??"").Replace('/','\\');
            if(path.Length==0 || path.Length>1024 || path.Contains("$(") || path.IndexOfAny(Path.GetInvalidPathChars())>=0 || Path.IsPathRooted(path))
                throw new InvalidDataException("无效的包内路径 "+value);
            foreach(string token in path.Split('\\'))
                if(String.IsNullOrWhiteSpace(token) || token=="." || token==".." ||
                    token.Length>255 || token.Any(Char.IsControl) || token!=ToolRules.FileName(token))
                    throw new InvalidDataException("无效的包内路径 "+value);
            return path;
        }
        internal static string Leaf(string value) {
            if(Literal(value).Contains("\\"))throw new InvalidDataException("需要文件名 "+value);
            return value;
        }
        // Some legacy ZIPs contain two adjacent separators inside a locator.
        // 7-Zip must receive the exact member name. Validate the canonical
        // relative path too and only use that canonical form on disk.
        internal static string Member(string value){
            string raw=(value??"").Replace('/','\\');
            if(!raw.Contains(@"\\"))return Literal(raw);
            if(raw.Length>1024 || raw.StartsWith("\\",StringComparison.Ordinal) || raw.EndsWith("\\",StringComparison.Ordinal))
                throw new InvalidDataException("无效的包内路径 "+value);
            Literal(Canonical(raw));return raw;
        }
        internal static string Canonical(string name){
            while(name.Contains(@"\\"))name=name.Replace(@"\\",@"\");
            return name;
        }
        internal static string Item(XElement n) {
            return @"items\"+Leaf((string)n.Attribute("type"))+@"\"+Member((string)n.Attribute("locator"));
        }
        internal static string Under(string folder,string name) {
            var root=LibraryPaths.Root(folder);
            var full=Path.GetFullPath(Path.Combine(root,Literal(name)));
            if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new IOException("文件越过目标目录。");
            return full;
        }
        internal static void NoLinks(string path) {
            for(var d=new DirectoryInfo(path);d!=null;d=d.Parent) {
                if(d.Exists && (d.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("不通过链接目录写入文件 "+d.FullName);
            }
        }
        internal static string Hash(byte[] data) {
            using(var sha=SHA256.Create())return Hex(sha.ComputeHash(data));
        }
        internal static string Hex(byte[] value){return BitConverter.ToString(value).Replace("-","").ToLowerInvariant();}
        internal static XDocument Xml(byte[] data,int mb=16) {
            using(var bytes=new MemoryStream(data,false))
            using(var reader=XmlReader.Create(bytes,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=mb*1024L*1024L}))return XDocument.Load(reader);
        }
        internal static byte[] Bytes(XDocument doc) {
            using(var s=new MemoryStream()) {
                using(var w=XmlWriter.Create(s,new XmlWriterSettings{Encoding=new UTF8Encoding(false),
                    Indent=true,IndentChars=" ",NewLineHandling=NewLineHandling.Entitize}))doc.Save(w);
                return s.ToArray();
            }
        }
        internal static void NewFile(string path,byte[] bytes) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var s=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))s.Write(bytes,0,bytes.Length);
        }
    }

    // Only removes our own randomly named work area. Never follow a junction.
    internal sealed class EdzWork : IDisposable {
        internal readonly string Folder;
        internal EdzWork(string parent=null) {
            parent=parent??Path.GetTempPath();
            Folder=Path.Combine(Path.GetFullPath(parent),"zb_"+Guid.NewGuid().ToString("N").Substring(0,16));
            if(Directory.Exists(Folder))throw new IOException("暂存目录已存在。");
            Directory.CreateDirectory(Folder);
        }
        internal string At(string name){return EdzPath.Under(Folder,name);}
        static void Clean(DirectoryInfo d) {
            if(!d.Exists || (d.Attributes&FileAttributes.ReparsePoint)!=0)return;
            foreach(var f in d.GetFiles()) {
                if((f.Attributes&FileAttributes.ReparsePoint)==0)f.Delete();
            }
            foreach(var sub in d.GetDirectories())Clean(sub);
            d.Delete(false);
        }
        public void Dispose(){
            try{Clean(new DirectoryInfo(Folder));}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal sealed class ArchiveEntry {
        internal string Name;
        internal int Index;
        internal long Size=-1;
        internal uint? Checksum;
        internal bool Encrypted;
    }

    // Large Pro Panel macros can expand to several hundred MB. Keep them in
    // private files for previews, copying and hashing, outside the managed heap.
    internal sealed class Payload {
        readonly byte[] data;
        readonly string file;
        internal long Length {get{return data!=null?data.Length:new FileInfo(file).Length;}}
        internal Payload(byte[] bytes){data=bytes;}
        internal Payload(string path){file=path;}
        internal Stream Open(){return data!=null?(Stream)new MemoryStream(data,false):File.OpenRead(file);}
        internal string Digest(){return data!=null?EdzPath.Hash(data):EdzArchive.Digest(file);}
        internal void Write(string path){
            if(data!=null)EdzPath.NewFile(path,data);
            else {Directory.CreateDirectory(Path.GetDirectoryName(path));File.Copy(file,path,false);}
        }
        internal byte[] Small(){
            if(Length>32*Archive.MB)throw new InvalidDataException("大文件请使用流读取。");
            return data??File.ReadAllBytes(file);
        }
    }

    internal sealed class Archive {
        internal const int MB=1024*1024;
        internal readonly string FileName;
        readonly Dictionary<string,ArchiveEntry> entries=new Dictionary<string,ArchiveEntry>(EdzPath.Names);
        readonly HashSet<string> repeated=new HashSet<string>(EdzPath.Names);
        internal IEnumerable<ArchiveEntry> Entries {get{return entries.Values;}}
        internal Archive(string file) {
            FileName=Path.GetFullPath(file);
            if(!File.Exists(FileName))throw new FileNotFoundException("找不到 EDZ "+FileName);
            EdzArchive.Pipe(Path.GetTempPath(),ReadDirectory,"l","-slt","-ba","-sccUTF-8","-y",FileName);
            Entry("manifest.xml");
        }
        int ReadDirectory(Stream s) {
            var r=new StreamReader(s,new UTF8Encoding(false,true),true,65536,true);
            int ordinal=0;
            ArchiveEntry e=null;
            for(string line;(line=r.ReadLine())!=null;) {
                int at=line.IndexOf(" = ",StringComparison.Ordinal);
                if(at<0)continue;
                string field=line.Substring(0,at),value=line.Substring(at+3);
                if(field=="Path") {
                    if(++ordinal>300000 || value.Length>2048)throw new InvalidDataException("包内文件数或路径过长。");
                    e=new ArchiveEntry{Name=value.Replace('/','\\'),Index=ordinal};
                    if(entries.ContainsKey(e.Name))repeated.Add(e.Name);
                    else entries.Add(e.Name,e);
                } else if(e!=null) {
                    if(field=="Size")e.Size=Int64.Parse(value,CultureInfo.InvariantCulture);
                    if(field=="Encrypted")e.Encrypted=value=="+";
                    uint crc;
                    if(field=="CRC" && UInt32.TryParse(value,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out crc))
                        e.Checksum=crc;
                }
            }
            return ordinal;
        }
        internal bool Contains(string name){return entries.ContainsKey(name) && !repeated.Contains(name);}
        internal ArchiveEntry Entry(string name) {
            name=EdzPath.Member(name);
            ArchiveEntry result;
            if(repeated.Contains(name))throw new InvalidDataException("包内文件重名 "+name);
            if(!entries.TryGetValue(name,out result))throw new InvalidDataException("包内缺少 "+name);
            if(result.Encrypted || result.Size<0)throw new InvalidDataException("加密或长度未知 "+name);
            return result;
        }
        static uint[] Table(){
            var t=new uint[256];
            for(uint i=0;i<t.Length;i++){
                uint v=i;
                for(int k=0;k<8;k++)v=(v>>1)^((v&1)!=0?0xedb88320u:0u);
                t[i]=v;
            }
            return t;
        }
        static readonly uint[] Crc=Table();
        static uint Checksum(byte[] b) {
            uint crc=UInt32.MaxValue;
            for(int i=0;i<b.Length;i++)crc=Crc[(crc^b[i])&255]^(crc>>8);
            return ~crc;
        }
        // With -so and a list file, 7-Zip emits in archive order. Check lengths
        // and per-file CRCs before associating streams with their manifest names.
        internal void Read(IEnumerable<string> paths,int maxItem,int maxTotal,Action<string,byte[]> accept) {
            var set=paths.Distinct(EdzPath.Names).Select(Entry).OrderBy(x=>x.Index).ToArray();
            if(set.Length==0)return;
            var large=set.FirstOrDefault(x=>x.Size>maxItem);
            if(large!=null)throw new InvalidDataException("包内文件超过读取限制 "+large.Name);
            if(set.Sum(x=>x.Size)>maxTotal)throw new InvalidDataException("所选资源过大，请分批处理。");
            if(set.Length>1 && set.Any(x=>!x.Checksum.HasValue && x.Size>0))
                throw new InvalidDataException("批量读取需要校验值，请检查资源。");
            using(var work=new EdzWork()) {
                string list=work.At("files.txt");
                File.WriteAllLines(list,set.Select(x=>x.Name),new UTF8Encoding(false));
                EdzArchive.Pipe(work.Folder,s=>{
                    foreach(var entry in set) {
                        var bytes=new byte[(int)entry.Size];
                        int at=0;
                        while(at<bytes.Length) {
                            int n=s.Read(bytes,at,Math.Min(262144,bytes.Length-at));
                            if(n==0)throw new EndOfStreamException("资源长度不符 "+entry.Name);
                            at+=n;
                        }
                        if(entry.Checksum.HasValue && Checksum(bytes)!=entry.Checksum.Value)
                            throw new InvalidDataException("资源顺序或校验值不符 "+entry.Name);
                        accept(entry.Name,bytes);
                    }
                    if(s.ReadByte()!=-1)throw new InvalidDataException("读取到了选择范围外的资源。");
                    return 0;
                },"e","-so","-y","-spd","-ssc","-scsUTF-8",FileName,"@"+list);
            }
        }
        internal byte[] Read(string name,int max=16*MB) {
            byte[] b=null;
            Read(new[]{name},max,max,(key,bytes)=>b=bytes);
            return b;
        }
        internal XDocument Manifest() {
            var doc=EdzPath.Xml(Read("manifest.xml",64*MB),64);
            if(doc.Root==null || doc.Root.Name!="manifest" || doc.Root.Elements("packages").Count()!=1)
                throw new InvalidDataException("EDZ 清单结构错误。");
            return doc;
        }
        static int Drain(Stream s){s.CopyTo(Stream.Null);return 0;}
        internal Payload Spill(string name,string path) {
            var item=Entry(name);
            long length=EdzArchive.Pipe(Path.GetDirectoryName(path),stream=>{
                long count=0;
                using(var dest=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    var b=new byte[131072];
                    int n;
                    while((n=stream.Read(b,0,b.Length))>0) {
                        count+=n;
                        if(count>item.Size)throw new InvalidDataException("资源长度与清单不符 "+name);
                        dest.Write(b,0,n);
                    }
                }
                return count;
            },"e","-so","-y","-spd","-ssc",FileName,item.Name);
            if(length!=item.Size)throw new InvalidDataException("大文件长度不符 "+name);
            return new Payload(path);
        }
        internal static void Save(string destination,IDictionary<string,Payload> contents) {
            if(File.Exists(destination) || !destination.EndsWith(".edz",StringComparison.OrdinalIgnoreCase))
                throw new IOException("需要未占用的 EDZ 输出文件名 "+destination);
            var names=contents.Keys.OrderBy(n=>n,EdzPath.Names).ToArray();
            if(!contents.ContainsKey("manifest.xml") || names.Distinct(EdzPath.Names).Count()!=names.Length)
                throw new InvalidDataException("缺少清单或存在重名资源。");
            string parent=Path.GetDirectoryName(Path.GetFullPath(destination));
            EdzPath.NoLinks(parent);
            Directory.CreateDirectory(parent);
            using(var work=new EdzWork())
            using(var pending=new EdzWork(parent)) {
                foreach(var name in names)contents[name].Write(work.At(name));
                File.WriteAllLines(work.At("pack.txt"),names,new UTF8Encoding(false));
                string file=pending.At("test.edz");
                EdzArchive.Pipe(work.Folder,Drain,"a","-t7z","-mx=3","-mmt=2","-ms=off","-scsUTF-8",
                    "-spd","-bso0","-y",file,"@pack.txt");
                var archived=new Archive(file);
                if(archived.entries.Values.Count(e=>e.Size>0)!=contents.Values.Count(v=>v.Length>0))
                    throw new InvalidDataException("输出资源数异常。");
                foreach(var large in names.Where(n=>contents[n].Length>32*MB)) {
                    string digest=EdzArchive.Pipe(work.Folder,stream=>{
                        using(var sha=SHA256.Create())return EdzPath.Hex(sha.ComputeHash(stream));
                    },"e","-so","-y","-ssc","-spd",file,large);
                    if(digest!=contents[large].Digest())throw new InvalidDataException("大文件写出后校验失败 "+large);
                }
                archived.Read(names.Where(n=>contents[n].Length<=32*MB),32*MB,768*MB,(name,data)=>{
                    if(EdzPath.Hash(data)!=contents[name].Digest())
                        throw new InvalidDataException("写出后校验失败 "+name);
                });
                File.Move(file,destination);
            }
        }
    }
}
