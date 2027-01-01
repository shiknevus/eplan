using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins.Edz {
    internal sealed class StandardDialog:EdzDialog {
        static readonly string[] Headers={"原编号","目标部件编号","订货号","型号","中文名称","分组编号","宏基名"};
        readonly DataGridView grid=EdzUi.Grid(Headers,new[]{190,191,132,155,226,104,164},false,true);
        readonly TextBox folder=EdzUi.Input(155,"ZB"),group=EdzUi.Input(95),xml=EdzUi.Input(340);
        readonly PluginCheckBox rename=EdzUi.Check("统一宏和图片路径",true);
        readonly PluginCheckBox current=EdzUi.Check("从当前库读取同名缺失图样");
        readonly List<Standard> rows;
        readonly TextBox detail=EdzUi.Details(75);
        internal Dictionary<PartRow,Standard> Edits {get;private set;}
        internal StandardDialog(IList<PartRow> selection,CommandHost host=null):base("EDZ 批量标准化",host,1280,675){
            rows=selection.Select(r=>new Standard(r)).ToList();
            grid.Columns[0].ReadOnly=true;grid.Columns[0].Frozen=true;
            grid.Columns[0].DefaultCellStyle.ForeColor=PluginTheme.Muted;
            grid.SelectionMode=DataGridViewSelectionMode.CellSelect;
            grid.EditMode=DataGridViewEditMode.EditOnKeystrokeOrF2;
            grid.CellValueNeeded+=(s,e)=>{if(e.RowIndex>=0)e.Value=Get(rows[e.RowIndex],e.ColumnIndex);};
            grid.CellValuePushed+=(s,e)=>{if(e.RowIndex>=0)Put(rows[e.RowIndex],e.ColumnIndex,Convert.ToString(e.Value).Trim());};
            grid.CurrentCellChanged+=(s,e)=>Describe();
            grid.CellEndEdit+=(s,e)=>Describe();
            grid.CellFormatting+=(s,e)=>{
                if(e.RowIndex<0 || e.ColumnIndex<1)return;
                var edit=rows[e.RowIndex];
                string next=Get(edit,e.ColumnIndex);
                string original=e.ColumnIndex<5?edit.Row.Cell(e.ColumnIndex==1?0:e.ColumnIndex==4?5:e.ColumnIndex):"";
                if(next!=original && next!="")e.CellStyle.ForeColor=PluginTheme.Accent;
            };
            var note=EdzUi.Note("编辑目标列或从 Excel 粘贴矩形区域（Ctrl+V）。订货号、型号、名称和分组留空时保留原值。宏基名默认使用订货号，缺失时使用部件编号。",36);
            var first=EdzUi.Bar(rename,EdzUi.Text("相对目录"),folder,EdzUi.Text("统一分组"),group,
                EdzUi.Button("应用到全部",()=>{grid.EndEdit();foreach(var row in rows)row.Group=group.Text.Trim();grid.Invalidate();Describe();}),
                EdzUi.Button("区分重名宏",Unique));
            var browse=EdzUi.Button("浏览…",()=>{
                string selected=EdzUi.Browse(this,"补充连接点或开孔图样","图样 XML|*.xml");
                if(selected!=null)xml.Text=selected;
            });
            var clear=EdzUi.Button("清除",xml.Clear);
            var second=EdzUi.Bar(EdzUi.Text("补充图样 XML（可选）"),xml,browse,clear,current);
            current.Enabled=host!=null && selection.Any(r=>r.Pattern!="" && !r.Has(Resources.Pattern) || r.Drill!="" && !r.Has(Resources.Drilling));
            current.CheckedChanged+=(s,e)=>xml.Enabled=browse.Enabled=clear.Enabled=!current.Checked;
            rename.CheckedChanged+=(s,e)=>{folder.Enabled=rename.Checked;Describe();};
            folder.TextChanged+=(s,e)=>Describe();
            Body.Controls.Add(grid);Body.Controls.Add(detail);Body.Controls.Add(second);Body.Controls.Add(first);Body.Controls.Add(note);
            Actions.Controls.Add(EdzUi.Button("核对并选择输出目录…",Accept,true));
            Status.Text="共 "+rows.Count+" 条    仅生成新包，源文件保留。";
            EdzUi.Rows(grid,rows.Count);
            if(rows.Count>0)grid.CurrentCell=grid[1,0];
            Describe();
        }
        static string Get(Standard r,int c){
            switch(c){
                case 0:return r.Row.Number;case 1:return r.Number;case 2:return r.Order;
                case 3:return r.Model;case 4:return r.Description;case 5:return r.Group;default:return r.Stem;
            }
        }
        static void Put(Standard r,int c,string value){
            switch(c){
                case 1:r.Number=value;break;case 2:r.Order=value;break;case 3:r.Model=value;break;
                case 4:r.Description=value;break;case 5:r.Group=value;break;case 6:r.Stem=value;break;
            }
        }
        void Describe(){
            var c=grid.CurrentCell;
            if(c==null)return;
            var r=rows[c.RowIndex];
            try{
                detail.Text="来源    "+r.Row.Source.Path+"\r\n原值    "+r.Row.Number+"    "+r.Row.Order+"    "+r.Row.Type+"    "+r.Row.Description+
                    "\r\n目标    "+ToolRules.FileName(r.Number)+".edz     "+(rename.Checked?"宏目录和基名    "+folder.Text.Trim()+"\\"+r.BaseName+"    后缀 _2D / _3D，图片按编号命名":"保留原资源路径");
            }catch(Exception e){detail.Text=e.Message;}
        }
        void Unique(){
            grid.EndEdit();
            try {
                var sets=rows.GroupBy(r=>r.BaseName,EdzPath.Names).Where(g=>g.Count()>1).ToArray();
                foreach(var set in sets)foreach(var r in set)r.Stem=ToolRules.FileName(r.Number);
                grid.Invalidate();Describe();Status.Text="已改用部件编号区分 "+sets.Length+" 组重名宏。";
            }catch(Exception e){Error(e);}
        }
        internal void Paste(int top,int left,string text){
            var lines=text.Replace("\r\n","\n").TrimEnd('\n','\r').Split('\n').Select(l=>l.Split('\t')).ToArray();
            if(top<0 || left<1 || top+lines.Length>rows.Count || lines.Any(x=>left+x.Length>Headers.Length))
                throw new InvalidDataException("请从目标列开始粘贴，检查数据行数和列数。");
            for(int i=0;i<lines.Length;i++)for(int j=0;j<lines[i].Length;j++)Put(rows[top+i],left+j,lines[i][j].Trim());
            grid.Invalidate();Describe();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==(Keys.Control|Keys.V) && grid.ContainsFocus && !grid.IsCurrentCellInEditMode && grid.CurrentCell!=null){
                try{if(Clipboard.ContainsText())Paste(grid.CurrentCell.RowIndex,grid.CurrentCell.ColumnIndex,Clipboard.GetText());}
                catch(Exception e){Error(e);}
                return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        async void Accept(){
            UiContext();
            if(!grid.EndEdit())return;
            try{
                foreach(var r in rows){r.Folder=folder.Text.Trim();r.Rename=rename.Checked;}
                Standard.Validate(rows);
                Supplement extra=null;
                string path=xml.Text.Trim();
                if(current.Checked){
                    if(!await Work("从当前库读取图样",async (ct,report)=>{
                        extra=await Host.Call(()=>ImportNative.Patterns(PackageExport.Database(),rows.Select(x=>x.Row),ct,report));
                        ct.ThrowIfCancellationRequested();
                    }))return;
                }else if(path!="")extra=new Supplement(path);
                if(extra!=null && !Confirm("已读入 "+extra.Count+" 个图样。仅补充按名称匹配的缺失图样，已有图样保持原样。请复核设备和图样版本是否匹配。继续？"))return;
                foreach(var r in rows)r.Extra=extra;
                Edits=rows.ToDictionary(r=>r.Row);DialogResult=DialogResult.OK;Close();
            }catch(Exception e){Error(e);}
        }
    }
}
