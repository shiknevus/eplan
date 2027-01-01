using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace ZBPlugins {
    internal sealed class AuditDialog : PluginForm {
        static readonly Color Ink=PluginTheme.Ink;
        static readonly Color Muted=PluginTheme.Secondary;
        static readonly Color Blue=PluginTheme.Accent;
        static readonly string[] Sections={"待核对","未比对","核查统计"};
        readonly AuditReport report;
        readonly Font body,heading,emphasis,small;
        readonly float scale;
        readonly Button[] tabs=new Button[Sections.Length];
        readonly TextBox search=new TextBox {Name="Search",AccessibleName="搜索当前分类",BorderStyle=BorderStyle.None};
        readonly Label detailTitle,advice,status,empty;
        readonly Button clear,copyDetails,locate;
        readonly Action<JumpTarget> open;
        readonly ToolTip tip=new PluginTip();
        readonly Timer confirmation=new Timer {Interval=2500};
        readonly DataGridView main,detail;
        Match displayed;
        readonly SplitContainer split;
        AuditSection current;
        bool loading;
        bool adjusting;
        bool compact;
        bool dragged;
        sealed class Match {
            internal AuditGroup Group;
            internal string[][] Rows;
        }

        int Px(double size){return (int)Math.Round(size*scale);}
        Padding Pad(int x,int y){return new Padding(Px(x),Px(y),Px(x),Px(y));}
        Label Caption(string text,Font font,Color color) {
            return new Label {AutoEllipsis=true,Text=text,UseMnemonic=false,Font=font,ForeColor=color,
                TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty,Dock=DockStyle.Fill};
        }
        Button ActionButton(string text,int width,bool primary=false) {
            var button=new PluginButton {Text=text,Size=new Size(Px(width),Px(29)),
                Margin=Padding.Empty,Font=body};
            PluginTheme.StyleButton(button,primary);
            return button;
        }
        DataGridView Table(string name,bool list) {
            var grid=new PluginGrid {
                Name=name,AccessibleName=list?"核查分组":"所选分组明细",Dock=DockStyle.Fill,Margin=Padding.Empty,
                ReadOnly=true,MultiSelect=!list,SelectionMode=DataGridViewSelectionMode.FullRowSelect,
                AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,
                RowHeadersVisible=false,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight=Px(25),Font=body,
                ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText
            };
            grid.RowTemplate.Height=Px(25);
            grid.RowTemplate.MinimumHeight=Px(25);
            grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle {
                Font=body,Padding=Pad(5,0),Alignment=DataGridViewContentAlignment.MiddleLeft,
                WrapMode=DataGridViewTriState.False
            };
            grid.DefaultCellStyle=new DataGridViewCellStyle {
                Font=body,Padding=Pad(5,1),Alignment=DataGridViewContentAlignment.MiddleLeft,
                WrapMode=list?DataGridViewTriState.False:DataGridViewTriState.True
            };
            PluginTheme.StyleTable(grid);
            if(!list)grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
            return grid;
        }
        void Column(DataGridView grid,string name,float weight,int minimum) {
            grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText=name,FillWeight=weight,
                MinimumWidth=Px(minimum),SortMode=DataGridViewColumnSortMode.NotSortable});
        }

        internal AuditDialog(AuditReport snapshot,Action<JumpTarget> navigate=null) {
            report=snapshot;
            open=navigate;
            Text=ToolUi.Caption("项目核查",report.ProjectName,"只读");
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;
            var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
            float dpi;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))dpi=g.DpiX/96f;
            // Keep both panes usable when the desktop is small and scaling
            // is high. Size fonts and controls in the same pixel coordinate space.
            scale=Math.Max(1f,Math.Min(dpi,Math.Min(screen.Width/830f,screen.Height/590f)));
            body=PluginTheme.PixelFont(PluginTheme.BodySize,scale);
            heading=PluginTheme.PixelFont(14f,scale,FontStyle.Bold);
            emphasis=new Font(body,FontStyle.Bold);
            small=PluginTheme.PixelFont(38f/3f,scale);
            Font=body;
            int width=Math.Min(Px(1040),screen.Width-Px(48));
            int height=Math.Min(Px(720),screen.Height-Px(80));
            MinimumSize=new Size(Math.Min(width,Px(780)),Math.Min(height,Px(560)));
            ClientSize=new Size(width,height);
            SuspendLayout();

            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=Pad(10,0)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(40)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(34)));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Px(46)));
            Controls.Add(layout);
            var header=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            var title=Caption(ToolUi.Caption("项目核查",snapshot.ProjectName),heading,Ink);
            tip.SetToolTip(title,snapshot.ProjectPath);
            var stats=Caption(snapshot.Pages+" 页     "+snapshot.Books+" 册     "+snapshot.Views+" 个模型视图     "+snapshot.Pairs+" 对同号连接",body,Muted);
            stats.Dock=DockStyle.Right;
            stats.Width=TextRenderer.MeasureText(stats.Text,body).Width+Px(10);
            stats.TextAlign=ContentAlignment.MiddleRight;
            header.Controls.Add(title);header.Controls.Add(stats);
            layout.Controls.Add(header,0,0);

            var nav=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=PluginTheme.Tabs};
            int left=0;
            for(int i=0;i<tabs.Length;i++){
                var tab=(AuditSection)i;
                int count=snapshot.Groups.Count(x=>x.Section==tab);
                var button=ActionButton(Sections[i]+"  "+count,Math.Max(116,92+count.ToString().Length*10));
                tabs[i]=button;
                button.Name=tab.ToString();
                button.Location=new Point(left,0);
                button.Height=Px(33);
                button.FlatAppearance.BorderSize=0;
                button.Click+=(s,e)=>SelectTab(tab);
                button.Paint+=(s,e)=>{
                    if(current==tab)using(var brush=new SolidBrush(Blue))
                        e.Graphics.FillRectangle(brush,0,button.Height-Px(3),button.Width,Px(3));
                };
                nav.Controls.Add(button);
                left+=button.Width+Px(4);
            }
            var filter=new Panel {Dock=DockStyle.Right,Width=Px(308)};
            var find=Caption("搜索",body,Muted);
            find.Dock=DockStyle.Left;find.Width=Px(44);
            clear=ActionButton("清空",57);
            clear.FlatAppearance.BorderSize=0;clear.UseCompatibleTextRendering=true;
            clear.Click+=(s,e)=>{search.Clear();search.Focus();};
            var box=new Panel {BackColor=PluginTheme.Field,Location=new Point(Px(45),Px(4)),Size=new Size(Px(200),Px(25))};
            clear.SetBounds(Px(251),box.Top,clear.Width,box.Height);
            box.Paint+=(s,e)=>ControlPaint.DrawBorder(e.Graphics,box.ClientRectangle,search.Focused?Blue:PluginTheme.Edge,ButtonBorderStyle.Solid);
            search.Font=body;
            search.SetBounds(Px(9),(box.Height-search.PreferredHeight)/2,box.Width-Px(18),search.PreferredHeight);
            search.Enter+=(s,e)=>box.Invalidate();
            search.Leave+=(s,e)=>box.Invalidate();
            tip.SetToolTip(search,"Ctrl+F 在当前分类中查找。优先匹配完整线号或视图编号。");
            box.Controls.Add(search);
            filter.Controls.AddRange(new Control[]{find,box,clear});
            nav.Controls.Add(filter);
            layout.Controls.Add(nav,0,1);

            split=new PaneSplit("AuditTables",Orientation.Horizontal,40,Px(78),Px(152)){
                Size=new Size(width,height-Px(120)),SplitterWidth=Px(9),FixedPanel=FixedPanel.Panel1};
            tip.SetToolTip(split,"拖动改变分组和明细的高度，双击恢复自动布局。");
            ((PaneSplit)split).ResetByUser+=()=>{dragged=false;FitList();};
            split.Panel1.BackColor=PluginTheme.Pane;split.Panel2.BackColor=PluginTheme.Pane;
            main=Table("Groups",true);
            Column(main,"分类",13,95);Column(main,"核查项",28,155);
            Column(main,"范围",43,150);Column(main,"数量",16,100);
            main.Columns[1].DefaultCellStyle.Font=emphasis;
            main.Columns[3].DefaultCellStyle.ForeColor=Blue;
            main.Columns[3].DefaultCellStyle.SelectionForeColor=Ink;
            main.CellPainting+=(s,e)=>{
                if(e.ColumnIndex!=0 || e.RowIndex<0 || !main.Rows[e.RowIndex].Selected)return;
                e.Paint(e.CellBounds,e.PaintParts);
                using(var brush=new SolidBrush(Blue))e.Graphics.FillRectangle(brush,e.CellBounds.Left,e.CellBounds.Top,Px(3),e.CellBounds.Height);
                e.Handled=true;
            };
            empty=Caption("",body,Muted);empty.TextAlign=ContentAlignment.MiddleCenter;
            split.Panel1.Controls.Add(main);split.Panel1.Controls.Add(empty);
            detail=Table("Rows",false);
            detail.VirtualMode=true;
            detail.CellValueNeeded+=(s,e)=>{
                if(displayed!=null && e.RowIndex>=0 && e.RowIndex<displayed.Rows.Length && e.ColumnIndex>=0)
                    e.Value=displayed.Rows[e.RowIndex][e.ColumnIndex];
            };
            var info=new Panel {Dock=DockStyle.Top,Height=Px(59),BackColor=PluginTheme.Window};
            detailTitle=Caption("",emphasis,Ink);
            advice=Caption("",body,Muted);
            copyDetails=ActionButton("复制明细",102);
            copyDetails.Name="CopyDetails";
            copyDetails.Click+=(s,e)=>CopyRows();
            locate=ActionButton("定位",88,true);
            locate.Name="Locate";
            locate.Click+=(s,e)=>Locate(detail.CurrentRow);
            info.Controls.AddRange(new Control[]{detailTitle,advice,locate,copyDetails});
            detailTitle.Dock=advice.Dock=DockStyle.None;
            info.Resize+=(s,e)=>{
                detailTitle.SetBounds(0,Px(3),Math.Max(0,info.Width-Px(212)),Px(28));
                advice.SetBounds(0,Px(33),info.Width,Px(25));
                copyDetails.SetBounds(info.Width-Px(102),Px(5),Px(102),Px(28));
                locate.SetBounds(copyDetails.Left-Px(96),Px(5),Px(88),Px(28));
            };
            split.Panel2.Controls.Add(detail);split.Panel2.Controls.Add(info);
            layout.Controls.Add(split,0,2);

            var footer=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
            var close=ActionButton("关闭",94,true);
            close.DialogResult=DialogResult.Cancel;
            CancelButton=close;
            var copy=ActionButton("复制完整报告",146);
            copy.Name="CopyAll";
            copy.Click+=(s,e)=>Copy(report.PlainText,"已复制完整报告");
            status=Caption("",small,Muted);
            ResetStatus();
            confirmation.Tick+=(s,e)=>ResetStatus();
            footer.Controls.AddRange(new Control[]{status,copy,close});
            status.Dock=DockStyle.None;
            footer.Resize+=(s,e)=>{
                close.Location=new Point(footer.Width-close.Width,Px(8));
                copy.Location=new Point(close.Left-Px(10)-copy.Width,Px(8));
                status.SetBounds(0,0,Math.Max(0,copy.Left-Px(12)),footer.Height);
            };
            layout.Controls.Add(footer,0,3);
            split.SplitterMoving+=(s,e)=>{if(!adjusting)dragged=true;};
            // A fixed first panel can consume the detail area at smaller
            // window sizes. Recompute after WinForms finishes resizing it.
            EventHandler resize=(s,e)=>{
                if(WindowState==FormWindowState.Minimized || adjusting)return;
                bool smallWindow=ClientSize.Height<Px(670);
                if(compact!=smallWindow){
                    compact=smallWindow;
                    layout.RowStyles[0].Height=Px(compact?32:40);
                    layout.RowStyles[3].Height=Px(compact?42:46);
                }
                FitList();
            };
            main.CurrentCellChanged+=(s,e)=>ShowDetails();
            Navigation.OnActivate(detail,Locate);
            Navigation.OnActivate(main,row=>{
                if(detail.Rows.Count==1)Locate(detail.Rows[0]);
                else if(detail.Rows.Count>0)detail.Focus();
            });
            detail.CurrentCellChanged+=(s,e)=>UpdateLocation();
            search.TextChanged+=(s,e)=>{if(!loading)RefreshList();};
            Shown+=resize;
            Resize+=resize;
            ResumeLayout(true);
            SelectTab(AuditSection.Review);
        }

        void SelectTab(AuditSection tab) {
            current=tab;
            for(int i=0;i<tabs.Length;i++){
                bool active=i==(int)tab;
                tabs[i].Font=active?emphasis:body;
                tabs[i].ForeColor=active?Blue:Muted;
                tabs[i].BackColor=active?PluginTheme.Divider:PluginTheme.Tabs;
                tabs[i].Invalidate();
            }
            loading=true;
            search.Clear();
            loading=false;
            dragged=false;
            RefreshList();
        }
        void FitList() {
            if(adjusting || split.Panel2Collapsed)return;
            int free=split.Height-split.SplitterWidth;
            if(dragged && free-split.SplitterDistance>=split.Panel2MinSize)return;
            int bottom=Px(59)+detail.ColumnHeadersHeight+3*detail.RowTemplate.Height;
            int maximum=Math.Min(free-bottom+detail.RowTemplate.Height,Math.Max(free/2,free-bottom));
            // Avoid displaying half a group at the split bar.
            int complete=(maximum-main.ColumnHeadersHeight)/main.RowTemplate.Height;
            if(complete>0)maximum=main.ColumnHeadersHeight+complete*main.RowTemplate.Height;
            int wanted=main.ColumnHeadersHeight+main.RowTemplate.Height*main.Rows.Count+Px(1);
            if(maximum<split.Panel1MinSize)return;
            adjusting=true;
            try {split.SplitterDistance=Math.Max(split.Panel1MinSize,Math.Min(maximum,wanted));}
            finally {adjusting=false;}
        }
        Match Selected {
            get {return main.CurrentRow==null?null:main.CurrentRow.Tag as Match;}
        }
        void RefreshList() {
            var query=search.Text.Trim();
            var previous=Selected;
            loading=true;
            try {
                main.Rows.Clear();
                clear.Enabled=search.Text.Length>0;
                clear.ForeColor=clear.Enabled?Blue:Muted;
                int selected=0;
                bool exact=report.ExactIdentifier(current,query);
                foreach(var group in report.Groups.Where(g=>g.Section==current)){
                    var rows=group.Match(query,exact).ToArray();
                    if(rows.Length==0)continue;
                    string count=rows.Length==group.Rows.Count?group.CountText:rows.Length+" / "+group.Rows.Count+" 行";
                    int n=main.Rows.Add(group.Area,group.Title,group.Scope,count);
                    main.Rows[n].Tag=new Match{Group=group,Rows=rows};
                    if(previous!=null && group==previous.Group)selected=n;
                }
                bool any=main.Rows.Count>0;
                main.Columns[3].HeaderText=current==AuditSection.Review?"数量":"结果";
                split.Panel2Collapsed=!any;
                empty.Visible=!any;main.Visible=any;
                if(any) {
                    main.CurrentCell=main.Rows[selected].Cells[0];
                    FitList();
                } else {
                    empty.Text=query.Length!=0?"当前分类中没有匹配的记录，请更换关键词或清空搜索。":
                        current==AuditSection.Review?"已核对的项目中未发现差异。请查看未比对项和核查统计。":
                        current==AuditSection.Limited?"没有跳过的比对项目。":"没有可显示的统计数据。";
                }
            } finally {loading=false;}
            ShowDetails();
        }
        void ShowDetails() {
            if(loading)return;
            var match=Selected;
            detail.SuspendLayout();
            try {
                displayed=null;
                detail.Rows.Clear();
                detail.Columns.Clear();
                if(match==null)return;
                var group=match.Group;
                detailTitle.Text=ToolUi.Caption(group.Title,match.Rows.Length==group.Rows.Count?group.CountText:"匹配 "+match.Rows.Length+" 行");
                advice.Text=group.Advice;
                tip.SetToolTip(advice,group.Advice);
                for(int i=0;i<group.Columns.Length;i++){
                    // Give page names and long part numbers a larger share of the row.
                    var values=match.Rows.Take(80).Select(r=>r[i]).Concat(new[]{group.Columns[i]});
                    int weight=values.Max(v=>v.Take(55).Sum(c=>c<128?1:2));
                    int minimum=Math.Max(98,group.Columns[i].Length*15+30);
                    Column(detail,group.Columns[i],Math.Min(48,Math.Max(13,weight+3)),minimum);
                }
                detail.Columns[0].DefaultCellStyle.Font=emphasis;
                displayed=match;
                detail.RowCount=match.Rows.Length;
                if(detail.Rows.Count>0)detail.CurrentCell=detail.Rows[0].Cells[0];
            } finally {detail.ResumeLayout();UpdateLocation();}
        }
        JumpTarget[] Points(DataGridViewRow row) {
            if(displayed==null || row==null || row.Index<0 || row.Index>=displayed.Rows.Length)return new JumpTarget[0];
            return displayed.Group.Targets(displayed.Rows[row.Index]);
        }
        void UpdateLocation() {
            int count=Points(detail.CurrentRow).Length;
            locate.Enabled=open!=null && count>0;
            locate.Text=count>1?"选择定位":"定位";
            tip.SetToolTip(locate,count==0?"此项没有对应的页面或图纸对象。":"双击明细或按 Enter 定位当前行。");
        }
        void Locate(DataGridViewRow row) {
            var points=Points(row);
            if(open==null || points.Length==0)return;
            Navigation.Go(this,points,open);
        }
        void ResetStatus() {
            confirmation.Stop();
            status.Text="双击明细或按 Enter 定位。只读核查，未更新视图、布线或重编号。";
            status.ForeColor=Muted;
        }
        void CopyRows() {
            var match=Selected;
            if(match==null)return;
            var output=new StringBuilder();
            output.AppendLine(String.Join("\t",match.Group.Columns));
            foreach(var row in match.Rows)output.AppendLine(String.Join("\t",row));
            Copy(output.ToString(),"已复制 "+match.Rows.Length+" 行明细");
        }
        void Copy(string text,string message) {
            try {
                Clipboard.SetText(text);
                status.Text=message;
                status.ForeColor=Blue;
            } catch(System.Runtime.InteropServices.ExternalException) {
                status.Text="无法访问剪贴板，请重试。";
                status.ForeColor=PluginTheme.Warning;
            }
            confirmation.Stop();confirmation.Start();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(keyData==(Keys.Control|Keys.F)){
                search.Focus();search.SelectAll();return true;
            }
            if(keyData==Keys.Escape && search.TextLength!=0){
                search.Clear();return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                confirmation.Dispose();tip.Dispose();
                heading.Dispose();emphasis.Dispose();small.Dispose();body.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
