using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins.Mounting;

namespace ZBPlugins.Electrical {
    internal enum CircuitMode { Interfaces,Pins,Trace }

    internal sealed class CircuitDialog:PluginForm {
        internal static readonly string[] Titles={"接口管理器","连接器针脚管理","跨页电路追踪"};
        static readonly string[] MapHeaders={"来源","分组","说明","规格","接口代号","插头","针脚","信号","电位","方向","对端接口","对端插头","对端针脚","备注","范围",
            "核对结果","明细","图纸接口","图纸信号","图纸电位","图纸方向","实际对端","图纸页"};
        static readonly string[] PinHeaders={"设备位号","插头","针脚","接线侧","状态","已接 / 上限","信号","方向","图纸页","功能说明","功能类别","线号","电缆 / 芯线","直接对端","对象 ID"};
        static readonly string[] TraceHeaders={"起点","层级","连接 / 传递","从","至","图纸页","信号","电位","电缆 / 芯线","分支 / 终点","说明"};
        static readonly string[] PinScopes={"所有针脚","端子与连接器","EPLAN 选中","仅端子","仅连接器","PLC 接口"};
        static readonly string[] PinStates={"全部状态","已用","空闲","预留","预留已接","重名针脚","超过接线数","数据不全"};
        static readonly string[] Results={"全部结果","需复核","资料不足","已核对","未找到","方向","信号","电位","预留","对端","重复"};
        readonly CircuitMode mode;
        CircuitBook book;
        Func<JobStatus,CircuitBook> loadInventory;
        InterfaceIndex inventory;
        readonly Action<JumpTarget> open;
        readonly Func<CircuitWire,JumpTarget[]> modelLocations;
        readonly List<Contact> all;
        readonly Dictionary<object,string> lookup=new Dictionary<object,string>();
        readonly PluginCombo scope=RailView.Choice(),filter=RailView.Choice();
        readonly TextBox search=RailView.Field(),info=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
            WordWrap=true,Dock=DockStyle.Fill,Margin=Padding.Empty};
        readonly Label top=RailView.Heading(""),bottom=RailView.Heading(""),summary=RailView.Text(""),status=RailView.Text("");
        readonly DataGridView list,links;
        readonly Button import=RailView.Small("导入接口表…"),jump=RailView.Small("定位 EPLAN"),next=RailView.Small("从此处追踪"),
            export=RailView.Small("导出可见 CSV"),detail=RailView.Small("导出当前路径"),clear=RailView.Small("清空"),close=RailView.Small("关闭");
        readonly PluginCheckBox forward=new PluginCheckBox{Dock=DockStyle.Fill,Text="沿电位传递",Checked=true};
        readonly PluginTip tips=new PluginTip{AutoPopDelay=15000};
        InterfaceTable source;
        InterfaceMatch[] comparisons=new InterfaceMatch[0];
        readonly Dictionary<object,string[]> cache=new Dictionary<object,string[]>();
        object[] visibleRows=new object[0];
        bool updating;
        readonly Stack<Contact> history=new Stack<Contact>();
        readonly Button back=RailView.Small("上一步");
        bool Interfaces {get{return mode==CircuitMode.Interfaces;}}
        object RowAt(int i){return i>=0 && i<visibleRows.Length?visibleRows[i]:null;}
        object Current {get{return list.CurrentCell==null?null:RowAt(list.CurrentCell.RowIndex);}}
        object Selected {get{return links.CurrentRow==null?null:links.CurrentRow.Tag;}}
        static TableLayoutPanel Bar(int[] widths,params Control[] items){
            var bar=RailView.Line(widths);
            for(int i=0;i<items.Length;i++)bar.Controls.Add(items[i],i,0);
            return bar;
        }
        static DataGridView PinTable(){
            return RailView.Table(new[]{"设备位号","插头","针脚 / 侧","状态","已接 / 上限","信号","方向","图纸页"},-32,74,106,114,107,-18,68,-23);
        }
        internal CircuitDialog(CircuitBook data,CircuitMode kind,Action<JumpTarget> navigate,Contact start=null,
            Func<JobStatus,CircuitBook> load=null,Func<CircuitWire,JumpTarget[]> locations=null){
            book=data;mode=kind;open=navigate;loadInventory=load;modelLocations=locations;
            Text=ToolUi.Caption("ZBPlugins",book.Project,Titles[(int)mode]);
            Padding=new Padding(10,7,10,6);
            ClientSize=new Size(1350,776);MinimumSize=new Size(987,570);
            all=Interfaces?new List<Contact>():book.Pins.Values.OrderByDescending(p=>p.Picked).ThenBy(p=>p.DeviceRoot).ThenBy(p=>p.Plug)
                .ThenBy(p=>Numeric(p.Number)).ThenBy(p=>p.Number).ThenBy(p=>p.Index).ToList();
            list=Interfaces?RailView.Table(new[]{"核对结果","源单元格","接口代号 / 针脚","用途 / 规格","信号 / 电位","方向","对端","图纸接口"},133,124,-24,-26,-16,67,-19,-23):PinTable();
            links=Interfaces?PinTable():RailView.Table(new[]{"层级","连接 / 传递","从","至","图纸页","信号 / 电位","电缆 / 芯线","分支 / 终点"},62,131,-26,-26,-17,-18,-16,118);
            list.Name="CircuitRows";links.Name="CircuitLinks";
            var split=new PaneSplit("CircuitTables",Orientation.Horizontal,52,164,140);
            var upper=RailView.Rows(34,-100);
            var lower=RailView.Rows(34,-100,85);
            upper.Controls.Add(Bar(new[]{-54,-46},top,summary),0,0);upper.Controls.Add(list,0,1);
            lower.Controls.Add(Bar(new[]{-100,129,88,125},bottom,forward,back,next),0,0);
            lower.Controls.Add(links,0,1);lower.Controls.Add(info,0,2);
            split.Panel1.Controls.Add(upper);split.Panel2.Controls.Add(lower);
            var bar=Bar(new[]{Interfaces?121:0,155,151,44,-100,65},import,scope,filter,RailView.Text("查找"),search,clear);
            bar.Dock=DockStyle.Top;bar.Height=38;
            var footer=Bar(new[]{-100,117,120,135,84},status,jump,export,detail,close);
            footer.Dock=DockStyle.Bottom;footer.Height=37;
            Controls.Add(split);Controls.Add(bar);Controls.Add(footer);
            import.Visible=Interfaces;forward.Visible=!Interfaces;back.Visible=!Interfaces;
            if(Interfaces){
                scope.Items.Add("所有分组");filter.Items.AddRange(Results);scope.SelectedIndex=0;
                PluginTheme.StyleButton(import,true);detail.Text="导出候选针脚";
            }else{
                scope.Items.AddRange(PinScopes);filter.Items.AddRange(PinStates);
                scope.SelectedIndex=start!=null?0:all.Any(p=>p.Picked)?2:
                    kind==CircuitMode.Pins && all.Any(p=>p.Connector || p.Terminal)?1:0;
                forward.Checked=mode==CircuitMode.Trace;
            }
            filter.SelectedIndex=0;CancelButton=close;
            search.AccessibleName=Interfaces?"查找源单元格、接口、信号、规格或对端":"查找位号、针脚、线号、页名、信号或电缆芯线";
            tips.SetToolTip(search,search.AccessibleName+"    Ctrl+F");
            tips.SetToolTip(clear,"清空查找文字，保留范围与状态筛选。");
            tips.SetToolTip(import,"支持多组并列表头和纵向合并的 XLSX，以及 CSV、TSV。不修改源表。");
            tips.SetToolTip(forward,"沿 EPLAN 的对应连接点继续查找。电位传递不代表触点实际闭合。");
            tips.SetToolTip(list,"双击或回车在 EPLAN 中定位。切换行查看明细。");
            tips.SetToolTip(links,"双击或回车定位图纸对象。点「从此处追踪」转到选中的对端。");
            GridKeys.Find(this,search,list);
            search.TextChanged+=(s,e)=>RefreshRows();
            scope.SelectedIndexChanged+=(s,e)=>RefreshRows();
            filter.SelectedIndexChanged+=(s,e)=>RefreshRows();
            clear.Click+=(s,e)=>{search.Clear();search.Focus();};
            import.Click+=(s,e)=>Import();
            close.Click+=(s,e)=>Close();
            forward.CheckedChanged+=(s,e)=>ShowDetails();
            list.VirtualMode=true;
            list.CellValueNeeded+=(s,e)=>{
                var item=RowAt(e.RowIndex);
                if(item!=null && e.ColumnIndex>=0)e.Value=Cells(item)[e.ColumnIndex];
            };
            list.CellToolTipTextNeeded+=(s,e)=>{
                if(e.ColumnIndex!=0)return;
                var item=RowAt(e.RowIndex);
                if(item!=null)e.ToolTipText=item is Contact?((Contact)item).Label:((InterfaceMatch)item).Detail;
            };
            list.CellFormatting+=(s,e)=>{
                var item=RowAt(e.RowIndex);
                var p=item as Contact;var result=item as InterfaceMatch;
                if(e.ColumnIndex==3 && p!=null && (p.Over || p.Duplicate || p.Partial || p.Reserved && (p.Wires.Count>0 || p.OtherSide)))
                    e.CellStyle.ForeColor=PluginTheme.Warning;
                if(e.ColumnIndex==0 && result!=null)
                    e.CellStyle.ForeColor=result.Pass?RailView.Added:result.Problems.Count>0?PluginTheme.Warning:PluginTheme.Secondary;
            };
            list.CurrentCellChanged+=(s,e)=>{if(!updating && list.CurrentRow!=null)list.CurrentRow.Tag=Current;ShowDetails();};
            links.CurrentCellChanged+=(s,e)=>Describe();
            Navigation.OnActivate(list,r=>Go(false));
            Navigation.OnActivate(links,r=>Go(true));
            jump.Click+=(s,e)=>Go(Selected!=null);
            export.Click+=(s,e)=>Save(false);detail.Click+=(s,e)=>Save(true);
            next.Click+=(s,e)=>Follow();
            back.Click+=(s,e)=>{if(history.Count!=0)SelectPin(history.Pop());};
            Shown+=(s,e)=>{split.ResetSplit();RefreshRows(start);};
        }
        static int Numeric(string value){int i;return Int32.TryParse(value,out i)?i:Int32.MaxValue;}
        static bool Contains(string text,string token){return text.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0;}
        string term="";
        bool Include(Contact p){
            switch(scope.SelectedIndex){
                case 1:if(!p.Terminal && !p.Connector)return false;break;
                case 2:if(!p.Picked)return false;break;
                case 3:if(!p.Terminal)return false;break;
                case 4:if(!p.Connector)return false;break;
                case 5:if(p.Kind!="PLCTerminal")return false;break;
            }
            switch(filter.SelectedIndex){
                case 1:if(p.Wires.Count==0 && !p.OtherSide)return false;break;
                case 2:if(p.Wires.Count!=0 || p.OtherSide || p.Reserved || p.Partial)return false;break;
                case 3:if(!p.Reserved)return false;break;
                case 4:if(!p.Reserved || p.Wires.Count==0 && !p.OtherSide)return false;break;
                case 5:if(!p.Duplicate)return false;break;
                case 6:if(!p.Over)return false;break;
                case 7:if(!p.Partial)return false;break;
            }
            if(term=="")return true;
            string text;
            if(!lookup.TryGetValue(p,out text))lookup[p]=text=p.Label+" "+p.Device+" "+p.Kind+" "+p.Page+" "+p.Caption+" "+p.DirectionRaw+" "+
                String.Join(" ",p.Wires.Select(w=>w.Code+" "+w.Signal+" "+w.Potential+" "+w.CableCore+" "+w.Text+" "+w.Ends));
            return Contains(text,term);
        }
        bool Include(InterfaceMatch x){
            if(scope.SelectedIndex>0 && scope.Text!=x.Row.Group)return false;
            if(term!=""){
                string text;
                if(!lookup.TryGetValue(x,out text))lookup[x]=text=String.Join(" ",x.Export());
                if(!Contains(text,term))return false;
            }
            switch(filter.SelectedIndex){
                case 0:return true;
                case 1:return x.Problems.Count!=0;
                case 2:return x.Incomplete;
                case 3:return x.Pass;
                default:return x.Detail.Contains(filter.Text);
            }
        }
        static string Limit(Contact p){return p.Wires.Count+" / "+(p.Limit>0?p.Limit.ToString():"—");}
        static string[] PinLine(Contact p){
            return new[]{RailView.Tag(p.DeviceRoot,true),p.Plug,p.TerminalName+((p.Terminal || p.Kind=="Plug") && p.Side==""?" / 侧 "+(p.Index+1):""),
                p.State,Limit(p),p.Signal,p.Direction,p.Page};
        }
        static string[] PinReport(Contact p){
            return new[]{p.DeviceRoot,p.Plug,p.Number,p.Side==""?"#"+(p.Index+1):p.Side,p.State,Limit(p),p.Signal,p.Direction,
                p.Page,p.Caption,p.Kind,String.Join(" / ",p.Wires.Select(w=>w.Code)),String.Join(" / ",p.Wires.Select(w=>w.CableCore)),
                String.Join(" / ",p.Wires.Select(w=>w.Other(p)).Where(x=>x!=null).Select(x=>x.Label)),p.Key};
        }
        // Keep the complete filtered order for export and exact navigation,
        // but format only rows requested by the WinForms viewport.
        string[] Cells(object tag){
            string[] cells;
            if(cache.TryGetValue(tag,out cells))return cells;
            var p=tag as Contact;
            if(p!=null)return cache[p]=PinLine(p);
            var match=(InterfaceMatch)tag;var r=match.Row;
            return cache[tag]=new[]{match.Status,r.Source,r.Address+r.Range,r.Description+"  "+r.Spec,
                r.Signal+(r.Potential==""?"":(r.Signal==""?"电位 ":" / ")+r.Potential),r.Direction,r.Target,match.Actual};
        }
        void RefreshRows(Contact focus=null){
            if(updating)return;
            term=search.Text.Trim();
            var old=focus??Current;int scroll=list.FirstDisplayedScrollingRowIndex;
            updating=true;list.SuspendLayout();
            try{
                if(Interfaces){
                    var rows=comparisons.Where(Include).ToArray();
                    visibleRows=rows;
                    top.Text=source==null?"先导入一份接口表，核对当前多线原理图":Path.GetFileName(source.File);
                    summary.Text="可见 "+rows.Length+" / "+comparisons.Length+"    需复核 "+rows.Count(x=>x.Problems.Count>0)+
                        "    资料不足 "+rows.Count(x=>x.Incomplete)+"    已核对 "+rows.Count(x=>x.Pass);
                }else{
                    var rows=all.Where(Include).ToArray();
                    visibleRows=rows;
                    top.Text="可见 "+rows.Length+" / "+all.Count+" 个连接点    "+rows.Select(p=>p.Face).Distinct().Count()+" 个地址";
                    summary.Text="本侧已接 "+rows.Count(p=>p.Wires.Count>0)+"    空闲 "+rows.Count(p=>!p.OtherSide && p.Wires.Count==0 && !p.Reserved && !p.Partial)+
                        "    预留 "+rows.Count(p=>p.Reserved)+"    重名 "+rows.Count(p=>p.Duplicate)+"    超接 "+rows.Count(p=>p.Over);
                }
                if(list.RowCount!=visibleRows.Length){
                    list.Rows.Clear();list.RowCount=visibleRows.Length;
                }
                if(visibleRows.Length!=0){
                    int index=old==null?0:Math.Max(0,Array.IndexOf(visibleRows,old));
                    list.CurrentCell=list.Rows[index].Cells[0];
                    list.CurrentRow.Tag=visibleRows[index];
                    if(scroll>=0 && scroll<=index && index<scroll+Math.Max(1,list.DisplayedRowCount(false)))
                        list.FirstDisplayedScrollingRowIndex=scroll;
                }
                list.Invalidate();
            }finally{list.ResumeLayout();updating=false;}
            var notes=book.Notes.Concat(source==null?new string[0]:source.Notes.ToArray()).ToArray();
            export.Enabled=list.RowCount>0;
            status.Text=notes.Length>0?"读取受限 "+notes.Length+" 项    "+notes[0]:
                Interfaces?"只读核对，不修改原理图和源表。双击针脚或结果定位。":
                "只读    双击定位图纸，Ctrl+F 查找。传递关系以 EPLAN 的对应连接点为准。";
            status.ForeColor=notes.Length>0?PluginTheme.Warning:PluginTheme.Secondary;
            tips.SetToolTip(status,String.Join("\r\n",notes.Take(10)));
            tips.SetToolTip(summary,summary.Text);
            ShowDetails();
        }
        static string EndType(CircuitStep s,bool through){
            if(s.To==null)return "缺端点";
            if(s.Seen)return "汇合或回路";
            int ways=through?s.To.Ways:s.To.Wires.Count;
            if(through && s.Wire==null && s.To.Wires.Count==0 && s.To.SameJunction(s.From))
                return s.To.OtherSide?"另侧已用":"空闲端";
            if(ways>2)return "分支";
            if(ways<=1)return ways==0 || s.To.Wires.Count==0?"空闲端":"终点";
            return s.To.Terminal?"端子":s.To.Connector?"连接器":"继续";
        }
        string[] StepReport(CircuitStep s){
            var w=s.Wire;
            return new[]{((Contact)Current).Label,s.Depth.ToString(),s.Summary,s.From.Label,s.To==null?"":s.To.Label,
                s.To==null?"":s.To.Page,w==null?"":w.Signal,w==null?"":w.Potential,w==null?"":w.CableCore,
                EndType(s,forward.Checked),w==null?"EPLAN 对应连接点":w.Text+" "+w.Issue};
        }
        DataGridViewRow Link(object item,params string[] values){
            var row=(DataGridViewRow)links.RowTemplate.Clone();row.CreateCells(links,values);row.Tag=item;return row;
        }
        void ShowDetails(){
            if(updating)return;
            updating=true;links.SuspendLayout();
            try{
                links.Rows.Clear();
                var match=Current as InterfaceMatch;var p=Current as Contact;
                if(match!=null){
                    bottom.Text=match.Row.Group+"    "+match.Row.Source+"    图纸候选 "+match.Pins.Length+" 个连接点";
                    if(match.Pins.Length>0)links.Rows.AddRange(match.Pins.Select(pin=>Link(pin,PinLine(pin))).ToArray());
                }else if(p!=null){
                    var steps=book.Trace(p,forward.Checked);
                    int pages=steps.Select(s=>s.To).Where(t=>t!=null).Concat(new[]{p}).Select(t=>t.Page).Where(t=>t!="").Distinct().Count();
                    int branches=steps.Select(s=>s.To).Concat(new[]{p}).Where(t=>t!=null && (forward.Checked?t.Ways:t.Wires.Count)>2)
                        .Select(t=>forward.Checked?t.Junction:t.Key).Distinct().Count();
                    bottom.Text=p.Label+"    "+steps.Count(s=>s.Wire!=null)+" 条连接    "+pages+" 页    "+
                        branches+" 处分支";
                    if(steps.Count>0)links.Rows.AddRange(steps.Select(s=>{
                        var w=s.Wire;
                        var row=Link(s,s.Depth.ToString(),s.Summary,RailView.Tag(s.From.Label,true),s.To==null?"":RailView.Tag(s.To.Label,true),
                            s.To==null?"":s.To.Page,w==null?"":w.Signal+" "+w.Potential,w==null?"":w.CableCore,EndType(s,forward.Checked));
                        row.Cells[2].ToolTipText=s.From.Label;row.Cells[3].ToolTipText=s.To==null?"":s.To.Label;
                        if(s.Wire==null)row.Cells[1].Style.ForeColor=PluginTheme.Secondary;
                        if(s.Seen || s.To==null)row.Cells[7].Style.ForeColor=PluginTheme.Warning;
                        return row;
                    }).ToArray());
                }else bottom.Text=Interfaces?"图纸候选针脚":"连接明细";
            }finally{links.ResumeLayout();updating=false;}
            detail.Enabled=links.RowCount>0;back.Enabled=history.Count>0;
            tips.SetToolTip(bottom,bottom.Text);Describe();
        }
        Contact Destination {
            get{
                var step=Selected as CircuitStep;
                return step!=null?step.To:Selected as Contact;
            }
        }
        static string ContactText(Contact p){
            return p.Label+"    "+p.Page+"    "+p.Caption+"    "+p.State+"    已接 / 上限 "+Limit(p)+"    "+p.Signal+
                (p.Potential==""?"":"    电位 "+p.Potential)+
                (p.DirectionRaw==""?"":"    "+p.DirectionRaw)+"    "+p.Kind+"    #"+p.Key;
        }
        void Describe(){
            if(updating)return;
            var p=Current as Contact;var row=Current as InterfaceMatch;var dest=Destination;
            next.Enabled=dest!=null || mode==CircuitMode.Pins && p!=null;
            jump.Enabled=open!=null && (Points(true).Any() || Points(false).Any() || HasDeferredPoint(Selected as CircuitStep));
            if(p!=null){
                info.Text=ContactText(p);
                var step=Selected as CircuitStep;
                if(step!=null){
                    var w=step.Wire;
                    info.AppendText("\r\n"+step.From.Label+" → "+(dest==null?"缺少图纸端点":dest.Label)+"    "+
                        (w==null?"EPLAN 电位传递，需核对开关实际状态。":w.Code+"  "+w.CableCore+"  "+w.Text+"  "+w.Issue));
                    if(dest!=null)info.AppendText("\r\n"+ContactText(dest));
                }else info.AppendText("\r\n当前追踪范围内没有后续连接。");
            }else if(row!=null){
                var r=row.Row;
                info.Text=r.Address+"    "+r.Description+"    "+r.Spec+"    "+r.Note+"\r\n"+
                    (row.Pass?"所提供的核对项相符":row.Detail)+(dest!=null?"\r\n"+ContactText(dest):"");
            }else info.Text=Interfaces && source==null?
                "支持 XLSX、CSV、TSV。表头可用「接口代号、插头、针脚、信号、电位、方向、对端接口、对端插头、对端针脚」。\r\n"+
                "也支持并列的「发送柜接口、规格、接口代号、说明」等多组列。无针脚或方向依据时会提示资料不足。":
                book.Pins.Count==0?"工程中没有读取到多线原理图连接点。":"当前没有匹配项，请清空查找或调整筛选。";
            info.SelectionStart=0;info.ScrollToCaret();
        }
        bool HasDeferredPoint(CircuitStep step){
            return modelLocations!=null && step!=null && step.Wire!=null && !String.IsNullOrEmpty(step.Wire.LocationKey);
        }
        IEnumerable<JumpTarget> Points(bool below,bool resolve=false){
            var p=Current as Contact;var row=Current as InterfaceMatch;
            var step=below?Selected as CircuitStep:null;
            var dest=below?Destination:null;
            if(step!=null){
                if(step.To!=null && step.To.Target!=null)yield return step.To.Target;
                if(step.From.Target!=null)yield return step.From.Target;
                if(step.Wire!=null)foreach(var point in step.Wire.Places)if(point!=null)yield return point;
                if(resolve && HasDeferredPoint(step))foreach(var point in modelLocations(step.Wire))yield return point;
                yield break;
            }
            if(dest!=null && dest.Target!=null)yield return dest.Target;
            else if(p!=null && p.Target!=null)yield return p.Target;
            else if(row!=null)foreach(var t in row.Pins)if(t.Target!=null)yield return t.Target;
        }
        void Go(bool below){
            if(open==null)return;
            Navigation.Go(this,Points(below,true),open);
        }
        void SelectPin(Contact p){
            int index=Array.IndexOf(visibleRows,p);
            if(scope.SelectedIndex==0 && filter.SelectedIndex==0 && search.TextLength==0 && index>=0){
                list.CurrentCell=list.Rows[index].Cells[0];list.Focus();return;
            }
            updating=true;scope.SelectedIndex=0;filter.SelectedIndex=0;search.Clear();updating=false;
            RefreshRows(p);
            list.Focus();
        }
        void Follow(){
            var pin=Destination??Current as Contact;
            if(pin==null)return;
            if(mode!=CircuitMode.Trace){
                using(var dlg=new CircuitDialog(book,CircuitMode.Trace,open,pin,locations:modelLocations))
                    if(dlg.ShowDialog(this)==DialogResult.OK)DialogResult=DialogResult.OK;
                return;
            }
            if(Current==pin)return;
            if(Current!=null)history.Push((Contact)Current);
            SelectPin(pin);
        }
        internal InterfaceMatch[] Compare(InterfaceTable data,JobStatus job){
            job.Check();
            // Only publish an inventory after a successful comparison. A
            // cancelled import must leave the previous table and links intact.
            bool initial=loadInventory!=null;
            var snapshot=initial?loadInventory(job):book;
            job.Check();
            var index=inventory??new InterfaceIndex(snapshot,job.Check);
            int start=initial?87:10;
            var rows=new InterfaceMatch[data.Rows.Count];
            for(int i=0;i<rows.Length;i++){
                job.Check();
                if(i%32==0)job.Report("核对图纸接口  "+(i+1)+" / "+rows.Length,start+i*(99-start)/rows.Length);
                rows[i]=index.Check(data.Rows[i]);
            }
            job.Check();
            book=snapshot;inventory=index;loadInventory=null;
            job.Phase("接口比对");
            job.Report("已核对 "+rows.Length+" 条接口",100);
            return rows;
        }
        void Import(){
            using(var choose=new OpenFileDialog{Title="选择接口表",CheckFileExists=true,RestoreDirectory=true,
                Filter="接口表 (*.xlsx, *.csv, *.tsv)|*.xlsx;*.csv;*.tsv|Excel 工作簿|*.xlsx|分隔文本|*.csv;*.tsv"}){
                if(choose.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    string path=choose.FileName;
                    var result=CommandHost.Run("核对接口表",job=>{
                        job.Report("只读解析接口表",2);
                        var data=InterfaceTable.Load(path,job.Check);
                        job.Phase("读取接口表");
                        return Tuple.Create(data,Compare(data,job));
                    });
                    Use(result.Item1,result.Item2);
                }catch(OperationCanceledException){}
                catch(Exception ex){ToolUi.Notice(ex.Message,"接口表导入失败",this,true);}
            }
        }
        internal void Use(InterfaceTable data,InterfaceMatch[] results){
            source=data;comparisons=results;
            cache.Clear();lookup.Clear();updating=true;
            scope.Items.Clear();scope.Items.Add("所有分组");scope.Items.AddRange(data.Rows.Select(x=>x.Group).Distinct().ToArray());
            scope.SelectedIndex=0;filter.SelectedIndex=0;search.Clear();updating=false;
            tips.SetToolTip(top,source.File);
            RefreshRows();
        }
        void Save(bool lower){
            try{
                string title=Titles[(int)mode]+(lower?Interfaces?"_候选":"_路径":"");
                var grid=lower?links:list;
                var columns=Interfaces && !lower?MapHeaders:!Interfaces && lower?TraceHeaders:PinHeaders;
                var items=lower?links.Rows.Cast<DataGridViewRow>().Select(r=>r.Tag):visibleRows;
                var rows=items.Select(item=>item is InterfaceMatch?((InterfaceMatch)item).Export():
                    item is CircuitStep?StepReport((CircuitStep)item):PinReport((Contact)item));
                string path=ToolUi.SaveSheet(book.Path,book.Project,title,columns,rows);
                ToolUi.Notice(path,"已导出 "+grid.RowCount+" 行",this);
            }catch(Exception e){ToolUi.Notice(e.Message,"导出失败",this,true);}
        }
        protected override void Dispose(bool disposing){
            if(disposing)tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
