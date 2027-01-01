using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins.Mounting {
    internal sealed class RailDialog:PluginForm {
        readonly RailBook book;
        readonly RailMode mode;
        readonly bool inspect;
        readonly PluginCombo category=RailView.Choice(),source=RailView.Choice(),target=RailView.Choice();
        readonly PluginCombo position=RailView.Choice("从起点找空位","从末端找空位","指定起点");
        readonly TextBox find=RailView.Field(),distance=RailView.Field("0"),gap=RailView.Field("0"),margin=RailView.Field("0");
        readonly Label count=RailView.Text(""),status=RailView.Text(""),axis=RailView.Text(""),note=RailView.Text("");
        readonly Label wireTitle=RailView.Heading(""),partTitle=RailView.Heading(""),point=RailView.Text("");
        readonly Label offset=RailView.Text("起点"),spacing=RailView.Text("间距");
        readonly PluginCheckBox plates=new PluginCheckBox{Text="端板随组",Checked=true,Dock=DockStyle.Fill};
        readonly RailStrip strip=new RailStrip();
        readonly PluginTip tips=new PluginTip();
        readonly Button apply=ToolUi.Btn("应用排布"),export=ToolUi.Btn("导出接线 CSV");
        readonly Button recommend=RailView.Small("推荐位置…");
        readonly DataGridView list=RailView.Table(new[]{"设备位号","部件编号","占宽","所在导轨"},-54,-46,68,106);
        readonly DataGridView changes,wires;
        readonly List<string> chosen=new List<string>();
        readonly CheckRange range=new CheckRange();
        readonly Dictionary<string,RailPart> parts;
        readonly Action<JobStatus> readAnchors;
        readonly Dictionary<RailPart,DataGridViewRow> partRows=new Dictionary<RailPart,DataGridViewRow>();
        readonly Dictionary<RailPart,DataGridViewRow> changeRows=new Dictionary<RailPart,DataGridViewRow>();
        readonly Dictionary<RailWire,DataGridViewRow> wireRows=new Dictionary<RailWire,DataGridViewRow>();
        readonly Dictionary<RailPart,string> searchText=new Dictionary<RailPart,string>();
        readonly RailPart[] sorted;
        static readonly string[] WireHeaders={"线号","源连接点","目标连接点","现有线长","状态"};
        bool updating,binding;
        internal RailPlan Approved;
        internal RailPlan Preview {get;private set;}
        RailLine Target {get{return target.SelectedItem as RailLine;}}
        internal RailDialog(RailBook data,RailMode kind,Action<JobStatus> anchors=null) {
            book=data;mode=kind;inspect=kind==RailMode.Inspect;readAnchors=anchors;
            Text=ToolUi.Caption("ZBPlugins",book.Project,book.Space,RailTools.Title(kind));
            ClientSize=new Size(1340,780);MinimumSize=new Size(1020,610);
            Padding=new Padding(10,6,10,4);
            parts=book.Parts.ToDictionary(p=>p.Key);
            sorted=book.Parts.Where(p=>kind==RailMode.Insert || !p.Pending)
                .OrderByDescending(p=>p.Pending).ThenBy(p=>p.Source==0?1:0)
                .ThenBy(p=>book.RailName(p.Source)).ThenBy(p=>p.Left).ThenBy(p=>p.Name).ThenBy(p=>p.Unit).ToArray();
            chosen.AddRange(sorted.Where(p=>p.Picked && (kind!=RailMode.Move || p.Source!=0)).Select(p=>p.Key));
            category.Items.Add("全部元件");
            if(kind==RailMode.Insert)category.Items.Add("工程待安装");
            category.Items.AddRange(new object[]{"已上轨","其他已安装","已勾选"});
            if(!inspect)category.Items.Add("不可安装");
            category.SelectedItem=chosen.Count!=0?"已勾选":kind==RailMode.Insert?"工程待安装":kind==RailMode.Move?"已上轨":"全部元件";
            source.Items.Add("所有导轨");source.Items.AddRange(book.Rails.ToArray());source.SelectedIndex=0;
            target.Items.AddRange(book.Rails.ToArray());
            long preselected=book.PickedRail;
            if(preselected==0 && chosen.Count!=0)preselected=parts[chosen[0]].Source;
            target.SelectedItem=book.Rails.FirstOrDefault(r=>r.Id==preselected)??book.Rails.FirstOrDefault();
            if(kind==RailMode.Move) {
                position.Items.Add("同轨相对移位");
                if(chosen.Count==0 || chosen.All(k=>parts[k].Source==preselected))position.SelectedIndex=3;
                spacing.Text="外侧间距";
            }
            list.Columns.Insert(0,new DataGridViewCheckBoxColumn{Width=30,MinimumWidth=24,HeaderText="",
                AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});
            list.ReadOnly=false;list.EditMode=DataGridViewEditMode.EditProgrammatically;
            foreach(DataGridViewColumn column in list.Columns)column.ReadOnly=column.Index!=0;
            list.Columns[3].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
            changes=inspect?RailView.Table(new[]{"设备位号","所在导轨","原起点","部件编号","选择方式"},-60,82,68,-40,97):
                RailView.Table(new[]{"设备位号","所在导轨","原起点","占宽","新起点","新终点","操作"},-100,78,66,60,66,66,86);
            wires=RailView.Table(WireHeaders,70,-50,-50,92,74);
            foreach(var grid in new[]{list,wires,changes})grid.ColumnHeadersHeight=26;
            var main=new PaneSplit("RailColumns",Orientation.Vertical,43,338,inspect?398:505);
            main.Panel1.Controls.Add(LeftPanel());
            main.Panel2.Controls.Add(RightPanel());
            tips.SetToolTip(main,"拖动调整左右宽度，双击恢复默认比例。");
            GridKeys.Find(this,find,list);
            var footer=RailView.Line(-100,inspect?0:117,126,130,92);
            footer.Dock=DockStyle.Bottom;footer.Height=40;
            var close=RailView.Small("关闭");close.DialogResult=DialogResult.Cancel;
            CancelButton=close;
            apply.Text=inspect?"保存移位前记录":kind==RailMode.Move?"应用移位":"应用排布";
            PluginTheme.StyleButton(apply,true);
            recommend.Visible=!inspect;recommend.Click+=(s,e)=>Suggest();
            tips.SetToolTip(recommend,"按勾选顺序、成组规则、间距和端部留量，比较各导轨可用位置。不会立即写入。");
            footer.Controls.Add(status,0,0);footer.Controls.Add(recommend,1,0);footer.Controls.Add(export,2,0);
            footer.Controls.Add(apply,3,0);footer.Controls.Add(close,4,0);
            close.Margin=new Padding(5,5,0,5);
            Controls.Add(main);Controls.Add(footer);
            tips.SetToolTip(find,"输入设备位号、部件编号或描述。查找只隐藏行，保留已勾选项。");
            tips.SetToolTip(list,"勾选、双击或按空格。按住 Shift 勾选另一行，沿用上一次勾选或取消状态，范围只含可见行。智能插入按勾选顺序排布。");
            tips.SetToolTip(changes,"双击元件或按回车，在左侧列表定位。");
            tips.SetToolTip(plates,"随组带入与已选元件相邻的端板、挡板及固定件。原生组始终保持完整。");
            tips.SetToolTip(distance,"沿导轨从起点到终点计量，单位 mm。同轨移位允许负数。");
            tips.SetToolTip(gap,kind==RailMode.Move?"组外留出的最小间距，组内间距保持不变。":"相邻元件或成组部件间的最小间距，单位 mm。");
            tips.SetToolTip(margin,"从导轨每个端部预留的长度，单位 mm。");
            category.SelectedIndexChanged+=(s,e)=>{
                string choice=(string)category.SelectedItem;
                source.Enabled=choice!="工程待安装" && choice!="其他已安装" && choice!="已勾选";
                if(!source.Enabled && source.SelectedIndex!=0)source.SelectedIndex=0;
                else Filter();
            };
            source.Enabled=(string)category.SelectedItem=="已上轨" || (string)category.SelectedItem=="全部元件";
            source.SelectedIndexChanged+=(s,e)=>Filter();
            find.TextChanged+=(s,e)=>Filter();
            target.SelectedIndexChanged+=(s,e)=>{
                if(updating)return;
                if(position.SelectedIndex==3 && chosen.Any(k=>parts[k].Source!=(Target==null?0:Target.Id)))
                    position.SelectedIndex=0;
                else Review();
            };
            position.SelectedIndexChanged+=(s,e)=>Review();
            foreach(var field in new[]{distance,gap,margin})field.TextChanged+=(s,e)=>Review();
            plates.CheckedChanged+=(s,e)=>Review();
            list.CellClick+=(s,e)=>{if(e.RowIndex>=0 && e.ColumnIndex==0)Toggle(e.RowIndex,(ModifierKeys&Keys.Shift)!=0);};
            list.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0 && e.ColumnIndex>0)Toggle(e.RowIndex,(ModifierKeys&Keys.Shift)!=0);};
            list.KeyDown+=(s,e)=>{
                if(e.KeyCode!=Keys.Space || list.CurrentRow==null)return;
                e.SuppressKeyPress=true;Toggle(list.CurrentRow.Index,e.Shift);
            };
            Navigation.OnActivate(changes,row=>LocatePart(((RailChange)row.Tag).Part));
            list.SelectionChanged+=(s,e)=>{if(!binding)FocusItem();};
            wires.SelectionChanged+=(s,e)=>{if(!binding)ShowPin();};
            apply.Click+=(s,e)=>Approve();
            export.Click+=(s,e)=>SaveWires();
            strip.Pick=d=>{updating=true;position.SelectedIndex=2;distance.Text=RailPlan.Mm(d);updating=false;Review();};
            strip.Hover=text=>axis.Text=text;
            Shown+=(s,e)=>{main.ResetSplit();Filter();Review();};
        }
        Control LeftPanel(){
            var pane=RailView.Rows(30,34,34,-100,35,48);
            pane.Controls.Add(RailView.Heading(mode==RailMode.Insert?"选择元件    按勾选顺序排布，尺寸单位 mm":"选择元件    勾选或双击选择，尺寸单位 mm"),0,0);
            var first=RailView.Line(-46,-54);
            first.Controls.Add(category);first.Controls.Add(source);
            pane.Controls.Add(first,0,1);
            var search=RailView.Line(48,-100,60);
            var clear=RailView.Small("清空");
            clear.Click+=(s,e)=>{find.Clear();find.Focus();};
            search.Controls.Add(RailView.Text("查找"));search.Controls.Add(find);search.Controls.Add(clear);
            pane.Controls.Add(search,0,2);pane.Controls.Add(list,0,3);
            var batch=RailView.Line(-100,86,86);
            var all=RailView.Small("勾选可见");var none=RailView.Small("取消全部");
            batch.Controls.Add(count);batch.Controls.Add(all);batch.Controls.Add(none);
            all.Click+=(s,e)=>{
                var seen=new HashSet<string>(chosen);
                foreach(DataGridViewRow row in list.Rows){
                    var p=(RailPart)row.Tag;
                    if(CanPick(p) && seen.Add(p.Key))chosen.Add(p.Key);
                }
                Filter();Review();
            };
            none.Click+=(s,e)=>{
                chosen.Clear();
                if((string)category.SelectedItem=="已勾选")category.SelectedIndex=0;
                Filter();Review();
            };
            pane.Controls.Add(batch,0,4);
            note.ForeColor=PluginTheme.Secondary;
            pane.Controls.Add(note,0,5);
            return pane;
        }
        Control RightPanel(){
            var pane=inspect?RailView.Rows(-100,48):RailView.Rows(34,34,26,56,26,-100,48);
            var both=new PaneSplit("RailTables",Orientation.Horizontal,inspect?34:45,91,91);
            var top=RailView.Rows(32,-100);
            var bottom=RailView.Rows(30,-100);
            both.Panel1.Controls.Add(top);both.Panel2.Controls.Add(bottom);
            tips.SetToolTip(both,"拖动调整两张表的高度，双击复位。");
            int row=0;
            if(!inspect) {
                var first=RailView.Line(70,-100,136,56,86);
                first.Controls.Add(RailView.Text("目标导轨"));first.Controls.Add(target);
                first.Controls.Add(position);first.Controls.Add(offset);first.Controls.Add(distance);
                pane.Controls.Add(first,0,row++);
                var second=RailView.Line(70,-35,78,-35,104,-30);
                second.Controls.Add(spacing);second.Controls.Add(gap);second.Controls.Add(RailView.Text("两端各留"));
                second.Controls.Add(margin);second.Controls.Add(plates);
                second.Controls.Add(RailView.Text("单位 mm"));
                pane.Controls.Add(second,0,row++);
                pane.Controls.Add(axis,0,row++);
                pane.Controls.Add(strip,0,row++);
                var key=RailView.Line(-100,65,58,58,54);
                key.Controls.Add(RailView.Text("上排为原位置，下排为预览。单击指定起点。"));
                foreach(var label in new[]{RailView.Text("已占用"),RailView.Text("移位"),RailView.Text("新装"),RailView.Text("随组")})key.Controls.Add(label);
                key.Controls[1].ForeColor=PluginTheme.Secondary;key.Controls[2].ForeColor=PluginTheme.Accent;
                key.Controls[3].ForeColor=RailView.Added;key.Controls[4].ForeColor=PluginTheme.Warning;
                pane.Controls.Add(key,0,row++);
                top.Controls.Add(partTitle,0,0);
            }else{
                var scope=RailView.Line(-100,108);
                scope.Controls.Add(partTitle);scope.Controls.Add(plates);top.Controls.Add(scope,0,0);
            }
            top.Controls.Add(changes,0,1);
            bottom.Controls.Add(wireTitle,0,0);bottom.Controls.Add(wires,0,1);
            pane.Controls.Add(both,0,row++);
            Shown+=(s,e)=>both.ResetSplit();
            point.ForeColor=PluginTheme.Secondary;
            pane.Controls.Add(point,0,row);
            return pane;
        }
        bool CanPick(RailPart p){
            return inspect || (String.IsNullOrEmpty(p.Problem) && (mode!=RailMode.Move || p.Source!=0));
        }
        void Filter(){
            range.Reset();
            string filter=(string)category.SelectedItem;
            string search=find.Text.Trim();
            var track=source.SelectedItem as RailLine;
            var selected=new HashSet<string>(chosen);
            var rows=new List<DataGridViewRow>();
            foreach(var p in sorted) {
                if(track!=null && p.Source!=track.Id)continue;
                bool pick=selected.Contains(p.Key),valid=CanPick(p);
                if(filter=="已勾选" && !pick || filter=="工程待安装" && (!p.Pending || !valid) ||
                    filter=="其他已安装" && (p.Pending || p.Source!=0) || filter=="已上轨" && p.Source==0 ||
                    filter=="不可安装" && valid)continue;
                if(search!=""){
                    string text;
                    if(!searchText.TryGetValue(p,out text))
                        searchText[p]=text=p.Label+" "+p.Number+" "+p.Description+" "+book.RailName(p.Source)+" "+p.ObjectId;
                    if(text.IndexOf(search,StringComparison.OrdinalIgnoreCase)<0)continue;
                }
                DataGridViewRow row;
                if(!partRows.TryGetValue(p,out row)){
                    string original=book.RailName(p.Source);
                    partRows[p]=row=(DataGridViewRow)list.RowTemplate.Clone();row.Tag=p;
                    row.CreateCells(list,pick,RailView.Label(p),p.Number,p.Width<=0?"—":RailPlan.Mm(p.Width),
                        p.Pending?"待安装":original==""?"未上轨":RailView.Tag(original));
                    row.Cells[4].ToolTipText=original;
                    if(!valid)row.DefaultCellStyle.ForeColor=PluginTheme.Muted;
                    row.Cells[1].ToolTipText=p.Label+"  ["+p.ObjectId+"]  "+p.Description;
                    row.Cells[2].ToolTipText=p.Number+" / "+p.Variant+"  "+p.Description;
                    if(!valid)row.Cells[0].ToolTipText=p.Problem??"请选择已上轨的元件";
                }else if(!Object.Equals(row.Cells[0].Value,pick))row.Cells[0].Value=pick;
                rows.Add(row);
            }
            var prior=list.CurrentRow==null?null:list.CurrentRow.Tag;
            int first=list.FirstDisplayedScrollingRowIndex;
            binding=true;list.SuspendLayout();
            try{
                list.Rows.Clear();if(rows.Count!=0)list.Rows.AddRange(rows.ToArray());
                foreach(var row in rows)if(!CanPick((RailPart)row.Tag))row.Cells[0].ReadOnly=true;
                GridKeys.Restore(list,prior,first);
            }finally{list.ResumeLayout();binding=false;}
            Counts();FocusItem();
        }
        void Counts(){
            int hidden=chosen.Count-list.Rows.Cast<DataGridViewRow>().Count(r=>Object.Equals(r.Cells[0].Value,true));
            count.Text="可见 "+list.RowCount+" / "+sorted.Length+"    已勾选 "+chosen.Count+(hidden>0?"（隐藏 "+hidden+"）":"");
            tips.SetToolTip(count,count.Text+"。筛选后隐藏的勾选仍参与处理。");
        }
        void FocusItem(){
            var p=list.CurrentRow==null?null:list.CurrentRow.Tag as RailPart;
            note.ForeColor=PluginTheme.Secondary;
            if(p==null){note.Text="没有匹配的元件。可更改筛选范围或清空查找。";return;}
            note.Text=p.Label+"    ["+p.ObjectId+"]    "+p.Description+"\r\n"+
                (p.Pending?"工程待安装 "+p.Remaining+" 件    "+p.Number+" / "+p.Variant:
                    p.Source==0?"未上轨    "+p.Number:book.RailName(p.Source)+"    "+Span(p.Left,p.Right)+" mm    "+p.Category);
            if(!CanPick(p)) {
                note.ForeColor=PluginTheme.Warning;
                note.Text=p.Name+"\r\n"+(p.Problem??"成组移动只处理已上轨元件，请改用「导轨智能插入」。");
            }
            tips.SetToolTip(note,note.Text);
        }
        static string Span(double a,double b){return RailPlan.Mm(a)+" - "+RailPlan.Mm(b);}
        void LocatePart(RailPart part){
            if(!list.Rows.Cast<DataGridViewRow>().Any(r=>r.Tag==part)){
                category.SelectedIndex=0;source.SelectedIndex=0;find.Clear();
            }
            var row=list.Rows.Cast<DataGridViewRow>().FirstOrDefault(r=>r.Tag==part);
            if(row!=null){list.CurrentCell=row.Cells[1];list.Focus();}
        }
        void Toggle(int index,bool extend){
            var hit=(RailPart)list.Rows[index].Tag;
            if(!CanPick(hit)){FocusItem();return;}
            var seen=new HashSet<string>(chosen);
            updating=true;
            try{
                range.Apply(index,extend,seen.Contains(hit.Key),(i,on)=>{
                    var row=list.Rows[i];var p=(RailPart)row.Tag;
                    if(!CanPick(p))return;
                    if(on && seen.Add(p.Key)){
                        if(chosen.Count==0 && mode==RailMode.Move && book.PickedRail==0 && position.SelectedIndex==3)
                            target.SelectedItem=book.Rails.FirstOrDefault(t=>t.Id==p.Source);
                        if(position.SelectedIndex==3 && Target!=null && p.Source!=Target.Id)position.SelectedIndex=0;
                        chosen.Add(p.Key);
                    }else if(!on)seen.Remove(p.Key);
                    row.Cells[0].Value=on;
                });
                chosen.RemoveAll(k=>!seen.Contains(k));
            }finally{updating=false;}
            if((string)category.SelectedItem=="已勾选") {
                if(chosen.Count==0)category.SelectedIndex=0;else Filter();
            }
            Counts();Review();
        }
        static double Number(TextBox input) {
            if(!input.Enabled)return 0;
            double n;
            const NumberStyles number=NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint;
            return Double.TryParse(input.Text.Trim(),number,CultureInfo.InvariantCulture,out n) ||
                Double.TryParse(input.Text.Trim(),number,CultureInfo.CurrentCulture,out n)?n:Double.NaN;
        }
        static string[] WireRow(RailWire w){return new[]{w.Code,w.A.Label,w.B.Label,w.WireLength,w.Status};}
        void SaveWires(){
            if(Preview==null || Preview.Wires.Count==0)return;
            var header=WireHeaders.Concat(new[]{"连接编号","源坐标 (mm)","目标坐标 (mm)"}).ToArray();
            RailView.Export(this,book,RailTools.CheckTitle,header,Preview.Wires.Select(w=>WireRow(w)
                .Concat(new[]{w.Id.ToString(),w.A.Position,w.B.Position}).ToArray()));
        }
        void ShowPin(){
            var w=wires.CurrentRow==null?null:wires.CurrentRow.Tag as RailWire;
            point.Text=w==null?"显示布局空间内与所选元件及其子件关联的三维连接。未记录的线长不作估算。":
                "源    "+RailView.Pin(w.A)+"\r\n目标    "+RailView.Pin(w.B);
            tips.SetToolTip(point,point.Text);
        }
        DataGridViewRow WireEntry(RailWire w){
            DataGridViewRow row;
            if(wireRows.TryGetValue(w,out row))return row;
            row=ToolUi.Row(wires,w,w.Code,RailView.Tag(w.A.Label,true),RailView.Tag(w.B.Label,true),w.WireLength,w.Status);
            row.Cells[1].ToolTipText=w.A.Label;row.Cells[2].ToolTipText=w.B.Label;
            if(!w.Routed || String.IsNullOrWhiteSpace(w.Length))row.DefaultCellStyle.ForeColor=PluginTheme.Warning;
            return wireRows[w]=row;
        }
        DataGridViewRow ChangeEntry(RailPlan plan,RailChange item){
            var p=item.Part;
            DataGridViewRow row;
            if(!changeRows.TryGetValue(p,out row)){
                string track=p.Pending?"待安装":p.Source==0?"未上轨":RailView.Tag(book.RailName(p.Source));
                string from=p.Source==0?"—":RailPlan.Mm(p.Left);
                row=ToolUi.Row(changes,item,RailView.Label(p),track,from,inspect?p.Number:RailPlan.Mm(p.Width));
                row.Cells[0].ToolTipText=p.Label+"    "+p.Number+"    "+p.Description;
                row.Cells[1].ToolTipText=book.RailName(p.Source);
                changeRows.Add(p,row);
            }
            row.Tag=item;
            if(!inspect){
                row.Cells[4].Value=plan.Ready?RailPlan.Mm(item.Start):"—";
                row.Cells[5].Value=plan.Ready?RailPlan.Mm(item.End):"—";
            }
            var action=row.Cells[inspect?4:6];
            action.Value=item.Reason!=""?item.Reason:inspect?"手动勾选":p.Pending?"新装":item.MovesTo(plan.Request.Target)?"移位":"原位";
            action.Style.ForeColor=item.Reason!=""?PluginTheme.Warning:p.Pending?RailView.Added:PluginTheme.Accent;
            return row;
        }
        void Review(){
            if(updating)return;
            var rail=Target;
            var style=(RailPosition)position.SelectedIndex;
            distance.Enabled=style==RailPosition.At || style==RailPosition.Shift;
            offset.Text=style==RailPosition.Shift?"偏移量":"起点";
            if(rail!=null){
                strip.Hint=(style==RailPosition.Shift?"正数":"从起点")+" "+rail.Direction+"    ("+rail.Origin+")  →  ("+rail.End+") mm";
                axis.Text=strip.Hint;tips.SetToolTip(axis,axis.Text);
            }
            var request=new RailRequest{Mode=mode,Target=rail==null?0:rail.Id,Position=style,Distance=Number(distance),
                Gap=Number(gap),Margin=Number(margin),Keys=chosen.ToArray(),EndPlates=plates.Checked};
            var previous=Preview;
            var plan=Preview=RailPlan.Build(book,request);
            strip.Line=rail;strip.Plan=plan;strip.Invalidate();
            var oldPart=changes.CurrentRow==null?null:changes.CurrentRow.Tag as RailChange;
            int partTop=changes.FirstDisplayedScrollingRowIndex;
            changes.Rows.Clear();
            ToolUi.AddRows(changes,plan.Items.OrderBy(x=>x.Start).Select(item=>ChangeEntry(plan,item)));
            if(oldPart!=null)GridKeys.Restore(changes,plan.Items.FirstOrDefault(item=>item.Part==oldPart.Part),partTop);
            // Changing the gap or offset usually leaves the same wiring set.
            if(previous==null || !previous.Wires.SequenceEqual(plan.Wires)){
                var oldWire=wires.CurrentRow==null?null:wires.CurrentRow.Tag;
                int wireTop=wires.FirstDisplayedScrollingRowIndex;
                binding=true;
                try{
                    wires.Rows.Clear();
                    ToolUi.AddRows(wires,plan.Wires.Select(WireEntry));
                    GridKeys.Restore(wires,oldWire,wireTop);
                }finally{binding=false;}
                ShowPin();
            }
            partTitle.Text=(inspect?"核对范围":"排布预览")+"    "+plan.Items.Count+" 个元件"+
                (plan.Extra==0?"":"    含随组 "+plan.Extra+" 个")+
                (inspect || plan.Gaps.Count==0?"":"    最大连续空位 "+RailPlan.Mm(plan.Gaps.Max(g=>g.Right-g.Left))+" mm");
            wireTitle.Text=RailTools.CheckTitle+"    "+plan.Wires.Count+" 条三维连接";
            bool readOnly=book.ReadOnly && !inspect;
            status.Text=readOnly?"工程或布局空间为只读，可预览位置和导出接线。":
                plan.Error??(inspect?"仅在本机保存本布局空间的最新记录，不写入工程。":
                "请复核安装方式和净距。移动后自动检查接线，不自动改线长。");
            status.ForeColor=readOnly || (!plan.Ready && chosen.Count>0)?PluginTheme.Warning:PluginTheme.Secondary;
            tips.SetToolTip(status,status.Text);
            apply.Enabled=plan.Ready && !readOnly;
            recommend.Enabled=!inspect && chosen.Count!=0 && book.Rails.Count>0;
            export.Enabled=plan.Wires.Count>0;
        }
        void Suggest(){
            Review();
            if(!recommend.Enabled)return;
            var q=Preview.Request;
            try{
                var results=CommandHost.Run("比较安装位置",job=>{
                    if(readAnchors!=null && q.Keys.Any(k=>parts[k].Pending))readAnchors(job);
                    job.Report("核对导轨空位、成组规则和接线距离");
                    return RailRecommend.Search(book,q,job.Check);
                });
                if(results.Length==0){
                    ToolUi.Notice("没有找到可带入的连续空位。请核对选择、成组关系、间距和端部留量。"+
                        (Preview.Error==null?"":"\r\n当前预览    "+Preview.Error),"推荐安装位置",this,true);return;
                }
                using(var dialog=new RailSuggestDialog(book,results)){
                    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                    var plan=dialog.Selected.Plan;
                    updating=true;
                    try{
                        target.SelectedItem=plan.Target;position.SelectedIndex=(int)RailPosition.At;
                        distance.Text=RailPlan.Mm(plan.Request.Distance);
                    }finally{updating=false;}
                    Review();
                    if(!plan.SameAs(Preview))throw new InvalidOperationException("排布预览与建议不一致，请检查当前参数。");
                }
            }catch(OperationCanceledException){}
            catch(Exception ex){ToolUi.Notice(ex.Message,"推荐安装位置",this,true);}
        }
        void Approve(){
            Review();
            if(!apply.Enabled)return;
            if(!inspect){
                int hidden=chosen.Count-list.Rows.Cast<DataGridViewRow>().Count(r=>Object.Equals(r.Cells[0].Value,true));
                if(hidden>0){
                    source.SelectedIndex=0;find.Clear();category.SelectedItem="已勾选";
                    ToolUi.Notice("已显示所有勾选项，包含刚才隐藏的 "+hidden+" 个元件。请核对后再应用。",RailTools.Title(mode),this);
                    return;
                }
                var plan=Preview;
                var changed=plan.Changes.ToArray();
                string text=book.Project+" - "+book.Space+" - "+plan.Target.Name+"\r\n"+
                    "新装 "+changed.Count(x=>x.Part.Pending)+" 个，移动 "+changed.Count(x=>!x.Part.Pending)+" 个"+
                    (plan.Extra>0?"，含自动带入的 "+plan.Extra+" 个元件":"")+"。\r\n"+
                    "影响 "+plan.Wires.Count+" 条三维连接。请核对安装方式、间距和端板归属。确认应用？\r\n"+
                    "移动后请根据差异检查结果复核布线和线长。";
                if(!ToolUi.Notice(text,RailTools.Title(mode),this,confirm:true))return;
            }
            Approved=Preview;DialogResult=DialogResult.OK;
        }
        protected override void Dispose(bool disposing) {
            if(disposing){
                tips.Dispose();
                if(inspect)foreach(var control in new Control[]{target,position,distance,gap,margin,offset,spacing,strip,axis})
                    control.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
