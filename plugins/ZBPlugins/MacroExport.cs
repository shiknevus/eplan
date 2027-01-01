using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using Eplan.EplApi.DataModel.Graphics;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.DataModel.E3D;

namespace ZBPlugins {
    // Explicit object lists keep skipped variants, diagrams and unrelated pages out of the output.
    internal static class MacroExport {
        internal const string Id="ZBGenerateMacros",Title="生成窗口宏";
        internal sealed class FileGroup {
            internal readonly List<StorableObject> Objects=new List<StorableObject>();
            internal readonly List<string> Pages=new List<string>(),Types=new List<string>();
            internal string Name,Reason="",Reference="";
            internal bool FromSpace;
            internal bool Ready{get{return Reason=="";}}
            internal string Signature{get{return String.Join(",",Types.OrderBy(s=>s,StringComparer.Ordinal));}}
            internal string[] Cells(){
                return new[]{Name,Objects.Count.ToString(),Signature,Reference,String.Join(" - ",Pages),
                    Ready?(Reference==""?"新文件，待核对":"可生成"):Reason};
            }
            internal void Add(StorableObject obj,string source,string type) {
                Objects.Add(obj);Pages.Add(source);
                if(Types.Contains(type))Reason="同一表达类型和变体重复";
                if(type=="")Reason="未支持的表达类型";
                Types.Add(type);
            }
        }
        internal static string[] Header={"宏文件","对象数","类型_变体","库中类型_变体","来源","状态"};
        static FileGroup Group(Dictionary<string,FileGroup> map,string name) {
            // Only relative names may be passed to native batch generation. An absolute
            // definition can cause EPLAN to ignore the supplied output directory.
            try{name=LibraryPaths.WindowName(name);}
            catch(ArgumentException){return null;}
            catch(IOException){return null;}
            catch(InvalidDataException){return null;}
            catch(InvalidOperationException){return null;}
            FileGroup g;
            if(!map.TryGetValue(name,out g))map.Add(name,g=new FileGroup{Name=name});
            return g;
        }
        internal static List<FileGroup> Scan(Project p,out int skip) {
            var data=new Dictionary<string,FileGroup>(StringComparer.OrdinalIgnoreCase);
            skip=0;
            foreach(var b in Layout.PagesWith<MacroBox>(p,p.Pages).SelectMany(pg=>pg.AllPlacements.OfType<MacroBox>())) {
                CommandHost.Checkpoint();
                if(b.TypeOfUsage!=MacroBox.Enums.TypeOfUsage.Definition || b.ReferencedPlacements.Length==0){skip++;continue;}
                var group=Group(data,b.MacroName);
                if(group==null){skip++;continue;}
                group.Add(b,b.Page.Name,MacroAlignment.Pair((int)b.RepresentationType,b.Variant));
            }
            foreach(var sp in p.InstallationSpaces){
                CommandHost.Checkpoint();
                if(sp.Children.Length==0){skip++;continue;}
                string name=ToolUi.Value(()=>sp.Properties.INSTALLATIONSPACE_MACRO_NAME);
                bool direct=String.IsNullOrWhiteSpace(name);
                if(direct) {
                    if(String.IsNullOrWhiteSpace(sp.VisibleName)){skip++;continue;}
                    name=ToolRules.FileName(sp.VisibleName)+".ema";
                }
                var group=Group(data,name);
                if(group==null){skip++;continue;}
                if(group.Objects.Count>0 && direct!=group.FromSpace)group.Reason="自动命名与已有宏定义冲突";
                group.FromSpace=direct;
                group.Add(sp,(direct?"整个布局空间 - ":"")+sp.VisibleName,
                    MacroAlignment.Pair(10,direct?0:MacroAlignment.SpaceVariant(sp)));
            }
            string folder=PackageExport.MacroFolder;
            foreach(var g in data.Values) {
                CommandHost.Checkpoint();
                string file=LibraryPaths.Under(folder,g.Name);
                try {
                    if(!File.Exists(file))continue;
                    g.Reference=EdzArchive.Variants(file);
                    if(g.Reference!=g.Signature)g.Reason="表达类型或变体与库不一致";
                } catch(Exception e) {g.Reason="无法核对正式宏 "+e.Message;}
            }
            return data.Values.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToList();
        }
        // Native generation can emit nested macros in addition to the selected files.
        // Keep these in an isolated work directory. Never traverse a junction on cleanup.
        static void RemoveWork(string directory) {
            if(!Directory.Exists(directory))return;
            foreach(string entry in Directory.GetFileSystemEntries(directory)) {
                var flags=File.GetAttributes(entry);
                if((flags&FileAttributes.ReparsePoint)!=0)throw new IOException("暂存目录中存在重解析点 "+entry);
                if((flags&FileAttributes.Directory)!=0)RemoveWork(entry);
                else File.Delete(entry);
            }
            Directory.Delete(directory,false);
        }
        internal static string Generate(Project p,IList<FileGroup> selected,string destination=null,JobStatus job=null) {
            if(job==null)job=new JobStatus();
            job.Report("正在核对宏定义和布局空间");
            ToolUi.Require(selected.Count>0 && selected.All(g=>g.Ready),"请先选择可生成的宏。");
            int excluded;
            var current=Scan(p,out excluded).ToDictionary(g=>g.Name,StringComparer.OrdinalIgnoreCase);
            foreach(var g in selected) {
                job.Check();
                FileGroup now;
                ToolUi.Require(current.TryGetValue(g.Name,out now)&&now.Ready && now.Cells().SequenceEqual(g.Cells()) &&
                    now.Objects.Select(o=>o.ObjectIdentifier).SequenceEqual(g.Objects.Select(o=>o.ObjectIdentifier)),
                    "定义在预览后已变化 "+g.Name);
            }
            string output=ToolRules.NewPath(destination??PdfOutput.DirectoryFor(p.ProjectLinkFilePath),"窗口宏");
            ToolUi.Require(!Directory.Exists(output) && Path.IsPathRooted(output) &&
                selected.All(g=>Path.Combine(output,g.Name).Length<250),"输出路径已被占用或过长。");
            string stage=Path.Combine(Path.GetDirectoryName(output),".zb_"+Guid.NewGuid().ToString("N"));
            ToolUi.Require(!Directory.Exists(stage) && selected.All(g=>LibraryPaths.Under(stage,g.Name).Length<250),
                "宏暂存路径已占用或过长。");
            string pages=Path.Combine(stage,"pages");
            Directory.CreateDirectory(output);
            Directory.CreateDirectory(pages);
            var rows=new List<string[]>{Header.Concat(new[]{"生成校验","SHA256"}).ToArray()};
            int failed=0;
            try {
                var files=selected.Select(g=>current[g.Name]).ToList();
                foreach(var g in files)Directory.CreateDirectory(Path.GetDirectoryName(LibraryPaths.Under(stage,g.Name)));
                var objects=files.Where(g=>!g.FromSpace).SelectMany(g=>g.Objects).ToArray();
                job.Check();
                if(objects.Length>0)new Masterdata().GenerateMacrosFromMacroProject(objects,stage,pages,false);
                foreach(var g in files) {
                    job.Check();
                    job.Report("正在生成并核对窗口宏 "+rows.Count+" / "+files.Count+"  "+g.Name,(rows.Count-1)*100/files.Count);
                    string path=LibraryPaths.Under(stage,g.Name);
                    string status="通过",hash="";
                    try {
                        if(g.FromSpace) {
                            var sp=(InstallationSpace)g.Objects.Single();
                            ToolUi.Require(!File.Exists(path),"目标宏文件已存在 "+path);
                            using(var macro=new WindowMacro())
                                macro.Create(path,0,sp.Children,true,new MultiLangString());
                        }
                        if(!File.Exists(path))throw new InvalidDataException("未生成目标文件");
                        if(EdzArchive.Variants(path)!=g.Signature)throw new InvalidDataException("生成的表达类型或变体不完整");
                        hash=EdzArchive.Digest(path);
                        string published=LibraryPaths.Under(output,g.Name);
                        job.Check();
                        Directory.CreateDirectory(Path.GetDirectoryName(published));
                        File.Move(path,published);
                    }catch(System.OperationCanceledException){throw;}
                    catch(Exception e){status=e.Message;failed++;}
                    rows.Add(g.Cells().Concat(new[]{status,hash}).ToArray());
                }
            } finally {
                try{ToolRules.Csv(Path.Combine(output,"宏生成结果.csv"),rows);}
                finally{RemoveWork(stage);}
            }
            ToolUi.Require(failed==0,failed+" 个文件未通过核对，请检查生成结果。\r\n"+output);
            return output;
        }
        internal static string FromSelection(Project p,Placement[] items,string name,string destination=null) {
            ToolUi.Require(items.Length!=0 && items.All(q=>q.IsValid && q.Project.Equals(p) && q.Page!=null &&
                q.Page.Equals(items[0].Page) && !(q is ViewPart) && !(q is MacroBox)),
                "请选择当前工程同一页上的有效图元。宏框请使用按定义生成。");
            name=LibraryPaths.WindowName(name);
            string directory=ToolRules.NewPath(destination??PdfOutput.DirectoryFor(p.ProjectLinkFilePath),"选区宏");
            string path=LibraryPaths.Under(directory,name);
            ToolUi.Require(!Directory.Exists(directory) && path.Length<250,"输出路径已占用或过长。");
            var stage=Path.Combine(Path.GetDirectoryName(directory),".zb_"+Guid.NewGuid().ToString("N"));
            var working=LibraryPaths.Under(stage,name);
            ToolUi.Require(!Directory.Exists(stage) && working.Length<250,"宏暂存路径已占用或过长。");
            CommandHost.Checkpoint();
            Directory.CreateDirectory(Path.GetDirectoryName(working));
            try {
                using(var macro=new WindowMacro())macro.Create(working,0,items,new MultiLangString());
                CommandHost.Checkpoint();
                string types=EdzArchive.Variants(working);
                ToolUi.Require(types.Split(',').Length==1 && types.EndsWith("_0",StringComparison.Ordinal),"选区宏变体不符。");
                ToolRules.Csv(Path.Combine(stage,"宏生成结果.csv"),new[]{new[]{"宏文件","来源","图元数","类型_变体","SHA256"},
                    new[]{name,items[0].Page.Name,items.Length.ToString(),types,EdzArchive.Digest(working)}});
                CommandHost.Checkpoint();
                Directory.Move(stage,directory);
            }catch{
                RemoveWork(stage);throw;
            }
            return path;
        }
        internal static string Run(Project p,SelectionSet ss) {
            var selection=ss.Selection??new StorableObject[0];
            var items=selection.OfType<Placement>().ToArray();
            if(items.Length>0 && items.Length==selection.Length && !items.Any(q=>q is MacroBox || q is ViewPart)) {
                var choice=ToolUi.Choice(Title,"从当前选区生成","把同页选中的 "+items.Length+" 个图元生成一个窗口宏。",
                    "按定义或布局空间生成","查看当前工程全部可用的宏定义及非空布局空间。",
                    "生成到工程输出目录。不会覆盖正式库、修改宏定义或插入新实例。");
                if(choice==DialogResult.Yes) {
                    var args=ToolUi.Options(ToolUi.Caption(p.ProjectName,Title),"仅将当前选中的 "+items.Length+
                        " 个图元生成到新目录。可输入带子目录的相对文件名，使用变体 A。",
                        new ToolUi.Input("窗口宏文件名",ToolRules.FileName(p.ProjectName)+"_选区.ema"));
                    if(args==null)return null;
                    return "选区宏已生成并核对。\r\n"+CommandHost.Run(Title,job=>{
                        job.Report("正在生成选区宏");
                        return FromSelection(p,items,args[0]);
                    });
                }
                if(choice!=DialogResult.No)return null;
            }
            int skip=0;
            var data=CommandHost.Read(Title,()=>Scan(p,out skip));
            if(data.Count==0)return "请选择同一页的图元，或准备非空布局空间、用途为定义且使用相对 .ema 路径的宏框。已跳过 "+skip+" 项。";
            var ids=ToolUi.Preview(p,Title,"可生成 "+data.Count(g=>g.Ready)+" 个文件，另跳过 "+skip+
                " 个空对象、非定义宏框或无效路径。同文件各变体一起生成。\r\n"+
                "未指定宏名的布局空间按整个空间生成 3D 宏。输出到 doc\\output 新目录，不覆盖库文件。",Header,
                data.Select(g=>g.Cells()).ToList(),i=>data[i].Ready,"生成选中宏",false);
            if(ids.Length==0)return null;
            string dir=CommandHost.Run(Title,job=>Generate(p,ids.Select(i=>data[i]).ToArray(),job:job));
            return "已核对 "+ids.Length+" 个窗口宏的表达类型和变体。请在入库前复核实际图形。\r\n"+dir;
        }
    }
    public sealed class MacroExportAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=MacroExport.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(MacroExport.Title,MacroExport.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
