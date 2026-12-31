using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ZBPlugins {
    // All generated files use a validated relative name. An EPLAN input reference,
    // an archive locator and a system path are different things.
    internal static class LibraryPaths {
        internal const string MacroPrefix=@"$(MD_MACROS)\";
        internal static string Relative(string value) {
            string path=(value??"").Replace('/','\\');
            if(String.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains("$(") || path.Contains("%"))
                throw new InvalidDataException("需要不含变量的相对路径 "+value);
            foreach(string part in path.Split('\\')) {
                if(String.IsNullOrWhiteSpace(part) || part=="." || part==".." || part!=ToolRules.FileName(part))
                    throw new InvalidDataException("路径中包含非法目录或文件名 "+value);
            }
            return path;
        }
        internal static string WindowName(string value) {
            string path=Relative(value);
            if(!path.EndsWith(".ema",StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Length<=4)
                throw new InvalidDataException("需要窗口宏文件名 (.ema) "+value);
            return path;
        }
        internal static string Root(string folder) {
            if(String.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder) || folder.Contains("$("))
                throw new InvalidDataException("无法确定资源根目录 "+folder);
            return Path.GetFullPath(folder).TrimEnd('\\','/')+"\\";
        }
        internal static string Under(string folder,string relative) {
            string root=Root(folder);
            string path=Path.GetFullPath(Path.Combine(root,Relative(relative)));
            if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("路径超出目录。");
            return path;
        }
        internal static string FromRoot(string folder,string absolute) {
            string root=Root(folder);
            if(!Path.IsPathRooted(absolute))throw new InvalidDataException("需要绝对路径 "+absolute);
            string full=Path.GetFullPath(absolute);
            if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("路径不在资源根目录下 "+absolute);
            return Relative(full.Substring(root.Length));
        }
        internal static string MacroReference(string path,string root) {
            path=(path??"").Replace('/','\\');
            if(path.StartsWith(MacroPrefix,StringComparison.OrdinalIgnoreCase))path=path.Substring(MacroPrefix.Length);
            if(Path.IsPathRooted(path))path=FromRoot(root,path);
            return WindowName(path);
        }
        internal static bool SamePath(string a,string b) {
            return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class MacroLibrary {
        internal readonly string Root,Folder;
        readonly ILookup<string,string> byFile;
        static IEnumerable<string> Files(string folder) {
            // Junctions can loop to an ancestor or point outside the selected library.
            foreach(string file in Directory.EnumerateFiles(folder,"*.ema"))
                if((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0 &&
                    file.EndsWith(".ema",StringComparison.OrdinalIgnoreCase))yield return file;
            foreach(string dir in Directory.EnumerateDirectories(folder)) {
                if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
                foreach(string file in Files(dir))yield return file;
            }
        }
        internal MacroLibrary(string root,string selected) {
            Root=LibraryPaths.Root(root);Folder=LibraryPaths.Root(selected);
            if(!Folder.StartsWith(Root,StringComparison.OrdinalIgnoreCase) || !Directory.Exists(Folder))
                throw new DirectoryNotFoundException("请选择当前 EPLAN 宏根目录或其子目录 "+Root);
            byFile=Files(Folder).ToLookup(x=>Path.GetFileName(x),StringComparer.OrdinalIgnoreCase);
        }
        internal string Find(string old,string mapped,out string issue) {
            issue="";
            if(String.IsNullOrWhiteSpace(old) && mapped==null){issue="未填写原宏名";return null;}
            string exact=null;
            if(mapped!=null)exact=LibraryPaths.MacroReference(mapped,Root);
            else {
                try{exact=LibraryPaths.MacroReference(old,Root);}
                catch(InvalidDataException){} // Old project paths can be outside the current library.
            }
            string leaf=Path.GetFileName(exact??old.Replace('/','\\'));
            var set=byFile[leaf];
            if(exact!=null) {
                string expected=LibraryPaths.Under(Root,exact);
                string found=set.FirstOrDefault(n=>LibraryPaths.SamePath(n,expected));
                if(found!=null)return LibraryPaths.FromRoot(Root,found);
            }
            if(mapped!=null || !set.Any()){issue="所选目录中找不到目标宏";return null;}
            if(set.Skip(1).Any()){issue="同名宏不唯一，请缩小目录或指定清单";return null;}
            return LibraryPaths.FromRoot(Root,set.Single());
        }
    }

    // Optional, explicitly selected UTF-8 TSV for renames. The additional identity
    // columns protect against an object number reused by a different project.
    internal sealed class MacroMapping {
        internal string Kind,Key,Location,Old,Desired,Usage,Representation,Variant,Count,Order;
        internal static string Id(string kind,string key,string property,string variant) {
            return String.Join("\t",kind,key,kind=="Article"?property:"",kind=="Article"?variant:"");
        }
        internal string Identity {get{return Id(Kind,Key,Location,Variant);}}
        internal string Draft() {
            var columns=new List<string>{Kind,Key,Location,Old,Desired};
            if(Kind=="Box")columns.AddRange(new[]{Usage,Representation,Variant,Count});
            if(Kind=="Article")columns.AddRange(new[]{Order,Variant});
            if(columns.Any(s=>s!=null && s.Any(Char.IsControl)))
                throw new InvalidDataException("无法将含换行或制表符的宏引用导出为 TSV。");
            // Drafts start disabled. A reviewer enables only renamed references.
            return "#"+String.Join("\t",columns);
        }
        internal static void WriteDraft(string file,IEnumerable<MacroMapping> entries) {
            var lines=entries.Select(m=>m.Draft()).ToArray();
            if(lines.Length==0)throw new InvalidOperationException("当前筛选没有可导出的宏引用。");
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(output,new UTF8Encoding(true))){
                writer.WriteLine("# UTF-8 TSV。用文本编辑器修改第 5 列目标路径，只移除已核对记录开头的 #。请保留其他列。");
                writer.WriteLine("# Box     对象号  完整页名  原路径  目标路径  用途  表达类型  变体  图元数");
                writer.WriteLine("# Space   对象号  显示名    原路径  目标路径");
                writer.WriteLine("# Article 部件号  属性号    原路径  目标路径  订货号  变型");
                foreach(string line in lines)writer.WriteLine(line);
            }
        }
        internal static Dictionary<string,MacroMapping> Load(string file) {
            if(String.IsNullOrWhiteSpace(file))return null;
            var map=new Dictionary<string,MacroMapping>();
            int index=0;
            foreach(string line in File.ReadLines(file,new UTF8Encoding(false,true))) {
                index++;
                if(String.IsNullOrWhiteSpace(line) || line.StartsWith("#",StringComparison.Ordinal))continue;
                var x=line.Split('\t');
                string error="宏路径清单第 "+index+" 行格式错误或重复。";
                if(x.Length<5 || String.IsNullOrWhiteSpace(x[1]) || String.IsNullOrWhiteSpace(x[4]))
                    throw new InvalidDataException(error);
                var m=new MacroMapping{Kind=x[0],Key=x[1],Location=x[2],Old=x[3],Desired=x[4]};
                int count;
                if(m.Kind=="Box" && x.Length==9 && Int32.TryParse(x[8],out count) && count>0){
                    m.Usage=x[5];m.Representation=x[6];m.Variant=x[7];m.Count=x[8];
                } else if(m.Kind=="Article" && x.Length==7 && (x[2]=="22145" || x[2]=="22010")){
                    m.Order=x[5];m.Variant=x[6];
                } else if(m.Kind!="Space" || x.Length!=5)throw new InvalidDataException(error);
                if(map.ContainsKey(m.Identity))throw new InvalidDataException(error);
                map.Add(m.Identity,m);
            }
            if(map.Count==0)throw new InvalidDataException("宏路径清单为空。");
            return map;
        }
    }
}
