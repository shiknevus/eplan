using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.Graphics;
using Eplan.EplApi.DataModel.E3D;

namespace ZBPlugins {
    // An editor can be on a schematic or closed while the project still contains layout pages.
    // Never silently redirect a write to another page, even if there is only one candidate.
    internal static class Layout {
        // Use the native type index only to prune pages. Reading the surviving
        // pages in project order preserves page filters, nesting and draw order.
        internal static Page[] PagesWith<T>(Project project,Page[] pages,Action check=null) where T:Placement {
            if(pages.Length<2)return pages;
            if(check==null)check=CommandHost.Checkpoint;
            check();
            var ids=new HashSet<long>();
            try{
                foreach(var item in new DMObjectsFinder(project).GetAll<T>(true)){
                    check();
                    var placement=item as T;
                    if(placement==null || !placement.IsValid)return pages;
                    var page=placement.Page;
                    if(page==null || !page.IsValid)return pages;
                    ids.Add(page.ObjectIdentifier);
                }
            }catch(Eplan.EplApi.Base.BaseException){return pages;}
            catch(InvalidOperationException){return pages;}
            check();
            return pages.Where(p=>ids.Contains(p.ObjectIdentifier)).ToArray();
        }
        internal static Function3D Source(ViewPart part) {
            // Imported views can outlive the installation space they were projected from.
            try {var source=part.Source as Function3D;return source!=null && source.IsValid?source:null;}
            catch(InvalidHandleException){return null;}
        }
        internal static bool HasViews(Page page) {
            return page!=null && page.AllFirstLevelPlacements.OfType<ViewPlacement>().Any();
        }
        // The navigator includes a Page in Selection. It derives from Placement,
        // but does not represent a selected graphical item on that page.
        internal static Page ForCheck(Project project,Page edited,ref StorableObject[] selection) {
            var pages=selection.OfType<Page>().ToArray();
            if(pages.Length==0)return edited;
            selection=selection.Where(x=>!(x is Page)).ToArray();
            if(selection.Any(x=>x is Placement))return edited;
            return pages.Length==1 && pages[0].IsValid && project.Equals(pages[0].Project)?pages[0]:null;
        }
        internal static Page Choose(Project project, Page active, string operation) {
            if(active!=null && active.Project.Equals(project) && HasViews(active))return active;
            var pages=CommandHost.Read("正在查找模型视图页",()=>PagesWith<ViewPlacement>(project,project.Pages).Select(p=>{
                CommandHost.Checkpoint();
                var views=p.AllFirstLevelPlacements.OfType<ViewPlacement>().ToArray();
                return new {Page=p,Name=p.Name,Views=views.Length,Stale=views.Count(v=>!v.IsUpToDate)};
            }).Where(x=>x.Views!=0).OrderBy(x=>x.Name).ToArray());
            ToolUi.Require(pages.Length!=0,"当前工程没有包含模型视图的页面。");
            using(var dlg=ToolUi.Dialog(ToolUi.Caption(project.ProjectName,operation,"选择模型视图页"),820,500)) {
                var table=ToolUi.Table(new[]{"完整页名","模型视图","过期视图"},false);
                table.Columns[0].FillWeight=300;
                table.MultiSelect=false;
                ToolUi.AddRows(table,pages.Select(item=>ToolUi.Row(table,item.Page,item.Name,item.Views,item.Stale)));
                var btn=ToolUi.Btn(operation);btn.DialogResult=DialogResult.OK;
                var close=ToolUi.Btn("取消");close.DialogResult=DialogResult.Cancel;
                var bar=ToolUi.Buttons();bar.Controls.Add(close);bar.Controls.Add(btn);
                Navigation.OnActivate(table,row=>dlg.DialogResult=DialogResult.OK);
                dlg.Controls.Add(table);dlg.Controls.Add(bar);dlg.CancelButton=close;dlg.AcceptButton=btn;
                if(dlg.ShowDialog()!=DialogResult.OK || table.CurrentRow==null)return null;
                return pages[table.CurrentRow.Index].Page;
            }
        }
    }
}
