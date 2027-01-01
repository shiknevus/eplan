using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.HEServices;

namespace ZBPlugins {
    // Navigation never searches by a displayed tag or a partial page name.
    // Store the exact runtime identity and verify its container again on use.
    internal static class Navigation {
        internal static JumpTarget Point(StorableObject obj,string kind,string description="") {
            try {
                if(obj==null || !obj.IsValid)return null;
                var part=obj as Placement3D;
                var shape=obj as Placement;
                // Page itself derives from Placement but has no parent Page.
                var container=obj is Page ? obj : part!=null ? (StorableObject)part.InstallationSpace :
                    shape==null ? null : shape.Page;
                if(container==null || !container.IsValid)return null;
                var space=container as InstallationSpace;
                var location=space==null?((Page)container).Name:space.VisibleName;
                return new JumpTarget(obj.ToStringIdentifier(),container.ToStringIdentifier(),kind,location,
                    (String.IsNullOrEmpty(description)?"":description+"  ")+"#"+obj.ObjectIdentifier);
            }catch(InvalidHandleException){return null;}
        }
        internal static IEnumerable<JumpTarget> Pages(IEnumerable<Page> pages) {
            return pages.Select(p=>Point(p,"页面"));
        }
        internal static JumpTarget[] ConnectionPoints(Connection connection,string number) {
            var points=new List<JumpTarget>();
            string wire=String.IsNullOrEmpty(number)?"未编号连接":"线号 "+number;
            var route=connection as Connection3D;
            if(route!=null) {
                for(int i=0;i<2;i++) {
                    try {
                        var endpoint=i==0?route.StartObject:route.EndObject;
                        var device=endpoint as Function3D;
                        string name=device==null?"":device.Name;
                        points.Add(Point(endpoint,i==0?"三维起点":"三维终点",wire+"  "+name));
                    }catch(InvalidHandleException){}
                }
            } else {
                try {
                    foreach(var def in connection.ConnectionDefPoints)
                        points.Add(Point(def,"连接定义点",wire));
                }catch(InvalidHandleException){}
                if(!points.Any(p=>p!=null)) {
                    try {points.Add(Point(connection.StartSymbolReference,"图纸起点",wire));}catch(InvalidHandleException){}
                    try {points.Add(Point(connection.EndSymbolReference,"图纸终点",wire));}catch(InvalidHandleException){}
                }
                if(!points.Any(p=>p!=null)) {
                    try {points.Add(Point(connection.Page,"连接所在页",wire));}catch(InvalidHandleException){}
                }
            }
            return JumpTarget.Unique(points);
        }
        internal static StorableObject Resolve(Project project,JumpTarget target) {
            const string expired="定位对象已失效或已改变，请重新打开检查结果。";
            ToolUi.Require(project!=null && project.IsValid && target!=null,expired);
            var obj=StorableObject.FromStringIdentifier(target.Key);
            ToolUi.Require(obj!=null && obj.IsValid && project.Equals(obj.Project),expired);
            var point=Point(obj,target.Kind);
            ToolUi.Require(point!=null && point.Key==target.Key && point.Container==target.Container &&
                point.Location==target.Location,expired);
            return obj;
        }
        internal static void Open(Project project,JumpTarget target) {
            var obj=Resolve(project,target);
            var part=obj as Placement3D;
            if(part!=null) {
                using(var editor=new Edit3D())editor.OpenInstallationSpaceWithPlacement3D(part);
                return;
            }
            using(var editor=new Edit()) {
                var shape=obj as Placement;
                if(!(obj is Page))editor.OpenPageWithPlacement(shape);
                else {
                    var page=(Page)obj;
                    var opened=editor.OpenPageWithName(project.ProjectLinkFilePath,page.Name);
                    ToolUi.Require(page.Equals(opened),"无法打开目标页，请在页导航器中确认该页。");
                }
            }
        }

        internal static void OnActivate(DataGridView grid,Action<DataGridViewRow> activate) {
            grid.CellDoubleClick+=(s,e)=>{
                if(e.RowIndex>=0 && e.ColumnIndex>=0)activate(grid.Rows[e.RowIndex]);
            };
            grid.KeyDown+=(s,e)=>{
                if(e.KeyData!=Keys.Enter || grid.CurrentRow==null || grid.IsCurrentCellInEditMode)return;
                e.SuppressKeyPress=true;
                activate(grid.CurrentRow);
            };
        }
        // Keep the original row instances and indexes. The layout editor also
        // uses those indexes to associate draft lines with their source items.
        internal static Control Search(Form owner,DataGridView table,Button go,string label,Action<int> update) {
            var bar=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=3,RowCount=1,Height=32};
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,42));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,62));
            var search=new TextBox{Dock=DockStyle.Fill,AccessibleName=label,Margin=new Padding(1,4,3,0)};
            var clear=ToolUi.Btn("清空");
            clear.AutoSize=false;clear.MinimumSize=System.Drawing.Size.Empty;
            clear.Dock=DockStyle.Fill;clear.Margin=new Padding(2,2,4,2);
            bar.Controls.Add(ToolUi.Intro("查找",31),0,0);
            bar.Controls.Add(search,1,0);
            bar.Controls.Add(clear,2,0);
            clear.Click+=(s,e)=>{search.Clear();search.Focus();};
            search.TextChanged+=(s,e)=>{
                string term=search.Text.Trim();
                table.SuspendLayout();
                try {
                    table.CurrentCell=null;
                    table.ClearSelection();
                    DataGridViewRow first=null;
                    int count=0;
                    foreach(DataGridViewRow row in table.Rows) {
                        bool show=term.Length==0 || row.Cells.Cast<DataGridViewCell>().Any(c=>
                            Convert.ToString(c.Value).IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0);
                        row.Visible=show;
                        if(!show)continue;
                        if(first==null)first=row;
                        count++;
                    }
                    if(first!=null)table.CurrentCell=first.Cells[0];
                    go.Enabled=first!=null;
                    if(update!=null)update(count);
                }finally{table.ResumeLayout();}
            };
            var plugin=owner as PluginForm;
            if(plugin!=null)plugin.SearchField=search;
            owner.KeyPreview=true;
            owner.KeyDown+=(s,e)=>{
                if(e.KeyData==(Keys.Control|Keys.F)){e.SuppressKeyPress=true;search.Focus();search.SelectAll();}
            };
            search.KeyDown+=(s,e)=>{
                if(e.KeyData==Keys.Enter){e.SuppressKeyPress=true;go.PerformClick();}
                if(e.KeyData==Keys.Down && table.CurrentRow!=null){e.SuppressKeyPress=true;table.Focus();}
            };
            return bar;
        }
        static JumpTarget Choose(Form owner,JumpTarget[] targets) {
            if(targets.Length==1)return targets[0];
            using(var dlg=ToolUi.Dialog("选择定位对象",890,450)) {
                dlg.MinimumSize=new System.Drawing.Size(710,210);
                dlg.Height=Math.Min(640,145+targets.Length*25);
                var table=ToolUi.Table(new[]{"定位对象","所在页或布局空间","说明及对象编号"},false);
                table.Columns[1].FillWeight=185;table.Columns[2].FillWeight=240;
                table.MultiSelect=false;
                ToolUi.AddRows(table,targets.Select(point=>ToolUi.Row(table,point,point.Kind,point.Location,point.Description)));
                var go=ToolUi.Btn("定位");go.DialogResult=DialogResult.OK;
                var cancel=ToolUi.Btn("取消");cancel.DialogResult=DialogResult.Cancel;
                var bar=ToolUi.Buttons();bar.Controls.Add(cancel);bar.Controls.Add(go);
                OnActivate(table,row=>dlg.DialogResult=DialogResult.OK);
                dlg.Controls.Add(table);dlg.Controls.Add(bar);
                if(targets.Length>8)
                    dlg.Controls.Add(Search(dlg,table,go,"查找页面、设备或对象编号",null));
                dlg.CancelButton=cancel;dlg.AcceptButton=go;
                dlg.StartPosition=FormStartPosition.CenterParent;
                return dlg.ShowDialog(owner)==DialogResult.OK && table.CurrentRow!=null?(JumpTarget)table.CurrentRow.Tag:null;
            }
        }
        internal static void Go(Form owner,IEnumerable<JumpTarget> points,Action<JumpTarget> open,Func<bool> canLeave=null) {
            try {
                var targets=JumpTarget.Unique(points);
                ToolUi.Require(targets.Length>0,"此项没有可定位的图纸对象或页面。");
                var chosen=Choose(owner,targets);
                if(chosen==null || (canLeave!=null && !canLeave()))return;
                open(chosen);
                // Release the modal dialog only on success. A cancelled choice or
                // failed lookup must leave the user's selection and drafts intact.
                owner.DialogResult=DialogResult.OK;
            }catch(Exception err) {
                Module.Log("定位失败 "+err);
                ToolUi.Notice(err.Message,"定位失败",owner,true);
            }
        }
    }
}
