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
using Eplan.EplApi.MasterData;

namespace ZBPlugins {
    internal static class PackageExport {
        internal const string Id="ZBBatchEdz", Title="批量导出 EDZ";
        internal static string MacroFolder {get{return PathMap.SubstitutePath("$(MD_MACROS)");}}
        internal static string ImageFolder {get{return PathMap.SubstitutePath("$(MD_IMG)");}}
        internal sealed class Row {
            internal string Part,Variant,Order,Two,Three,Picture,FileName,Issue="",Note="";
            internal EdzArchive.Recipe Recipe;
            internal bool Ready {get{return Issue=="";}}
            internal string[] Cells() {
                return new[]{Part,Variant,Order,Two,Three,Picture,FileName,Ready?(Note==""?"可导出":Note):Issue};
            }
        }
        internal static string[] Header={"部件编号","变型","订货号","2D 宏","3D 宏","图片","文件名","状态"};
        internal static MDPartsDatabase Database() {
            var api=new MDPartsManagement();
            var db=api.SelectedPartsDatabase;
            ToolUi.Require(db!=null,"请在部件管理中选择已有的部件库。");
            return db;
        }
        static string NativeLink(string value,string root) {
            if(String.IsNullOrWhiteSpace(value))return "";
            string absolute=PathMap.SubstitutePath(value);
            if(!Path.IsPathRooted(absolute))absolute=LibraryPaths.Under(root,absolute);
            if(!Path.IsPathRooted(absolute)||!File.Exists(absolute)||new FileInfo(absolute).Length==0)
                throw new FileNotFoundException("资源路径无法解析 "+value);
            return Path.GetFullPath(absolute);
        }
        static Row SystemRow(Article article,MDPartsDatabase db) {
            var r=new Row{Part=article.PartNr,Variant=article.VariantNr,Order=ToolUi.Value(()=>article.Properties[22003]),
                Two="",Three="",Picture="",FileName=""};
            try {
                var m=db.GetPart(r.Part,r.Variant);
                if(m==null || m.PartNr!=r.Part || m.Variant!=r.Variant){
                    r.Issue="系统库中无此部件或变型";return r;
                }
                string order=ToolUi.Value(()=>m.Properties[22003]);
                if(r.Order!=""&&order!=r.Order){r.Issue="订货号不同，系统库为 "+order;return r;}
                r.Order=order;
                r.FileName=ToolRules.FileName((order.Length==0||order==r.Part?"":order+"-")+r.Part+"_V"+r.Variant)+".edz";
                if(r.FileName.StartsWith("-") || r.FileName.StartsWith("@"))r.FileName="_"+r.FileName;
                EdzArchive.SafeLeaf(r.FileName);
                r.Two=ToolUi.Value(()=>m.Properties[22145]);r.Three=ToolUi.Value(()=>m.Properties[22010]);
                r.Picture=ToolUi.Value(()=>m.Properties[22045]);
                string pattern=ToolUi.Value(()=>m.Properties[22941]);
                if(pattern!="" && !db.ExistsConnectionPointInfo(pattern)) {
                    r.Issue="部件库缺少连接点图样 "+pattern;return r;
                }
                string two=NativeLink(r.Two,MacroFolder),three=NativeLink(r.Three,MacroFolder);
                NativeLink(r.Picture,ImageFolder);
                foreach(int key in new[]{22145,22010}){
                    string from=ToolUi.Value(()=>article.Properties[key]);
                    string to=key==22145?two:three;
                    if(from.Length==0)continue;
                    if(to==""||!String.Equals(NativeLink(from,MacroFolder),to,StringComparison.OrdinalIgnoreCase)) {
                        r.Issue="工程和部件库宏路径不一致，请核对工程引用或选择源包重打包";return r;
                    }
                }
                if(two==""||three=="")r.Note=two==""&&three==""?"库中未配置宏，仅部件数据":two==""?"库中仅配置 3D 宏":"库中仅配置 2D 宏";
            }catch(Exception ex){r.Issue=ex.Message;}
            return r;
        }
        static Row SourceRow(string file,string macros,string pictures,EdzArchive.Recipe expected,
                             IDictionary<string,System.Xml.Linq.XElement> patterns) {
            var row=new Row{FileName=Path.GetFileName(file)};
            try {
                var recipe=EdzArchive.InspectSource(file,macros,pictures,expected,patterns);
                row.Recipe=recipe;row.Part=recipe.Part;row.Variant=recipe.Variant;row.Order=recipe.Order;
                row.Two=recipe.Two;row.Three=recipe.Three;row.Picture=recipe.Picture;
                row.Note=recipe.PatternName!=""?"补入匹配的连接点图样":recipe.Changes.Count==0?"仅部件数据":"可重打包";
            }catch(System.OperationCanceledException){throw;}
            catch(Exception ex){row.Issue=ex.Message;}
            return row;
        }
        internal static List<Row> Plan(Project p,string[] options,Func<int,int,bool> next=null) {
            ToolUi.Require(EdzArchive.Executable!=null,"请安装 7-Zip 或设置 ZBPLUGINS_7ZIP，导出的 EDZ 需通过归档校验。");
            var all=new List<Row>();
            if(options!=null) {
                string folder=LibraryPaths.Root(options[0]);
                var patterns=EdzArchive.Patterns(options[4]);
                var sources=String.IsNullOrWhiteSpace(options[3])?
                    Directory.EnumerateFiles(folder,"*.edz").Where(f=>f.EndsWith(".edz",StringComparison.OrdinalIgnoreCase))
                        .ToDictionary(f=>f,f=>(EdzArchive.Recipe)null):
                    EdzArchive.Catalog(options[3]).ToDictionary(r=>LibraryPaths.Under(folder,r.FileName));
                foreach(var item in sources) {
                    if(next!=null && !next(all.Count,sources.Count))return null;
                    all.Add(SourceRow(item.Key,options[1],options[2],item.Value,patterns));
                }
            } else {
                var db=Database();
                var articles=p.Articles;
                foreach(var a in articles) {
                    if(next!=null && !next(all.Count,articles.Length))return null;
                    all.Add(SystemRow(a,db));
                }
            }
            foreach(var duplicate in all.Where(r=>r.Ready).GroupBy(r=>r.FileName,StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()>1).ToArray())
                foreach(var r in duplicate)r.Issue="输出文件名冲突";
            return all.OrderByDescending(r=>r.Ready).ThenBy(r=>r.FileName).ThenBy(r=>r.Part).ToList();
        }
        internal sealed class Result {
            internal int Ok,Failed,Canceled;
            internal string Directory,Manifest;
            internal string Message() {
                return "已通过校验 "+Ok+" 个　失败 "+Failed+" 个　已取消 "+Canceled+" 个。\r\n"+
                    "文件和结果清单保存在\r\n"+Directory;
            }
        }
        internal static Result Export(Project p,IList<Row> selected,Func<int,string,bool> next,JobStatus job=null) {
            ToolUi.Require(selected.Count>0 && selected.All(r=>r.Ready),"没有可导出的部件。");
            bool repack=selected[0].Recipe!=null;
            ToolUi.Require(selected.All(r=>(r.Recipe!=null)==repack),"不能混合两个来源。");
            var result=new Result();
            string directory=ToolRules.NewPath(PdfOutput.DirectoryFor(p.ProjectLinkFilePath),repack?"重打包EDZ":"工程EDZ");
            ToolUi.Require(!Directory.Exists(directory),"目标目录已存在。");
            Directory.CreateDirectory(directory);
            result.Directory=directory;result.Manifest=Path.Combine(directory,"导出结果.csv");
            var db=repack?null:Database();
            var projectParts=repack?null:p.Articles.ToDictionary(a=>ToolRules.LabelKey(a.PartNr,a.VariantNr));
            var rows=new List<string[]> {Header.Concat(new[]{"结果","SHA256"}).ToArray()};
            try {
                for(int i=0;i<selected.Count;i++) {
                    var row=selected[i];
                    if(!next(i,row.Part)){
                        result.Canceled=selected.Count-i;
                        rows.AddRange(selected.Skip(i).Select(r=>r.Cells().Concat(new[]{"取消",""}).ToArray()));
                        break;
                    }
                    string status,hash="";
                    string temp=Path.Combine(directory,Guid.NewGuid().ToString("N")+".edz");
                    try {
                        string name=EdzArchive.SafeLeaf(row.FileName);
                        string dest=Path.Combine(directory,name);
                        ToolUi.Require(dest.Length<250,"文件名过长 "+name);
                        if(repack) {
                            EdzArchive.Rebuild(row.Recipe,temp);
                        } else {
                            var article=projectParts[ToolRules.LabelKey(row.Part,row.Variant)];
                            var now=SystemRow(article,db);
                            ToolUi.Require(now.Ready && now.Cells().SequenceEqual(row.Cells()),"部件信息在预览后发生变化。");
                            var mp=db.GetPart(row.Part,row.Variant);
                            ToolUi.Require(db.ExportParts(temp,MDPartsDatabase.DataFormat.EDZ,new[]{mp}),"EPLAN 导出失败。");
                            if(job!=null)job.Check();
                            EdzArchive.Check(temp,row.Part,row.Variant,true);
                        }
                        hash=EdzArchive.Digest(temp);
                        if(job!=null)job.Check();
                        File.Move(temp,dest);
                        status="通过";result.Ok++;
                    }catch(System.OperationCanceledException) {
                        result.Canceled=selected.Count-i;
                        rows.AddRange(selected.Skip(i).Select(r=>r.Cells().Concat(new[]{"取消",""}).ToArray()));
                        break;
                    }catch(Exception ex) {
                        result.Failed++;status="失败　"+ex.Message;
                        Module.Log("EDZ "+row.Part+" "+ex.Message);
                    }finally{
                        try{if(File.Exists(temp))File.Delete(temp);}catch(Exception cleanup){Module.Log("EDZ 暂存文件未清理 "+temp+" "+cleanup.Message);}
                    }
                    rows.Add(row.Cells().Concat(new[]{status,hash}).ToArray());
                }
            }finally{ToolRules.Csv(result.Manifest,rows);}
            return result;
        }

        internal static string Run(Project p,SelectionSet ss) {
            var choice=ToolUi.Choice(Title,"按当前工程部件导出",
                "按部件编号、变型和订货号在所选部件库中查找。由 EPLAN 导出，路径冲突及缺件会列出。",
                "按源包目录重新打包",
                "读取所选文件夹的 EDZ 清单，按包内相对路径查找宏和图片。可选版本清单和连接点 XML。",
                "两种模式均写入当前工程的 doc\\output 新目录，既有 EDZ、宏和部件库保持原状。");
            if(choice!=DialogResult.Yes && choice!=DialogResult.No)return null;
            bool repack=choice==DialogResult.No;
            string[] options=null;
            if(repack) {
                options=ToolUi.Options(ToolUi.Caption(p.ProjectName,"EDZ 源包"),
                    "默认读取所选目录第一层的全部 EDZ。若指定 TSV，仅处理清单列出的文件并核对 SHA-256。\r\n"+
                    "宏和图片的根目录要包含清单中的相对子目录。补充 XML 只用于包内缺失且名称一致的连接点图样。",
                    new ToolUi.Input("EDZ 源包目录",PdfOutput.DirectoryFor(p.ProjectLinkFilePath),"folder"),
                    new ToolUi.Input("宏根目录",MacroFolder,"folder"),new ToolUi.Input("图片根目录",ImageFolder,"folder"),
                    new ToolUi.Input("版本清单（可选）","","EDZ 清单 (*.tsv)|*.tsv"),
                    new ToolUi.Input("连接点图样（可选）","","连接点图样 (*.xml)|*.xml"));
                if(options==null)return null;
            }
            var data=CommandHost.Run("核对部件和资源",job=>EdzArchive.WithCancellation(()=>job.Stopping,()=>{
                var plan=Plan(p,options,(i,n)=>{
                    job.Report("核对部件和资源　"+(i+1)+" / "+n,i*100/n);
                    return !job.Stopping;
                });
                job.Check();
                return plan;
            }));
            if(data==null)return null;
            if(data.Count==0)return repack?"所选目录没有 EDZ 文件。":"工程中没有可核对的部件。";
            int count=data.Count(r=>r.Ready);
            string intro=(repack?"源包重打包":"当前工程与系统部件库")+"　可导出 "+count+" 个　跳过 "+(data.Count-count)+
                " 个。请核对变型和资源，勾选后确认。\r\n"+
                (repack?"按文件处理，保留关联部件及其他变型。源包位置  "+options[0]:"未配置宏的库部件会按原有资源导出。只导出核对一致的部件。");
            var indices=ToolUi.Preview(p,Title,intro,Header,data.Select(r=>r.Cells()).ToList(),i=>data[i].Ready,"导出所选 EDZ",false);
            if(indices.Length==0)return null;
            var result=CommandHost.Run(Title,job=>EdzArchive.WithCancellation(()=>job.Stopping,()=>
                Export(p,indices.Select(i=>data[i]).ToList(),(i,part)=>{
                    job.Report((i+1)+" / "+indices.Length+"  "+part,i*100/indices.Length);
                    return !job.Stopping;
                },job)));
            if(result.Canceled>0){Module.Log(Title+" "+result.Message());return null;}
            return result.Message();
        }
    }
    public sealed class PackageExportAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=PackageExport.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){
            string id="";
            if(ctx!=null)ctx.GetParameter(Edz.EdzTools.Parameter,ref id);
            if(!String.IsNullOrEmpty(id))return Edz.EdzTools.Dispatch(id);
            return ToolUi.Execute(PackageExport.Title,PackageExport.Run);
        }
        public void GetActionProperties(ref ActionProperties p){}
    }
}
