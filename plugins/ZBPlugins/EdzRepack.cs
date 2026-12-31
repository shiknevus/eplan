using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace ZBPlugins {
    internal static partial class EdzArchive {
        // The source manifest controls the location of each resource. A separately
        // reviewed TSV may pin versions, but is never required for discovery.
        internal sealed class Recipe {
            internal string Part,Variant,Order,Two,Three,Picture,FileName,Sha,Types2,Types3,PatternName,Source;
            internal string[] XmlFiles;
            internal XElement ExtraPattern;
            internal readonly Dictionary<string,string> Changes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,string> Hashes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal string Key {get{return ToolRules.LabelKey(Part,Variant);}}
        }
        internal static List<Recipe> Catalog(string file) {
            var records=new List<Recipe>();
            foreach(string line in File.ReadLines(file,new UTF8Encoding(false,true))) {
                if(String.IsNullOrWhiteSpace(line) || line.StartsWith("#",StringComparison.Ordinal))continue;
                var c=line.Split('\t');
                if(c.Length!=12 || String.IsNullOrWhiteSpace(c[0]) || String.IsNullOrWhiteSpace(c[1]) ||
                   !c[6].EndsWith(".edz",StringComparison.OrdinalIgnoreCase) || c[7].Length!=64 || !c[7].All(Uri.IsHexDigit))
                    throw new InvalidDataException("请检查 EDZ 清单的 12 列、部件变型、文件名和 SHA-256。");
                records.Add(new Recipe{Part=c[0],Variant=c[1],Order=c[2],Two=c[3],Three=c[4],Picture=c[5],
                    FileName=SafeLeaf(c[6]),Sha=c[7].ToLowerInvariant(),XmlFiles=c[8].Split('|').Select(SafeLeaf).ToArray(),
                    Types2=c[9],Types3=c[10],PatternName=c[11]=="-"?"":c[11]});
            }
            if(records.Count==0 || records.Select(r=>r.Key).Distinct().Count()!=records.Count ||
                records.Select(r=>r.FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=records.Count)
                throw new InvalidDataException("EDZ 清单为空或有重复的部件变型、文件名。");
            return records;
        }
        internal static Dictionary<string,XElement> Patterns(string file) {
            if(String.IsNullOrWhiteSpace(file))return new Dictionary<string,XElement>();
            var xml=Xml(File.ReadAllBytes(file));
            var patterns=xml.Descendants("terminal").ToArray();
            if(patterns.Length==0 || patterns.Any(n=>String.IsNullOrWhiteSpace((string)n.Attribute("P_PART_TERMINAL_NAME")) ||
                    !n.Elements("terminalPosition").Any()))throw new InvalidDataException("连接点图样为空或缺少点名和位置。");
            return patterns.ToDictionary(n=>(string)n.Attribute("P_PART_TERMINAL_NAME"));
        }

        static bool Optional(XElement item) {
            return (string)item.Attribute("locator")=="" && (string)item.Attribute("name")=="accessoryplacement" &&
                item.Ancestors("package").Any(n=>(string)n.Attribute("type")=="accessorylist");
        }
        static void ValidateLocators(XDocument manifest) {
            if(manifest.Root==null || manifest.Root.Name!="manifest")throw new InvalidDataException("缺少 EDZ 清单。");
            foreach(var node in manifest.Descendants("item").Where(n=>!Optional(n))) {
                SafeLeaf((string)node.Attribute("type"));
                LibraryPaths.Relative((string)node.Attribute("locator"));
            }
        }
        static string Locator(XElement package,string name) {
            var list=package.Descendants("item").Where(n=>(string)n.Attribute("name")==name)
                .Select(n=>(string)n.Attribute("locator")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(list.Length>1)throw new InvalidDataException("同一部件的资源引用不唯一 "+name);
            return list.Length==0?"":LibraryPaths.Relative(list[0]);
        }
        static bool MatchesName(string expected,string actual) {
            return LibraryPaths.SamePath(expected,actual) || LibraryPaths.SamePath(expected,Path.GetFileName(actual));
        }
        static string[] MetaFiles(XDocument man) {
            return man.Descendants("item").Where(n=>(string)n.Attribute("type")=="partxml" && !Optional(n))
                .Select(n=>SafeLeaf((string)n.Attribute("locator"))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        static XDocument AddPattern(Recipe r,XDocument man,XDocument part) {
            string name=SafeLeaf(r.PatternName+".connectionpoints.xml");
            var pkg=man.Descendants("package").Single(n=>(string)n.Attribute("type")=="part" && (string)n.Attribute("key")==r.Part);
            if(MetaFiles(man).Contains(name,StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("连接点图样与源包文件重名 "+name);
            pkg.Element("items").Add(new XElement("item",new XAttribute("type","partxml"),
                new XAttribute("name","connectionpoints"),new XAttribute("locator",name)));
            var root=new XElement("partsmanagement",part.Root.Attributes(),new XElement(r.ExtraPattern));
            root.SetAttributeValue("count",1);
            return new XDocument(root);
        }
        internal static Recipe InspectSource(string file,string macroRoot,string imageRoot,Recipe pinned,IDictionary<string,XElement> patterns) {
            string folder=Path.GetDirectoryName(file);
            var r=new Recipe{FileName=SafeLeaf(Path.GetFileName(file)),Source=file,Sha=Digest(file),PatternName=""};
            if(pinned!=null && (r.Sha!=pinned.Sha || !LibraryPaths.SamePath(r.FileName,pinned.FileName)))
                throw new InvalidDataException("源包文件或版本与清单不符。");
            var man=ReadXml(file,"manifest.xml");
            ValidateLocators(man);
            CheckItems(file,man);
            var packages=man.Descendants("package").Where(n=>(string)n.Attribute("type")=="part").ToArray();
            if(packages.Length==0)throw new InvalidDataException("包中没有部件。");
            if(pinned==null && packages.Length!=1)
                throw new InvalidDataException("包内含多个部件，请用版本清单指定主件和变型。");
            var root=pinned==null?packages[0]:packages.Single(n=>(string)n.Attribute("key")==pinned.Part);
            r.Part=(string)root.Attribute("key");
            r.XmlFiles=MetaFiles(man);
            var metadata=new Dictionary<string,XDocument>(StringComparer.OrdinalIgnoreCase);
            Func<string,XDocument> read=name=>{
                XDocument value;
                if(!metadata.TryGetValue(name,out value))metadata[name]=value=ReadXml(file,@"items\partxml\"+SafeLeaf(name));
                return value;
            };
            var xml=read(Locator(root,"part"));
            var part=xml.Root.Element("part");
            if(part==null)throw new InvalidDataException("未找到部件数据。");
            r.Variant=pinned==null?(string)part.Elements("variant").Select(n=>n.Attribute("P_ARTICLE_VARIANT")).FirstOrDefault():pinned.Variant;
            if(String.IsNullOrWhiteSpace(r.Part) || String.IsNullOrWhiteSpace(r.Variant))throw new InvalidDataException("无部件编号或变型。");
            r.Order=(string)part.Attribute("P_ARTICLE_ORDERNR")??"";
            r.Two=Locator(root,"groupsymbolmacro");r.Three=Locator(root,"graphicmacro");r.Picture=Locator(root,"picturefile");
            if(pinned!=null && (r.Order!=pinned.Order || !MatchesName(pinned.Two,r.Two) ||
                !MatchesName(pinned.Three,r.Three) || !MatchesName(pinned.Picture,r.Picture) ||
                !new HashSet<string>(pinned.XmlFiles,StringComparer.OrdinalIgnoreCase).SetEquals(r.XmlFiles)))
                throw new InvalidDataException("订货号、宏、图片或部件文件与清单不符。");
            string code=(string)part.Attribute("P_ARTICLE_REF_TERMINAL_NAME")??"";
            if(code!="" && !root.Descendants("item").Any(n=>(string)n.Attribute("name")=="connectionpoints")) {
                XElement pattern;
                if(!patterns.TryGetValue(code,out pattern))throw new InvalidDataException("缺少连接点图样 "+code+"，请提供补充 XML。");
                r.PatternName=code;r.ExtraPattern=pattern;
                metadata.Add(SafeLeaf(code+".connectionpoints.xml"),AddPattern(r,man,xml));
            }
            if(pinned!=null && pinned.PatternName!=r.PatternName)throw new InvalidDataException("连接点图样与清单不符。");
            ValidateManifest(man,r.Part,r.Variant,read);

            // Update only main-part resources. Linked parts and unrelated content stay in the original archive.
            foreach(var item in root.Descendants("item").Where(n=>!Optional(n))) {
                string kind=(string)item.Attribute("type");
                if(kind!="macro" && kind!="picture")continue;
                string locator=LibraryPaths.Relative((string)item.Attribute("locator"));
                string path=LibraryPaths.Under(kind=="macro"?macroRoot:imageRoot,locator);
                string key=@"items\"+kind+@"\"+locator;
                if(r.Changes.ContainsKey(key))continue;
                if(!File.Exists(path) || new FileInfo(path).Length==0)throw new FileNotFoundException("缺少资源 "+locator);
                if(kind=="macro") {
                    string types=Variants(path);
                    string expected=pinned==null?null:locator==r.Two?pinned.Types2:locator==r.Three?pinned.Types3:null;
                    if(expected==null) {
                        using(var source=new MemoryStream(Run(folder,"e","-so","-y","-spd",file,key)))
                            expected=Variants(source,locator);
                    }
                    if(types!=expected)throw new InvalidDataException("宏表达类型或变体已改变 "+locator);
                }
                r.Changes.Add(key,path);r.Hashes.Add(key,Digest(path));
            }
            return r;
        }

        static void PlaceXml(XDocument xml,string path) {
            if(xml.Root!=null && xml.Root.Name=="partsmanagement")xml.Root.SetAttributeValue("database",null);
            using(var target=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))xml.Save(target);
        }
        internal static void Rebuild(Recipe r,string target) {
            string folder=Path.GetDirectoryName(target);
            string stage=Path.Combine(folder,"work_"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(stage) || File.Exists(target))throw new IOException("暂存位置或输出文件已存在。");
            var files=new List<string>();
            var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase){stage};
            Func<string,string> reserve=name=>{
                string path=LibraryPaths.Under(stage,name);
                for(string dir=Path.GetDirectoryName(path); !LibraryPaths.SamePath(dir,stage); dir=Path.GetDirectoryName(dir))dirs.Add(dir);
                files.Add(name);Directory.CreateDirectory(Path.GetDirectoryName(path));
                return path;
            };
            try {
                // Update a private output file so additional native resources survive unchanged.
                File.Copy(r.Source,target,false);
                File.SetAttributes(target,FileAttributes.Normal);
                if(Digest(target)!=r.Sha)throw new InvalidDataException("预览后源包发生变化。");
                var man=ReadXml(target,"manifest.xml");
                ValidateLocators(man);
                var metadata=r.XmlFiles.ToDictionary(n=>n,n=>ReadXml(target,@"items\partxml\"+n),StringComparer.OrdinalIgnoreCase);
                if(r.ExtraPattern!=null) {
                    var part=metadata.Values.Single(d=>d.Root.Element("part")!=null &&
                        (string)d.Root.Element("part").Attribute("P_ARTICLE_PARTNR")==r.Part);
                    var pattern=AddPattern(r,man,part);
                    metadata.Add(SafeLeaf(r.PatternName+".connectionpoints.xml"),pattern);
                    PlaceXml(man,reserve("manifest.xml"));
                }
                ValidateManifest(man,r.Part,r.Variant,n=>metadata[n]);
                foreach(var pair in metadata)
                    if(pair.Value.Root.Attribute("database")!=null || !r.XmlFiles.Contains(pair.Key))
                        PlaceXml(pair.Value,reserve(@"items\partxml\"+pair.Key));
                foreach(var pair in r.Changes) {
                    string destination=reserve(pair.Key);
                    File.Copy(pair.Value,destination,false);
                    File.SetAttributes(destination,FileAttributes.Normal);
                    if(Digest(destination)!=r.Hashes[pair.Key])throw new InvalidDataException("预览后资源发生变化 "+pair.Key);
                }
                if(files.Count!=0)Run(stage,new[]{"a","-t7z","-mx=3","-mmt=2","-ms=off","-spd","-bso0","-y",target}.Concat(files).ToArray());
                Check(target,r.Part,r.Variant,true);
                foreach(var pair in r.Hashes)
                    if(ResourceDigest(target,pair.Key)!=pair.Value)throw new InvalidDataException("包内资源与预览不符 "+pair.Key);
            } finally {
                foreach(string file in files) {
                    string path=LibraryPaths.Under(stage,file);
                    if(File.Exists(path))File.Delete(path);
                }
                foreach(var dir in dirs.OrderByDescending(d=>d.Length))if(Directory.Exists(dir))Directory.Delete(dir,false);
            }
        }
    }
}
