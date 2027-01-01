using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed partial class RouteDialog {
        static readonly string[] PointFilters={"全部点位","连接点","设备外框","已有路径端点","手动坐标","已勾选","有冲突"};
        static readonly string[] LinkFilters={"全部连接","未布线","已布线","已勾选","有冲突"};
        // Detached rows keep checks and per-point overrides when filtered.
        readonly List<DataGridViewRow> pointRows=new List<DataGridViewRow>(),linkRows=new List<DataGridViewRow>();
        readonly Dictionary<RouteLink,string> linkText=new Dictionary<RouteLink,string>();
        bool pointsReady,scopedPoints;
        long device;
        int pointFilter;
        RouteLink CurrentLink {get{return !byConnection || links.CurrentRow==null?null:links.CurrentRow.Tag as RouteLink;}}
        Port CurrentPort {get{return byConnection || ports.CurrentRow==null?null:ports.CurrentRow.Tag as Port;}}
        static bool Checked(DataGridViewRow r){return Object.Equals(r.Cells[0].Value,true);}
        static bool IsManual(Port p){return p.Key.StartsWith("M/",StringComparison.Ordinal);}
        static int SortNumber(RouteLink l){int n;return Int32.TryParse(l.Number,out n)?n:Int32.MaxValue;}
        void Prepare(DataGridView grid,string name,int[] weights,int[] widths) {
            grid.Name=name;grid.MultiSelect=false;
            foreach(DataGridViewColumn col in grid.Columns) {
                col.ReadOnly=true;col.MinimumWidth=widths[col.Index];col.FillWeight=weights[col.Index];
            }
            grid.Columns.Insert(0,new DataGridViewCheckBoxColumn{HeaderText="",Width=29,
                AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});
            grid.CurrentCellDirtyStateChanged+=(s,e)=>{
                if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged+=(s,e)=>{if(e.ColumnIndex==0 && !changing)Schedule();};
            grid.CurrentCellChanged+=(s,e)=>{
                if(changing || Plan==null || byConnection!=(grid==links))return;
                if(byConnection && !batch.Checked)Rebuild();
                else UpdateView();
            };
            grid.CellDoubleClick+=(s,e)=>{
                if(e.RowIndex<0 || e.ColumnIndex==0)return;
                if(!byConnection || batch.Checked) {
                    var box=grid.Rows[e.RowIndex].Cells[0];box.Value=!Checked(grid.Rows[e.RowIndex]);Rebuild();
                }else view.Locate();
            };
        }
        void EnsurePoints(){
            if(pointsReady)return;
            // A picked device may have dozens of distinct terminals.
            // Do not silently select every pin on a board in manual mode.
            var unambiguous=new HashSet<long>(scene.Ports.Where(p=>!p.Partner && p.Owner!=null)
                .GroupBy(p=>p.Owner.Id).Where(g=>g.Count()==1).Select(g=>g.Key));
            var picked=new HashSet<Port>(scene.Links.Where(l=>l.Picked).SelectMany(l=>new[]{l.From,l.To}));
            foreach(var p in scene.Ports.OrderBy(a=>a.Name,StringComparer.Ordinal).ThenBy(a=>a.PointName,StringComparer.Ordinal))
                AddRow(p,scopedPoints && !p.Partner && (p.Owner==null ||
                    (p.Original.Valid && (unambiguous.Contains(p.Owner.Id) || picked.Contains(p)))));
            pointsReady=true;
        }
        void SetupSelection(bool scoped) {
            Prepare(ports,"Points",new[]{92,64,46,146},new[]{70,54,49,108});
            Prepare(links,"Connections",new[]{51,153,153,58},new[]{44,93,93,53});
            scopedPoints=scoped;
            if(!scoped && scene.Ports.Any(p=>p.Owner!=null && p.Original.Valid))pointFilter=1;
            foreach(var l in scene.Links.OrderByDescending(l=>l.Picked).ThenBy(l=>l.Routed).ThenBy(SortNumber).ThenBy(l=>l.Number)) {
                var row=(DataGridViewRow)links.RowTemplate.Clone();
                row.CreateCells(links,l.Picked,l.Number,l.From.Terminal,l.To.Terminal,l.Routed?"已布线":"未布线");
                row.Tag=l;linkRows.Add(row);
            }
            batch.Checked=scene.Links.Count(l=>l.Picked)>1;
            batch.CheckedChanged+=(s,e)=>{
                if(changing)return;
                changing=true;
                if(!batch.Checked && filter.SelectedIndex==3)filter.SelectedIndex=0;
                if(links.CurrentCell!=null && links.CurrentCell.ColumnIndex==0)links.CurrentCell=links.CurrentRow.Cells[1];
                links.Columns[0].Visible=batch.Checked;
                changing=false;FilterRows();Rebuild();
            };
            search.TextChanged+=(s,e)=>{if(!changing){device=0;Refilter();}};
            filter.SelectedIndexChanged+=(s,e)=>{if(!changing)Refilter();};
            view.Picked+=Pick;
            view.DevicePicked+=PickDevice;
        }
        void Switch(bool useLinks) {
            if(useLinks && scene.Links.Count==0)return;
            if(!useLinks)EnsurePoints();
            if(!byConnection && filter.SelectedIndex>=0)pointFilter=filter.SelectedIndex;
            changing=true;
            try {
                byConnection=useLinks;device=0;
                Selected(byLink,byPin,useLinks);
                batch.Visible=links.Visible=linkButtons.Visible=useLinks;
                ports.Visible=pinButtons.Visible=!useLinks;
                links.Columns[0].Visible=batch.Checked;
                filter.Items.Clear();filter.Items.AddRange(useLinks?LinkFilters:PointFilters);
                filter.SelectedIndex=useLinks?0:pointFilter;
                search.Clear();
                showPins.Checked=!useLinks;
            }finally{changing=false;}
            FilterRows();Rebuild();
        }
        void ToManual() {
            var link=CurrentLink;
            if(link==null)return;
            EnsurePoints();
            foreach(var r in pointRows)r.Cells[0].Value=link.Has((Port)r.Tag);
            pointFilter=1;Switch(false);
            var first=pointRows.First(r=>r.Tag==link.From);
            if(first.DataGridView!=null)ports.CurrentCell=first.Cells[1];
        }
        RouteLink[] SelectedLinks() {
            if(!byConnection)return new RouteLink[0];
            if(batch.Checked)return linkRows.Where(Checked).Select(r=>(RouteLink)r.Tag).ToArray();
            return CurrentLink==null?new RouteLink[0]:new[]{CurrentLink};
        }
        void AddRow(Port port,bool check) {
            var row=(DataGridViewRow)ports.RowTemplate.Clone();
            row.CreateCells(ports,check,port.Name,port.PointName,port.Original.ToString(),port.Point.ToString());
            row.Tag=port;pointRows.Add(row);
        }
        void AddPoint() {
            var input=ToolUi.Options("添加坐标点","输入布局空间中的绝对坐标（mm）。主干会连接此点，可用于打扎带的位置或需要经过的固定点。\r\n此操作只在预览中加点，不新增设备。",
                new ToolUi.Input("X"),new ToolUi.Input("Y"),new ToolUi.Input("Z"));
            if(input==null)return;
            try {
                var p=new XYZ(Read(input[0],"X"),Read(input[1],"Y"),Read(input[2],"Z"));
                if(pointRows.Any(r=>IsManual((Port)r.Tag) && ((Port)r.Tag).Point.Equals(p)))
                    throw new ArgumentException("已添加该坐标。");
                ClearFilter();
                manual++;AddRow(new Port{Key="M/"+manual,Name="固定点 "+manual,Point=p,Pin="坐标"},true);
                Rebuild();ports.CurrentCell=pointRows.Last().Cells[1];
            }catch(ArgumentException e){ToolUi.Notice(e.Message,"添加坐标点",this,true);}
        }
        void SelectRows(bool check) {
            changing=true;
            try {
                if(byConnection && !batch.Checked) {
                    batch.Checked=true;links.Columns[0].Visible=true;
                    foreach(var row in linkRows)row.Cells[0].Value=false;
                }
                foreach(var row in byConnection?linkRows:pointRows)if(!check || row.DataGridView!=null)row.Cells[0].Value=check;
            }finally{changing=false;}
            Rebuild();
        }
        void Override(int index,int value) {
            var p=active[index];
            if(changing || showingPoint || p==null || p.Owner==null || value<0)return;
            if(value==0)overrides.Remove(p.Key);
            else overrides[p.Key]=Directions[value];
            Rebuild();
        }
        string Axis(Port p) {
            var d=Options==null?p.Original:Options.Vector(p);
            return d+(overrides.ContainsKey(p.Key)?"*":"");
        }
        static void SetCell(DataGridViewCell cell,string value,string hint){
            if(!Object.Equals(cell.Value,value))cell.Value=value;
            if(cell.ToolTipText!=hint)cell.ToolTipText=hint;
        }
        void UpdateRows() {
            foreach(var row in byConnection?linkRows:pointRows) {
                string issue=null,state;
                if(byConnection) {
                    var l=(RouteLink)row.Tag;
                    RoutePlan result;
                    if(Plan.Paths.TryGetValue(l.Key,out result))issue=result.Error??result.Issues.Values.FirstOrDefault();
                    string from=Axis(l.From),to=Axis(l.To);
                    SetCell(row.Cells[2],l.From.Terminal+"   "+from,l.From.Label+"    "+from);
                    SetCell(row.Cells[3],l.To.Terminal+"   "+to,l.To.Label+"    "+to);
                    state=issue!=null?"冲突":l.Routed?"已布线":"未布线";
                }else {
                    var p=(Port)row.Tag;
                    SetCell(row.Cells[3],Axis(p),"连接点方向 "+p.Original+"    布线方向 "+Hint(p));
                    state=Plan.Issues.TryGetValue(p.Key,out issue)?issue:p.Point.ToString();
                }
                SetCell(row.Cells[4],state,issue??state);
                Color ink=issue==null?PluginTheme.Ink:PluginTheme.Warning;
                if(row.DefaultCellStyle.ForeColor!=ink)row.DefaultCellStyle.ForeColor=ink;
            }
        }
        static string Hint(Port p){return p.Preferred==0?"自动":Port.AxisName(p.Preferred);}
        string Describe(Port p) {
            if(p==null)return "";
            string issue;XYZ outlet;
            if(Plan.Issues.TryGetValue(p.Key,out issue))return p.Terminal+"    "+issue;
            var text=p.Terminal+"    ("+p.Point+") mm";
            if(Plan.Outlets.TryGetValue(p.Key,out outlet) && !outlet.Equals(p.Point)) {
                double sum=0;
                for(int k=0;k<3;k++)sum+=Math.Pow(p.Point[k]-outlet[k],2);
                text+="    直出 "+XYZ.Number(Math.Sqrt(sum))+" mm";
            }
            return text;
        }
        void UpdateView() {
            var l=CurrentLink;var point=CurrentPort;
            remove.Enabled=point!=null && IsManual(point);
            active[0]=l==null?point:l.From;
            active[1]=l!=null?l.To:Chosen.Count==2 && Chosen.Contains(point)?Chosen.FirstOrDefault(p=>p!=point):null;
            showingPoint=true;
            for(int i=0;i<2;i++) {
                var p=active[i];
                var combo=i==0?individual:targetDirection;
                combo.Enabled=p!=null && p.Owner!=null;
                int v;
                combo.SelectedIndex=p!=null && overrides.TryGetValue(p.Key,out v)?Array.IndexOf(Directions,v):0;
                names[i].Text=p==null?"":(l!=null?(i==0?"源    ":"目标  "):i==0?"当前  ":"另端  ")+p.Terminal;
                exits[i].Text=p==null?"":p.Original.ToString();
                hints[i].Text=p==null || p.Owner==null?"":Hint(p);
                tips.SetToolTip(names[i],p==null?"":p.Label+"  "+p.Point);
                tips.SetToolTip(exits[i],p==null?"":"部件连接点的实际出线方向 "+p.Original);
                tips.SetToolTip(hints[i],p==null?"":"离开接线口后，部件定义的优先布线方向 "+Hint(p));
            }
            showingPoint=false;
            showTrace.Enabled=l!=null && l.Trace.Length>=2;
            detail.Text=Describe(active[0])+"\r\n"+Describe(active[1]);
            tips.SetToolTip(detail,detail.Text);
            var targets=byConnection?linkRows.Where(r=>r.DataGridView!=null).Select(r=>(RouteLink)r.Tag)
                .SelectMany(w=>new[]{w.From,w.To}).Distinct().ToArray():
                pointRows.Where(r=>r.DataGridView!=null).Select(r=>(Port)r.Tag).ToArray();
            view.Preview(Chosen,Plan,Options,l,point,targets);
        }
        bool Match(DataGridViewRow row,string query) {
            string text;
            if(byConnection) {
                var l=(RouteLink)row.Tag;
                if(device!=0)return l.Touches(device);
                switch(filter.SelectedIndex) {
                    case 1:if(l.Routed)return false;break;
                    case 2:if(!l.Routed)return false;break;
                    case 3:if(!Checked(row))return false;break;
                    case 4:if(!Object.Equals(row.Cells[4].Value,"冲突"))return false;break;
                }
                if(query.Length==0)return true;
                if(!linkText.TryGetValue(l,out text))
                    linkText[l]=text=l.Number+" "+l.From.Label+" "+l.To.Label+" "+l.From.Original+" "+l.To.Original;
            }else {
                var p=(Port)row.Tag;
                if(device!=0)return p.Owner!=null && p.Owner.Id==device;
                switch(filter.SelectedIndex) {
                    case 1:if(p.Owner==null || p.Key.StartsWith("F",StringComparison.Ordinal))return false;break;
                    case 2:if(!p.Key.StartsWith("F",StringComparison.Ordinal))return false;break;
                    case 3:if(!p.Key.StartsWith("S",StringComparison.Ordinal))return false;break;
                    case 4:if(!IsManual(p))return false;break;
                    case 5:if(!Checked(row))return false;break;
                    case 6:if(Plan==null || !Plan.Issues.ContainsKey(p.Key))return false;break;
                }
                if(query.Length==0)return true;
                text=p.Label+" "+row.Cells[3].Value+" "+p.Point;
            }
            return text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        }
        void FilterRows() {
            string query=search.Text.Trim();
            var visible=new List<DataGridViewRow>();
            int checkedCount=0,hidden=0;
            var grid=byConnection?links:ports;
            var rows=byConnection?linkRows:pointRows;
            changing=true;
            try {
                var current=grid.CurrentRow;
                foreach(var r in rows) {
                    bool check=Checked(r);
                    if(check)checkedCount++;
                    if(Match(r,query))visible.Add(r);else if(check)hidden++;
                }
                if(visible.Count!=grid.Rows.Count || visible.Any(r=>r.DataGridView==null)) {
                    grid.Rows.Clear();
                    if(visible.Count!=0)grid.Rows.AddRange(visible.ToArray());
                }
                if(visible.Count!=0 && (current==null || current.DataGridView==null || grid.CurrentRow!=current))
                    grid.CurrentCell=current!=null && current.DataGridView!=null?current.Cells[1]:visible[0].Cells[1];
            }finally{changing=false;}
            stats.Text="可见 "+visible.Count+" / "+rows.Count+(byConnection && !batch.Checked?"    单击行预览":
                "    已勾选 "+checkedCount+(hidden==0?"":"（隐藏 "+hidden+"）"));
            tips.SetToolTip(stats,stats.Text+(byConnection?"":"    单击行定位，勾选或双击行选点。")+
                (hidden!=0?"    隐藏的勾选项仍参与本次生成。":""));
        }
        void Refilter() {
            var prior=CurrentLink;
            FilterRows();
            if(Plan==null)return;
            if(byConnection && !batch.Checked && prior!=CurrentLink)Rebuild();else UpdateView();
        }
        void ClearFilter() {
            changing=true;device=0;search.Clear();filter.SelectedIndex=0;changing=false;Refilter();
        }
        void Pick(Port p) {
            if(byConnection) {
                var rows=linkRows.Where(r=>r.DataGridView!=null && ((RouteLink)r.Tag).Has(p)).ToArray();
                if(rows.Length==0)return;
                var next=rows[(Array.IndexOf(rows,links.CurrentRow)+1)%rows.Length];
                links.CurrentCell=next.Cells[1];
                if(batch.Checked){next.Cells[0].Value=!Checked(next);Rebuild();}
            }else {
                var row=pointRows.FirstOrDefault(r=>r.Tag==p && r.DataGridView!=null);
                if(row==null)return;
                ports.CurrentCell=row.Cells[1];row.Cells[0].Value=!Checked(row);Rebuild();
            }
        }
        void PickDevice(long id) {
            if(id==device){ClearFilter();return;}
            var p=scene.Ports.FirstOrDefault(q=>q.Owner!=null && q.Owner.Id==id);
            if(p==null)return;
            if(byConnection && !scene.Links.Any(l=>l.Touches(id)))Switch(false);
            changing=true;device=id;search.Text=p.ShortName;filter.SelectedIndex=0;changing=false;Refilter();
        }
    }
}
