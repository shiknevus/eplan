using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal static class PatternShape {
        static readonly string[] Terminal={"name","xpos","ypos","zpos","xdir","ydir","zdir","level","direction","targetinfo"};
        static readonly string[] Hole={"xpos","ypos","angle","type","subtype","dimension1","dimension2","dimension3",
            "drillnthhole","fabricatealways","spacingend","spacingrepeat"};
        internal static bool IsPattern(XElement n){return n.Name=="terminal" || n.Name=="construction";}
        internal static string Key(XElement n){
            return n.Name+"\t"+Parts.Field(n,n.Name=="terminal"?"P_PART_TERMINAL_NAME":"P_PART_CONSTRUCTION_NAME");
        }
        static string Value(XElement n,string name){
            string raw=Parts.Field(n,name);
            if(name=="name")return raw;
            if(raw=="")return "0";
            double value;
            return Review.Number(raw,out value)?Math.Round(value,5).ToString("0.#####",CultureInfo.InvariantCulture):raw;
        }
        internal static string Geometry(XElement n){
            // EPLAN renumbers pos and appends optional default properties on
            // import. Compare actual points, preserving e.g. pins 01 and 1.
            bool cp=n.Name=="terminal";
            string[] names=cp?Terminal:Hole;
            var result=n.Elements(cp?"terminalPosition":"drillingPosition")
                .Select(r=>String.Join("\t",names.Select(k=>Value(r,k)))).OrderBy(x=>x,StringComparer.Ordinal);
            string header=cp?Value(n,"P_PART_TERMINAL_DIRECTION"):"";
            return EdzPath.Hash(System.Text.Encoding.UTF8.GetBytes(header+"\n"+String.Join("\n",result)));
        }
    }
    // Prepare only the resources named by a selected part. The EPLAN EDZ
    // converter can install files globally even for a different target DB.
    // We use the XML importer for records and control file writes separately.
    internal sealed class AssetWrite {
        internal string Path,Temp,Digest;
        internal bool Exists;
        internal bool Check(){
            EdzPath.NoLinks(System.IO.Path.GetDirectoryName(Path));
            if(Directory.Exists(Path))throw new IOException("目标文件位置已有目录 "+Path);
            if(!File.Exists(Path))return false;
            if((File.GetAttributes(Path)&FileAttributes.ReparsePoint)!=0 || EdzArchive.Digest(Path)!=Digest)
                throw new IOException("已存在不同内容，不能覆盖 "+Path);
            return true;
        }
        internal void Install(){
            if(Check())return;
            if(Exists)throw new IOException("确认后资源已移除 "+Path);
            string parent=System.IO.Path.GetDirectoryName(Path);
            Directory.CreateDirectory(parent);
            using(var stage=new EdzWork(parent)){
                var temp=stage.At("asset.tmp");
                File.Copy(Temp,temp,false);
                if(EdzArchive.Digest(temp)!=Digest)throw new IOException("暂存资源已变更 "+Path);
                File.Move(temp,Path);
            }
            if(!Check())throw new IOException("资源写入失败 "+Path);
        }
    }
    internal sealed class Destination {
        internal readonly string File,Title,Identity,MacroRoot,ImageRoot,DocumentRoot;
        internal bool Independent {get{return File!=null;}}
        internal Destination(string file,string title,string identity,string macros,string images,string docs) {
            File=file;Title=title;Identity=identity;MacroRoot=macros;ImageRoot=images;DocumentRoot=docs;
        }
        internal static Destination Local(string file){
            file=Path.GetFullPath(file);
            if(!file.EndsWith(".alk",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请选择 .alk 部件数据库。");
            string folder=Path.Combine(Path.GetDirectoryName(file),Path.GetFileNameWithoutExtension(file)+"_资源");
            return new Destination(file,file,file,Path.Combine(folder,"宏"),Path.Combine(folder,"图片"),Path.Combine(folder,"文档"));
        }
        internal void CheckIndependent(string current){
            if(!Independent || String.IsNullOrWhiteSpace(current))return;
            string path=current.Split('|')[0].Trim();
            if(path.EndsWith(".alk",StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(path) &&
                EdzPath.Names.Equals(File,Path.GetFullPath(path)))
                throw new InvalidOperationException("此文件是 EPLAN 当前部件库。请选择其他独立库，或明确选择“EPLAN 当前部件库”重新预检。");
        }
        internal string Resolve(XElement item,out string variable) {
            var type=Parts.Kind(item);
            string folder;
            switch(type){
                case "macro":variable="$(MD_MACROS)";folder=MacroRoot;break;
                case "picture":case "gmacro":variable="$(MD_IMG)";folder=ImageRoot;break;
                case "document":variable="$(MD_DOCUMENTS)";folder=DocumentRoot;break;
                default:throw new InvalidDataException("无法确定资源用途 "+type);
            }
            return EdzPath.Under(folder,Parts.Field(item,"locator"));
        }
    }
    internal sealed class ImportLine {
        internal PartRow Row;
        internal string Error="",Original="",Details="";
        internal int WrittenFiles;
        internal bool Exists,Selected;
        internal XElement Part;
        internal XAttribute[] Header;
        internal readonly List<XElement> Dependencies=new List<XElement>();
        internal readonly List<AssetWrite> Assets=new List<AssetWrite>();
        internal string[] Related=new string[0];
        internal KeyValuePair<string,string>[] Shapes=new KeyValuePair<string,string>[0];
        string spool,checksum;
        internal bool Prepared {get{return Part!=null || spool!=null;}}
        // Keep the large XML trees off the heap when a user imports a whole
        // product series. The reviewed record can only be reloaded unchanged.
        internal void Park(EdzWork work){
            var data=new XDocument(new XElement("partsmanagement",Header,Part,Dependencies));
            byte[] bytes=EdzPath.Bytes(data);
            if(bytes.Length>64*Archive.MB)throw new InvalidDataException("关联数据超过 64 MB，请缩小可选附件范围。");
            spool=work.At(Guid.NewGuid().ToString("N")+".stage");
            checksum=EdzPath.Hash(bytes);EdzPath.NewFile(spool,bytes);
            Release();
        }
        internal void Release(){
            if(spool==null)return;
            Part=null;Header=null;Dependencies.Clear();
        }
        internal void Restore(){
            if(spool==null || Part!=null)return;
            if(new FileInfo(spool).Length>64*Archive.MB)throw new IOException("暂存记录长度异常。");
            var bytes=File.ReadAllBytes(spool);
            if(EdzPath.Hash(bytes)!=checksum)throw new IOException("预检后暂存的部件数据已变化。");
            var root=EdzPath.Xml(bytes,64).Root;
            Header=root.Attributes().ToArray();
            Part=root.Elements().First();Dependencies.AddRange(root.Elements().Skip(1));
        }
        internal string[] Variants {get{return Parts.Variants(Part);}}
        internal string Operation {get{return Error!=""?"不可导入":Exists?"更新":"新增";}}
        internal string Description {get{return Error==""?Details:Error;}}
        internal void Block(string reason){Selected=false;Error+=(Error==""?"":"\r\n")+reason;}
        internal string FileInfo {get{return Assets.Count(x=>!x.Exists)+" 新增 / "+Assets.Count(x=>x.Exists)+" 复用";}}
        internal string[] Cells(){return new[]{Operation,Row.Number,Row.Variants,Row.Order,Row.Type,FileInfo,Description,Row.Source.Path};}
        internal static readonly string[] Columns={"操作","部件编号","变型","订货号","型号","文件","差异或原因","来源"};
        internal string Xml(EdzWork work,IEnumerable<XElement> records){
            string path=work.At(Guid.NewGuid().ToString("N")+".xml");
            var data=records.ToList();
            new XDocument(new XElement("partsmanagement",Header,new XAttribute("count",data.Count),data)).Save(path);
            return path;
        }
    }

    internal sealed class ImportPlan : IDisposable {
        internal readonly EdzWork Work=new EdzWork();
        internal readonly Destination Target;
        internal readonly bool FileExisted;
        internal readonly List<ImportLine> Lines=new List<ImportLine>();
        readonly Dictionary<string,AssetWrite> staged=new Dictionary<string,AssetWrite>(EdzPath.Names);
        internal ImportPlan(Destination target){Target=target;FileExisted=target.Independent && File.Exists(target.File);}
        internal void CheckTarget(){
            if(!Target.Independent)return;
            EdzPath.NoLinks(Path.GetDirectoryName(Target.File));
            string database=Path.ChangeExtension(Target.File,".adb");
            if(!FileExisted && (Directory.Exists(database) || File.Exists(database)))
                throw new IOException("库文件旁已有同名 .adb 数据，不能新建。请选择其他名称。");
            if(File.Exists(Target.File)!=FileExisted || Directory.Exists(Target.File) ||
                (FileExisted && (File.GetAttributes(Target.File)&FileAttributes.ReparsePoint)!=0))
                throw new IOException("独立库路径已变化或指向链接，请重新选择。");
            if(Directory.Exists(database))EdzPath.NoLinks(database);
        }
        public void Dispose(){Work.Dispose();}
        static string Property(XElement item) {
            var role=Parts.Field(item,"name");
            for(int i=0;i<Review.Links.GetLength(0);i++)if(Review.Links[i,0]==role)return Review.Links[i,1];
            if(role=="ecabinetmacro")return "P_ARTICLE_ECABINET_MACRO";
            if(Regex.IsMatch(role,@"^externalDocument\d+$"))return "P_ARTICLE_EXTERNAL_DOCUMENT_"+role.Substring("externalDocument".Length);
            throw new InvalidDataException("无法确定资源属性 "+role);
        }
        static void CheckType(XElement item) {
            string kind=Parts.Kind(item),path=Parts.Field(item,"locator");
            string ext=Path.GetExtension(path).ToLowerInvariant();
            string formats=kind=="macro"?".ema .ems .emp .emv":
                kind=="document"?".pdf .dxf .dwg .stp .step .txt .csv .docx .xlsx .jpg .png .jpeg":
                ".jpg .png .jpeg .bmp .gif .tif .tiff .emf .wmf";
            if(!formats.Split(' ').Contains(ext))throw new InvalidDataException("未识别的主数据文件格式 "+path);
        }
        AssetWrite Stage(Payload data,string destination) {
            string digest=data.Digest();
            lock(staged){
                AssetWrite write;
                string key=destination+"\t"+digest;
                if(staged.TryGetValue(key,out write))return write;
                string temp=Work.At(digest+".bin");
                write=new AssetWrite{Path=destination,Temp=temp,Digest=digest};
                write.Exists=write.Check();
                if(!write.Exists && !File.Exists(temp))data.Write(temp);
                staged.Add(key,write);return write;
            }
        }
        static void ValidateDependency(XElement n) {
            var allowed=new[]{"address","terminal","construction","accessorylist","accessoryplacement","propertydefinition","userdefinedpropertydefinition"};
            if(!allowed.Contains(n.Name.LocalName) || n.Descendants("part").Any())
                throw new InvalidDataException("含未识别的关联记录 "+n.Name);
        }
        internal ImportLine Add(PartRow row,Package package,bool park=false) {
            var errors=Review.Check(package);
            var blocks=errors.Where(x=>x.Blocking).Select(x=>x.Message).Distinct().ToArray();
            if(blocks.Length!=0)throw new InvalidDataException(String.Join("；",blocks));
            var line=new ImportLine{Row=row,Part=new XElement(package.Article),
                Header=package.Article.Parent.Attributes().Where(a=>a.Name!="count" && a.Name!="database").Select(a=>new XAttribute(a)).ToArray()};
            var notes=new List<string>();
            foreach(var group in package.Articles){
                var part=group==package.Main?line.Part:new XElement(package.Part(group));
                if(group!=package.Main)line.Dependencies.Add(part);
                foreach(var item in Parts.Items(group).Where(x=>Parts.Kind(x)!="partxml")) {
                    CheckType(item);
                    string variable;
                    string path=Target.Resolve(item,out variable);
                    string attr=Property(item),old=Parts.Field(part,attr);
                    string predicted=variable+"\\"+EdzPath.Literal(Parts.Field(item,"locator"));
                    var pieces=old.Split(new[]{'\n'},2);
                    if(old!="" && !EdzPath.Names.Equals(pieces[0].Replace('/','\\').Trim(),predicted) &&
                        !EdzPath.Names.Equals(pieces[0].Replace('/','\\').Trim(),Parts.Field(item,"locator").Replace('/','\\')))
                        throw new InvalidDataException("资源属性与清单不一致，请先标准化 "+old+" → "+predicted);
                    string adjusted=Target.Independent?path:predicted;
                    part.SetAttributeValue(attr,adjusted+(pieces.Length>1?"\n"+pieces[1]:""));
                    var asset=Stage(package.Files[EdzPath.Item(item)],path);
                    if(!line.Assets.Contains(asset))line.Assets.Add(asset);
                }
            }
            foreach(var doc in package.Metadata.Values) {
                if(doc.Root.Element("part")!=null)continue;
                if(doc.Root.Elements().Count()!=1)throw new InvalidDataException("关联 XML 包含多项记录，无法唯一确定范围。");
                var data=doc.Root.Elements().Single();ValidateDependency(data);
                line.Dependencies.Add(new XElement(data));
            }
            var more=line.Dependencies.Where(x=>x.Name=="part").Select(x=>Parts.Field(x,"P_ARTICLE_PARTNR")).ToArray();
            line.Related=more;
            line.Shapes=line.Dependencies.Where(PatternShape.IsPattern).Select(n=>
                new KeyValuePair<string,string>(PatternShape.Key(n),PatternShape.Geometry(n))).ToArray();
            if(more.Length>0)notes.Add("关联部件（仅追加） "+String.Join("、",more));
            if(errors.Count>0)notes.AddRange(errors.Select(x=>x.Group+"  "+x.Message).Distinct());
            line.Details=String.Join("\r\n",notes);
            if(park)line.Park(Work);
            lock(Lines)Lines.Add(line);
            return line;
        }
        internal void Read(IList<PartRow> rows,bool attachments,CancellationToken token,Action<string,int> report){
            var order=new Dictionary<PartRow,int>();
            for(int i=0;i<rows.Count;i++)order[rows[i]]=i;
            Batch.ParallelVisit(rows,attachments,token,report,(row,p)=>Add(row,p,rows.Count>=256),
                (row,error)=>{lock(Lines)Lines.Add(new ImportLine{Row=row,Error=error});},75);
            Lines.Sort((a,b)=>order[a.Row].CompareTo(order[b.Row]));
            Conflicts();
        }
        internal void Conflicts() {
            foreach(var g in Lines.GroupBy(x=>x.Row.Number,EdzPath.Names).Where(x=>x.Count()>1))
                foreach(var x in g)x.Block("同一批有多个同号部件，请只选一个版本。");
            foreach(var g in Lines.SelectMany(x=>x.Assets.Select(a=>new{a,x})).GroupBy(t=>t.a.Path,EdzPath.Names)){
                if(g.Select(x=>x.a.Digest).Distinct().Count()>1)
                    foreach(var t in g)t.x.Block("批内同名文件内容不同 "+g.Key);
            }
            var targets=new HashSet<string>(Lines.Select(x=>x.Row.Number),EdzPath.Names);
            foreach(var g in Lines.SelectMany(x=>x.Shapes.Select(d=>new{x,d})).GroupBy(t=>t.d.Key,EdzPath.Names)){
                if(g.Select(t=>t.d.Value).Distinct().Take(2).Count()>1)
                    foreach(var t in g)t.x.Block("批内同名图样的接点或开孔数据不同 "+g.Key);
            }
            foreach(var x in Lines){
                foreach(var id in x.Related.Where(targets.Contains))x.Block("关联件也被单独选中，请分批导入 "+id);
            }
        }
    }
}
