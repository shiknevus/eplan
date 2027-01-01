using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace ZBPlugins {
    // Use only the installed archive utility. No shell, command files, macros or scripts.
    internal static partial class EdzArchive {
        [ThreadStatic] static Func<bool> stopping;
        internal static T WithCancellation<T>(Func<bool> stop,Func<T> action) {
            var prior=stopping;
            stopping=stop;
            try{return action();}finally{stopping=prior;}
        }
        internal static void CheckStop(){if(stopping!=null && stopping())throw new OperationCanceledException();}
        static readonly Lazy<string> Tool=new Lazy<string>(()=>Executables().FirstOrDefault(p=>
            !String.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p) && File.Exists(p) &&
            new[]{"7z.exe","7za.exe"}.Contains(Path.GetFileName(p),StringComparer.OrdinalIgnoreCase)));
        static IEnumerable<string> Executables() {
            yield return Environment.GetEnvironmentVariable("ZBPLUGINS_7ZIP");
            foreach(string key in new[]{@"SOFTWARE\7-Zip",@"SOFTWARE\WOW6432Node\7-Zip"}) {
                using(var installed=Registry.LocalMachine.OpenSubKey(key)) {
                    if(installed==null)continue;
                    string folder=installed.GetValue("Path") as string;
                    if(!String.IsNullOrEmpty(folder))yield return Path.Combine(folder,"7z.exe");
                }
            }
            foreach(var special in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
                yield return Path.Combine(Environment.GetFolderPath(special),"7-Zip","7z.exe");
            // A registered application can supply the standalone console distribution.
            using(var apps=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")) {
                if(apps==null)yield break;
                foreach(var name in apps.GetSubKeyNames()) {
                    using(var app=apps.OpenSubKey(name)) {
                        string dir=app==null?null:app.GetValue("InstallLocation") as string;
                        if(String.IsNullOrWhiteSpace(dir) || dir.IndexOfAny(Path.GetInvalidPathChars())>=0 || !Path.IsPathRooted(dir))continue;
                        if(name.StartsWith("7-Zip",StringComparison.OrdinalIgnoreCase))yield return Path.Combine(dir,"7z.exe");
                        yield return Path.Combine(dir,"System","7za.exe");
                    }
                }
            }
        }
        internal static string Executable {get{return Tool.Value;}}
        internal static string SafeLeaf(string leaf) {
            if(String.IsNullOrWhiteSpace(leaf) || leaf!=Path.GetFileName(leaf) || leaf!=ToolRules.FileName(leaf)
                || leaf.StartsWith("@") || leaf.StartsWith("-"))throw new InvalidDataException("无效的物料文件名 "+leaf);
            return leaf;
        }
        static string Quote(string s) {
            if(String.IsNullOrEmpty(s) || s.Contains("\"") || s.Contains("\n") || s.Contains("\r") || s.EndsWith("\\"))
                throw new InvalidOperationException("无效的归档参数。");
            return "\""+s+"\"";
        }
        static byte[] Run(string folder, params string[] args) {return Run(folder,false,args);}
        static byte[] Run(string folder,bool digest,params string[] args) {
            return Pipe(folder,stream=>{
                if(digest)using(var sha=SHA256.Create())return sha.ComputeHash(stream);
                var block=new byte[32768];long size=0;
                bool headerOnly=args.Length>0 && args[0]=="e" && args.Last().EndsWith(".ema",StringComparison.OrdinalIgnoreCase);
                using(var buffer=new MemoryStream()) {
                    int n;while((n=stream.Read(block,0,block.Length))>0){
                        if(size<8*1024*1024)buffer.Write(block,0,n);
                        size+=n;
                    }
                    if(!headerOnly && size>8*1024*1024)throw new InvalidDataException("EDZ 元数据过大。");
                    return buffer.ToArray();
                }
            },args);
        }
        // New readers can stream a large manufacturer archive without buffering
        // all of its parts. The consumer must not invoke the EPLAN API.
        internal static T Pipe<T>(string folder,Func<Stream,T> consume,params string[] args) {
            CheckStop();
            string executable=Executable;
            if(executable==null)throw new FileNotFoundException("请安装 7-Zip，或将 ZBPLUGINS_7ZIP 指向 7z.exe 或 7za.exe。");
            var psi=new ProcessStartInfo(executable,String.Join(" ",args.Select(Quote))) {
                WorkingDirectory=folder,CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardError=true,RedirectStandardOutput=true,RedirectStandardInput=true
            };
            psi.EnvironmentVariables["TEMP"]=folder;
            psi.EnvironmentVariables["TMP"]=folder;
            using(var process=Process.Start(psi)) {
                process.StandardInput.Close();
                var err=process.StandardError.ReadToEndAsync();
                var cancel=stopping;
                var read=Task.Run(()=>WithCancellation(cancel,()=>consume(process.StandardOutput.BaseStream)));
                var clock=Stopwatch.StartNew();
                try{
                    while(!process.WaitForExit(80)) {
                        // A rejected stream may still be blocking the producer.
                        if(read.IsFaulted || read.IsCanceled)read.GetAwaiter().GetResult();
                        CheckStop();
                        if(clock.ElapsedMilliseconds>=120000)throw new TimeoutException("归档操作超时。");
                    }
                }catch{
                    // Only terminate the private 7-Zip process working on a
                    // staged file. Never interrupt EPLAN or another export.
                    if(!process.HasExited)try{process.Kill();process.WaitForExit(3000);}catch(InvalidOperationException){}
                    try{read.GetAwaiter().GetResult();}catch(Exception){}
                    throw;
                }
                var data=read.GetAwaiter().GetResult();
                CheckStop();
                if(process.ExitCode!=0)throw new IOException("归档校验失败 "+process.ExitCode+" "+err.GetAwaiter().GetResult().Trim());
                return data;
            }
        }
        internal static string ResourceDigest(string archive,string item) {
            return BitConverter.ToString(Run(Path.GetDirectoryName(archive),true,"e","-so","-y","-spd",archive,
                LibraryPaths.Relative(item))).Replace("-","").ToLowerInvariant();
        }
        internal static string Digest(string file) {
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
            using(var sha=SHA256.Create()){
                var block=new byte[(int)Math.Min(65536,Math.Max(1,stream.Length))];
                int n;
                while((n=stream.Read(block,0,block.Length))!=0) {
                    CheckStop();
                    sha.TransformBlock(block,0,n,block,0);
                }
                sha.TransformFinalBlock(block,0,0);
                return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
            }
        }
        internal static string Variants(string file) {
            using(var data=File.OpenRead(file))return Variants(data,file);
        }
        internal static string Variants(Stream data,string file) {
            using(var reader=XmlReader.Create(data,new XmlReaderSettings{ DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null })) {
                var pairs=new List<string>();
                reader.MoveToContent();
                if(reader.LocalName!="EplanPxfRoot"||reader.GetAttribute("Type")!="WindowMacro")
                    throw new InvalidDataException("不是窗口宏 "+Path.GetFileName(file));
                while(reader.Read()) {
                    if(reader.NodeType==XmlNodeType.EndElement && reader.LocalName=="EplPxfDir")break;
                    // Older window macros store variants directly without EplPxfDir.
                    if(reader.NodeType==XmlNodeType.Element && (reader.LocalName=="EplPxfDirEntry" ||
                        (reader.Depth==1 && reader.LocalName=="MacroVariant")))
                    {
                        int type,id;
                        if(!Int32.TryParse(reader.GetAttribute("MacroFuncType"),out type) || type<0 ||
                           !Int32.TryParse(reader.GetAttribute("VariantId"),out id) || id<0)
                            throw new InvalidDataException("宏表达类型或变体编号错误 "+Path.GetFileName(file));
                        pairs.Add(type+"_"+id);
                    }
                }
                if(pairs.Distinct().Count()!=pairs.Count)throw new InvalidDataException("宏表达类型和变体重复 "+Path.GetFileName(file));
                if(pairs.Count==0)throw new InvalidDataException("宏中没有表达类型 "+Path.GetFileName(file));
                return String.Join(",",pairs.OrderBy(s=>s,StringComparer.Ordinal));
            }
        }
        internal static XDocument Xml(byte[] content) {
            using(var bytes=new MemoryStream(content))
            using(var reader=XmlReader.Create(bytes,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=8*1024*1024}))return XDocument.Load(reader);
        }
        static XDocument ReadXml(string archive,string name) {
            var data=Run(Path.GetDirectoryName(archive),"e","-so","-y","-spd",archive,name);
            return Xml(data);
        }
        internal static void ValidateManifest(XDocument manifest, string part, string variant, Func<string,XDocument> get) {
            var packages=manifest.Descendants("package").Where(x=>(string)x.Attribute("type")=="part").ToArray();
            var roots=packages.Where(x=>(string)x.Attribute("key")==part).ToArray();
            if(roots.Length!=1)throw new InvalidDataException("EDZ 清单中找不到唯一主件 "+part);
            // Native EDZ may also contain assembly members, accessories and property definitions.
            foreach(var linked in packages.Where(x=>x!=roots[0])) {
                string number=(string)linked.Attribute("key");
                var refItem=linked.Descendants("item").SingleOrDefault(n=>(string)n.Attribute("name")=="part");
                if(refItem==null || String.IsNullOrWhiteSpace(number))
                    throw new InvalidDataException("缺少关联部件条目 "+number);
                var match=get(SafeLeaf((string)refItem.Attribute("locator"))).Root.Element("part");
                if(match==null || (string)match.Attribute("P_ARTICLE_PARTNR")!=number || !match.Elements("variant").Any())
                    throw new InvalidDataException("关联部件或变型不符 "+number);
            }
            var package=roots[0];
            var items=package.Descendants("item").ToList();
            var partfile=items.Single(n=>(string)n.Attribute("name")=="part");
            var info=get(SafeLeaf((string)partfile.Attribute("locator"))).Root.Element("part");
            if(info==null || (string)info.Attribute("P_ARTICLE_PARTNR")!=part ||
                !info.Elements("variant").Any(v=>(string)v.Attribute("P_ARTICLE_VARIANT")==variant))
                throw new InvalidDataException("包内变型与选择不符。");
            var types=new Dictionary<string,string> {
                {"P_ARTICLE_GROUPSYMBOLMACRO","groupsymbolmacro"},{"P_ARTICLE_MACRO","graphicmacro"},
                {"P_ARTICLE_PICTUREFILE","picturefile"},{"P_ARTICLE_REF_TERMINAL_NAME","connectionpoints"}
            };
            foreach(var pair in types) {
                string val=(string)info.Attribute(pair.Key);
                if(String.IsNullOrWhiteSpace(val))continue;
                if(pair.Value=="connectionpoints") {
                    if(!items.Where(n=>(string)n.Attribute("name")==pair.Value).Any(n=>
                        get(SafeLeaf((string)n.Attribute("locator"))).Descendants("terminal").Any(t=>
                        (string)t.Attribute("P_PART_TERMINAL_NAME")==val)))
                        throw new InvalidDataException("缺少连接点图样 "+val);
                } else if(!items.Any(n=>(string)n.Attribute("name")==pair.Value &&
                    String.Equals(Path.GetFileName((string)n.Attribute("locator")),Path.GetFileName(val),StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("包清单未包含 "+val);
            }
        }
        static void CheckItems(string file,XDocument manifest) {
            var bytes=Run(Path.GetDirectoryName(file),"l","-slt","-ba","-sccUTF-8",file);
            var paths=new HashSet<string>(Encoding.UTF8.GetString(bytes)
                .Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Where(x=>x.StartsWith("Path = ",StringComparison.Ordinal))
                .Select(x=>x.Substring(7).Replace('/','\\')),StringComparer.OrdinalIgnoreCase);
            foreach(string path in paths)LibraryPaths.Relative(path);
            foreach(var node in manifest.Descendants("item")) {
                // P8 emits a blank optional placement for mounting accessories without an assigned position.
                if(Optional(node))continue;
                string name=(@"items\"+(string)node.Attribute("type")+@"\"+(string)node.Attribute("locator")).Replace('/','\\');
                if(!paths.Contains(name)) throw new InvalidDataException("清单中的资源未写入归档 "+name);
            }
        }
        internal static void Check(string file,string part,string variant,bool native) {
            if(!File.Exists(file)||new FileInfo(file).Length<64)throw new InvalidDataException("未生成有效的 EDZ。");
            using(var input=File.OpenRead(file)){
                var signature=new byte[6];
                if(input.Read(signature,0,6)!=6 || !signature.SequenceEqual(new byte[]{55,122,188,175,39,28}))
                    throw new InvalidDataException("EDZ 文件头不正确。");
            }
            Run(Path.GetDirectoryName(file),"t","-y","-bso0",file);
            if(native) {
                var man=ReadXml(file,"manifest.xml");
                ValidateLocators(man);
                CheckItems(file,man);
                ValidateManifest(man,part,variant,n=>ReadXml(file,@"items\partxml\"+n));
            }
        }
    }
}
