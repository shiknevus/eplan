using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;

namespace ZBPlugins {
    internal static class PageBooks {
        static string Designation(PagePropertyList properties, bool location) {
            try {
                // Main identifiers only, so +Prod.Cover and +Prod.Layout stay in one book.
                return location ? properties.DESIGNATION_LOCATION.ToString()
                                : properties.DESIGNATION_PLANT.ToString();
            } catch (EmptyPropertyException) { return ""; }
              catch (PropertyNotFoundException) { return ""; }
        }

        internal static BookKey Key(Page page) {
            var properties = page.Properties;
            return new BookKey(Designation(properties, false), Designation(properties, true));
        }
    }

    internal static class PdfExport {
        internal static string PageCaption(Page page) {
            var value=ToolUi.Value(()=>{
                var text=page.Properties.PAGE_NOMINATIOMN.ToMultiLangString();
                var label=text.GetString(Eplan.EplApi.Base.ISOCode.Language.L_zh_CN);
                if(String.IsNullOrWhiteSpace(label))label=text.GetString(Eplan.EplApi.Base.ISOCode.Language.L___);
                if(!String.IsNullOrWhiteSpace(label))return label;
                var languages=new Eplan.EplApi.Base.LanguageList();
                return text.GetLanguageList(ref languages)>0?text.GetString(languages.get_Language(0)):"";
            });
            return value.Replace('\r',' ').Replace('\n',' ');
        }

        internal static PdfPlan Prepare(Project project,Page[] pages,string folder,Page active=null,Page[] chosen=null) {
            var selected=new HashSet<long>();
            if(chosen!=null)foreach(var page in chosen)
                if(page.IsValid && project.Equals(page.Project))selected.Add(page.ObjectIdentifier);
            var sheets=pages.Select((page,i)=>{
                CommandHost.Checkpoint();
                return new PdfPage {
                    Index=i,Key=PageBooks.Key(page),Name=page.Name,
                    Description=chosen==null?"":PageCaption(page),
                    Selected=selected.Contains(page.ObjectIdentifier),Current=active!=null && page.Equals(active)
                };
            }).ToArray();
            return new PdfPlan(Path.GetFileNameWithoutExtension(project.ProjectLinkFilePath),folder,sheets);
        }

        internal static string Write(Project project,string folder,Action<string> show) {
            var pages=project.Pages;
            return ExportPlan(project,pages,Prepare(project,pages,folder),new JobStatus(),show);
        }
        internal static string ExportPlan(Project project,Page[] pages,PdfPlan plan,JobStatus job,Action<string> show=null) {
            job.Check();
            var groups=plan.Files();
            var files=new List<string>();
            int count=0;
            var color=plan.Color==PdfColor.Black?Export.DegreeOfColor.BlackAndWhite:
                plan.Color==PdfColor.Gray?Export.DegreeOfColor.GreyLevel:Export.DegreeOfColor.Color;
            using(var exporter=new Export()) {
                foreach(var group in groups) {
                    job.Check();
                    int index=files.Count;
                    string stage=String.Format("正在导出 PDF  {0} / {1}    {2}（{3} 页）",index+1,groups.Length,group.Label,group.Pages.Length);
                    job.Report(stage,index*100/groups.Length);
                    if(show!=null)show(stage);
                    try {
                        var book=new ArrayList(group.Pages.Length);
                        foreach(var sheet in group.Pages) {
                            job.Check();
                            var page=pages[sheet.Index];
                            ToolUi.Require(page.IsValid && project.Equals(page.Project) && page.Name==sheet.Name &&
                                sheet.Key.Equals(PageBooks.Key(page)),"页面或分册已变化，请重新选择。");
                            book.Add(page);
                        }
                        string name=PdfOutput.Save(plan.Folder,group.Code,plan.Time,path=>
                            new NativeProgress(stage,job,n=>job.Report(stage,(100*index+n*98/100)/groups.Length)).Run(()=>
                                exporter.PdfPages(book,"",path,color,false,"",false)),plan.Timestamp);
                        count+=book.Count;
                        files.Add(name+"　"+book.Count+" 页（"+group.Label+"）");
                        Module.Log("PDF "+group.Label+" "+book.Count+" pages "+Path.Combine(plan.Folder,name));
                    }catch(System.OperationCanceledException){throw;}
                    catch(Exception ex){
                        throw new InvalidOperationException(String.Format(
                            "导出 {0} 失败，已完成 {1}/{2} 份。\r\n{3}\r\n{4}",group.Label,files.Count,groups.Length,plan.Folder,ex.Message),ex);
                    }
                }
            }
            job.Report("PDF 已导出",100);
            return String.Format("已导出 {0} 份 PDF，共 {1} 页。\r\n{2}\r\n\r\n{3}",
                files.Count,count,plan.Folder,String.Join("\r\n",files.Take(12)))+
                (files.Count>12?"\r\n其余文件请在输出目录查看。":"");
        }

        internal static bool Execute(ActionCallingContext ctx,bool options=false) {
            string silent="";
            string title=options?Module.PdfOptionsTitle:Module.PdfTitle;
            try {
                ctx.GetParameter("SILENT",ref silent);
                var selection=new SelectionSet{LockProjectByDefault=false,LockSelectionByDefault=false};
                var project=selection.GetCurrentProject(false);
                ToolUi.Require(project!=null,"请先在页导航器中激活要导出的工程。");
                string folder=PdfOutput.DirectoryFor(project.ProjectLinkFilePath);
                if(silent=="1") {
                    ToolUi.Require(!options,"静默分册导出请使用 "+Module.Pdf+"。");
                    ctx.AddParameter("RESULT",Write(project,folder,null));
                    return true;
                }
                // Take the navigator selection before the progress dialog gains focus.
                Page[] pages=null;
                PdfPlan plan=null;
                if(options) {
                    var active=selection.CurrentlyEdited as Page;
                    var chosen=selection.GetSelectedPages()??new Page[0];
                    plan=CommandHost.Read("正在读取 PDF 页面和分册",()=>{
                        pages=project.Pages;
                        return Prepare(project,pages,folder,active,chosen);
                    });
                    using(var dlg=new PdfOptionsDialog(plan))if(dlg.ShowDialog()!=DialogResult.OK)return true;
                }
                string result=CommandHost.Run(title,job=>{
                    if(plan==null){
                        job.Report("正在读取 PDF 分册");
                        pages=project.Pages;
                        plan=Prepare(project,pages,folder);
                    }
                    return ExportPlan(project,pages,plan,job);
                });
                ToolUi.Notice(result,title);
                return true;
            }catch(System.OperationCanceledException){
                return true;
            }catch(Exception ex){
                Module.Log(ex.ToString());
                if(silent!="1")ToolUi.Notice(ex.Message,title,warning:true);
                return false;
            }
        }
    }

    public class PdfAction : IEplAction {
        public bool OnRegister(ref string name, ref int n) { name = Module.Pdf; n = 25; return true; }
        public bool Execute(ActionCallingContext ctx) { return PdfExport.Execute(ctx); }
        public void GetActionProperties(ref ActionProperties p) {}
    }
    public sealed class PdfOptionsAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=Module.PdfOptions;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return PdfExport.Execute(ctx,true);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
