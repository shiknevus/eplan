using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZBPlugins.Mounting {
    internal static class RailView {
        internal static readonly Color Added=Color.FromArgb(65,218,173);
        internal static readonly Color Fixed=Color.FromArgb(125,133,143);
        // Put the identifying suffix at the left edge where a narrow
        // grid cannot truncate it. Always keep the full name in the model.
        internal static string Tag(string name,bool context=false) {
            if(String.IsNullOrEmpty(name))return "";
            int cut=name.IndexOf('-');
            if(cut<=0 || cut==name.Length-1 || (name[0]!='=' && name[0]!='+'))return name;
            return name.Substring(cut+1)+(context?"    "+name.Substring(0,cut):"");
        }
        internal static string Label(RailPart p) {
            if(p.Plate && !p.Pending)return Tag(p.Label)+"    ["+p.ObjectId+"]";
            return Tag(p.Label,true);
        }
        internal static TableLayoutPanel Rows(params int[] sizes) {
            var table=new TableLayoutPanel{ColumnCount=1,RowCount=sizes.Length,Margin=Padding.Empty,Dock=DockStyle.Fill};
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int h in sizes)table.RowStyles.Add(h>0?new RowStyle(SizeType.Absolute,h):new RowStyle(SizeType.Percent,-h));
            return table;
        }
        internal static TableLayoutPanel Line(params int[] widths) {
            var row=new TableLayoutPanel{ColumnCount=widths.Length,RowCount=1,Margin=Padding.Empty,Dock=DockStyle.Fill};
            row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach(int w in widths)row.ColumnStyles.Add(w>0?new ColumnStyle(SizeType.Absolute,w):new ColumnStyle(SizeType.Percent,-w));
            return row;
        }
        internal static Label Text(string caption) {
            return new Label{Text=caption,AutoEllipsis=true,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,
                Margin=new Padding(2,0,2,0),Dock=DockStyle.Fill};
        }
        internal static Label Heading(string text) {
            var label=Text(text);
            label.Padding=new Padding(7,0,4,0);
            label.BackColor=PluginTheme.Tabs;label.Margin=Padding.Empty;
            return label;
        }
        internal static PluginCombo Choice(params string[] values) {
            var c=new PluginCombo{Dock=DockStyle.Fill,Margin=new Padding(1,4,5,2),DropDownWidth=230};
            if(values.Length>0){c.Items.AddRange(values);c.SelectedIndex=0;}
            return c;
        }
        internal static TextBox Field(string value="") {
            return new TextBox{Dock=DockStyle.Fill,Text=value,Margin=new Padding(1,4,5,2)};
        }
        internal static Button Small(string label) {
            var button=ToolUi.Btn(label);
            button.Margin=new Padding(2,2,1,2);button.Padding=Padding.Empty;
            button.MinimumSize=Size.Empty;button.AutoSize=false;button.Dock=DockStyle.Fill;
            return button;
        }
        internal static DataGridView Table(string[] columns,params int[] widths) {
            var t=ToolUi.Table(columns,false);
            t.Margin=Padding.Empty;t.MultiSelect=false;
            t.ColumnHeadersDefaultCellStyle.WrapMode=DataGridViewTriState.False;
            for(int i=0;i<widths.Length;i++){
                var col=t.Columns[i];
                if(widths[i]>0){
                    col.MinimumWidth=Math.Min(56,widths[i]);col.AutoSizeMode=DataGridViewAutoSizeColumnMode.None;col.Width=widths[i];
                }else{
                    col.MinimumWidth=80;col.FillWeight=-widths[i];
                }
            }
            return t;
        }
        internal static void Export(Form owner,RailBook book,string title,string[] header,IEnumerable<string[]> rows) {
            try{
                string file=ToolUi.SaveSheet(book.Path,book.Project,title+"_"+book.Space,header,rows);
                ToolUi.Notice("已导出到\r\n"+file,title,owner);
            }catch(Exception e){ToolUi.Notice(e.Message,title,owner,true);}
        }
        internal static string Pin(WireEnd end) {
            return end.Label+"    "+(String.IsNullOrEmpty(end.Position)?"坐标未记录":"("+end.Position+") mm");
        }
    }

    // All marks use the same start-to-end coordinate as the numeric fields.
    internal sealed class RailStrip:Control {
        internal RailLine Line;
        internal RailPlan Plan;
        internal Action<double> Pick;
        internal string Hint;
        internal Action<string> Hover;
        internal RailStrip() {
            Dock=DockStyle.Fill;Margin=Padding.Empty;
            SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.AllPaintingInWmPaint,true);
            BackColor=PluginTheme.Header;Cursor=Cursors.Cross;
        }
        internal double Position(int x) {
            double t=Math.Max(0,Math.Min(1,(x-10.0)/Math.Max(1,Width-20)));
            return (Line.StartsAtRight?1-t:t)*Line.Length;
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left && Line!=null && Line.Length>0 && Pick!=null)Pick(Position(e.X));
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if(Hover!=null)Hover(Hint);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(Line==null || Line.Length<=0 || Hover==null)return;
            double pos=Position(e.X);
            var old=Line.Obstacles.FirstOrDefault(x=>x.Left<=pos && pos<=x.Right);
            var proposed=Plan!=null && Plan.Ready?Plan.Items.FirstOrDefault(x=>x.Start<=pos && pos<=x.End):null;
            Hover(RailPlan.Mm(pos)+" mm    "+(proposed!=null?"预览  "+proposed.Part.Name:old==null?"空位":"原位置  "+old.Name)+
                "    单击指定起点");
        }
        int Pixel(double x){
            double t=Math.Max(0,Math.Min(1,x/Line.Length));
            return 10+(int)Math.Round((Width-20)*(Line.StartsAtRight?1-t:t));
        }
        void Bar(Graphics g,double left,double right,int y,int h,Color color){
            int x=Pixel(left);int end=Pixel(right);
            using(var brush=new SolidBrush(color))g.FillRectangle(brush,Math.Min(x,end),y,Math.Max(1,Math.Abs(end-x)-1),h);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if(Line==null || Line.Length<=0 || Width<=30)return;
            var g=e.Graphics;
            int h=Math.Max(8,(Height-Font.Height-12)/2);
            int y=5;
            using(var brush=new SolidBrush(PluginTheme.Pane))g.FillRectangle(brush,10,y,Width-20,h*2+2);
            var marks=Plan==null || !Plan.Ready?new RailChange[0]:Plan.Items.ToArray();
            var removed=new HashSet<string>(marks.Select(x=>x.Part.Key));
            foreach(var x in Line.Obstacles) {
                Bar(g,x.Left,x.Right,y,h,RailView.Fixed);
                if(!removed.Contains(x.Key))Bar(g,x.Left,x.Right,y+h+2,h,RailView.Fixed);
            }
            foreach(var x in marks)
                Bar(g,x.Start,x.End,y+h+2,h,x.Part.Pending?RailView.Added:x.Reason!=""?PluginTheme.Warning:PluginTheme.Accent);
            double ideal=Line.Length/Math.Max(1,(Width-20)/100);
            double unit=Math.Pow(10,Math.Floor(Math.Log10(ideal)));
            double tick=new[]{1,2,5,10}.First(scale=>scale*unit>=ideal-.00001)*unit;
            int n=Math.Max(1,(int)Math.Floor((Line.Length-.8*tick)/tick)+1);
            for(int i=0;i<=n;i++) {
                double v=i==n?Line.Length:i*tick;
                string label=RailPlan.Mm(v)+(i==n?" mm":"");
                int w=TextRenderer.MeasureText(g,label,Font).Width;
                int x=Math.Min(Width-w-6,Math.Max(6,Pixel(v)-w/2));
                using(var pen=new Pen(PluginTheme.Edge))g.DrawLine(pen,Pixel(v),y,Pixel(v),y+2*h+3);
                TextRenderer.DrawText(g,label,Font,new Point(x,y+2*h+4),PluginTheme.Secondary);
            }
        }
    }
}
