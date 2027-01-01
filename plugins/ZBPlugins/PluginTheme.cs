using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZBPlugins {
    // Keep styling local to our dialogs. Changing the process-wide visual style
    // would also change EPLAN and other add-ins.
    internal static class PluginTheme {
        internal const string Typeface="Microsoft YaHei UI";
        internal const float BodySize=13f;
        // Standard dialogs scale in points. The audit window already computes
        // its own pixel scale for compact, high-DPI screens.
        internal static Font BodyFont() {
            return new Font(Typeface,BodySize*72f/96f,FontStyle.Regular,GraphicsUnit.Point);
        }
        internal static Font PixelFont(float size,float scale,FontStyle style=FontStyle.Regular) {
            return new Font(Typeface,size*scale,style,GraphicsUnit.Pixel);
        }
        internal static readonly Color Window=Color.FromArgb(37,37,37);
        internal static readonly Color Tabs=Color.FromArgb(54,54,54);
        internal static readonly Color Pane=Color.FromArgb(48,48,48);
        internal static readonly Color Field=Color.FromArgb(48,48,48);
        internal static readonly Color Header=Color.FromArgb(28,28,28);
        internal static readonly Color Divider=Color.FromArgb(71,71,71);
        internal static readonly Color Edge=Color.FromArgb(104,104,104);
        internal static readonly Color Ink=Color.FromArgb(245,245,245);
        internal static readonly Color Secondary=Color.FromArgb(203,203,203);
        internal static readonly Color Muted=Color.FromArgb(166,166,166);
        internal static readonly Color Active=Color.FromArgb(0,110,183);
        internal static readonly Color Accent=Color.FromArgb(50,184,245);
        internal static readonly Color Warning=Color.FromArgb(255,192,112);

        // Obtain the small title-bar icon from the installed platform, including
        // when the managed add-in itself has been shadow-copied elsewhere.
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern uint ExtractIconEx(string file,int index,IntPtr large,out IntPtr small,uint count);
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);
        static Icon PlatformIcon() {
            string folder=Path.GetDirectoryName(typeof(Eplan.EplApi.Gui.RibbonBar).Assembly.Location);
            string path=Path.Combine(folder,"EPLAN.exe");
            if(!File.Exists(path))path=Application.ExecutablePath;
            IntPtr handle;
            if(!String.Equals(Path.GetFileName(path),"EPLAN.exe",StringComparison.OrdinalIgnoreCase) ||
                ExtractIconEx(path,0,IntPtr.Zero,out handle,1)!=1 || handle==IntPtr.Zero)return null;
            try {return (Icon)Icon.FromHandle(handle).Clone();}
            finally {DestroyIcon(handle);}
        }
        internal static readonly Lazy<Icon> TitleIcon=new Lazy<Icon>(PlatformIcon);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr handle,int property,ref int value,int size);
        [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr handle,string theme,string list);

        internal static void Caption(IntPtr handle) {
            // Older Windows versions ignore unsupported attributes.
            int dark=1,color=ColorTranslator.ToWin32(Color.FromArgb(12,12,12));
            DwmSetWindowAttribute(handle,20,ref dark,sizeof(int));
            DwmSetWindowAttribute(handle,35,ref color,sizeof(int));
        }
        internal static void StyleButton(Button button,bool primary=false) {
            button.FlatStyle=FlatStyle.Flat;
            button.UseVisualStyleBackColor=false;
            button.BackColor=Pane;
            button.ForeColor=Ink;
            button.FlatAppearance.BorderColor=primary?Edge:Divider;
            button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(0,126,199):Color.FromArgb(81,81,81);
            button.FlatAppearance.MouseDownBackColor=Color.FromArgb(0,86,146);
        }
        internal static void StyleTable(DataGridView grid) {
            grid.EnableHeadersVisualStyles=false;
            grid.BackgroundColor=Pane;
            grid.GridColor=Divider;
            grid.BorderStyle=BorderStyle.None;
            grid.CellBorderStyle=DataGridViewCellBorderStyle.Single;
            grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.Single;
            var header=grid.ColumnHeadersDefaultCellStyle;
            header.BackColor=header.SelectionBackColor=Header;
            header.ForeColor=header.SelectionForeColor=Ink;
            grid.ColumnHeadersDefaultCellStyle=header;
            var cells=grid.DefaultCellStyle;
            cells.BackColor=Pane;
            cells.ForeColor=Ink;
            cells.SelectionBackColor=Active;
            cells.SelectionForeColor=Color.White;
            grid.DefaultCellStyle=cells;
            grid.CellPainting+=CheckMark;
            grid.EditingControlShowing+=(s,e)=>{
                e.CellStyle.BackColor=Field;
                e.CellStyle.ForeColor=Ink;
            };
        }
        static void CheckMark(object sender,DataGridViewCellPaintingEventArgs e) {
            if(e.RowIndex<0 || e.ColumnIndex<0)return;
            var grid=(DataGridView)sender;
            if(!(grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn))return;
            e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|
                DataGridViewPaintParts.Border|DataGridViewPaintParts.Focus);
            int size=Math.Max(10,Math.Min(e.CellBounds.Height-6,grid.Font.Height-2));
            var rect=new Rectangle(e.CellBounds.X+(e.CellBounds.Width-size)/2,e.CellBounds.Y+(e.CellBounds.Height-size)/2,size,size);
            bool enabled=!grid[e.ColumnIndex,e.RowIndex].ReadOnly;
            bool check=Object.Equals(e.FormattedValue,true);
            using(var fill=new SolidBrush(check?Active:Field))
            using(var border=new Pen(enabled?Secondary:Divider)){
                e.Graphics.FillRectangle(fill,rect);
                e.Graphics.DrawRectangle(border,rect);
            }
            if(check)using(var pen=new Pen(Color.White,Math.Max(1.6f,size/7f)))
                e.Graphics.DrawLines(pen,new[]{new Point(rect.Left+size/5,rect.Top+size/2),
                    new Point(rect.Left+size*2/5,rect.Top+size*3/4),new Point(rect.Left+size*4/5,rect.Top+size/4)});
            e.Handled=true;
        }
        // Match buttons only within their own input row, after native borders and DPI scaling.
        static void AlignFieldButtons(Control parent) {
            var table=parent as TableLayoutPanel;
            var flow=parent as FlowLayoutPanel;
            if(table==null && (flow==null || flow.WrapContents || flow.FlowDirection!=FlowDirection.LeftToRight))return;
            var rows=parent.Controls.Cast<Control>().GroupBy(c=>table==null?0:table.GetPositionFromControl(c).Row);
            foreach(var row in rows) {
                if(row.Key<0)continue;
                var field=row.FirstOrDefault(c=>c is NumericUpDown || (c is TextBox && !((TextBox)c).Multiline));
                if(field==null)field=row.OfType<PluginCombo>().FirstOrDefault();
                if(field!=null)foreach(var button in row.OfType<PluginButton>())button.AlignTo(field);
            }
        }
        internal static void Inputs(Control parent) {
            foreach(Control c in parent.Controls) {
                var grid=c as DataGridView;
                if(grid!=null) {
                    grid.ColumnHeadersDefaultCellStyle.Font=grid.Font;
                    grid.RowHeadersDefaultCellStyle.Font=grid.Font;
                    grid.DefaultCellStyle.Font=grid.Font;
                }
                var combo=c as ComboBox;
                var text=c as TextBoxBase;
                var spin=c as NumericUpDown;
                if(combo!=null || text!=null || spin!=null) {
                    c.BackColor=Field;c.ForeColor=Ink;
                    if(text!=null && text.BorderStyle!=BorderStyle.None)text.BorderStyle=BorderStyle.FixedSingle;
                    if(combo!=null)combo.FlatStyle=FlatStyle.Flat;
                    if(spin!=null)spin.BorderStyle=BorderStyle.FixedSingle;
                }
                if(c is DataGridView || text!=null || spin!=null || c is ScrollBar || combo!=null) {
                    if(c.IsHandleCreated)SetWindowTheme(c.Handle,"DarkMode_Explorer",null);
                    c.HandleCreated+=(s,e)=>SetWindowTheme(c.Handle,"DarkMode_Explorer",null);
                }
                if(c.HasChildren && !(c is NumericUpDown))Inputs(c);
            }
            AlignFieldButtons(parent);
        }
    }

    internal sealed class PluginTip : ToolTip {
        const TextFormatFlags Flags=TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl;
        internal PluginTip() {
            OwnerDraw=true;
            Popup+=(s,e)=>{
                var c=e.AssociatedControl;
                if(c==null)return;
                var size=TextRenderer.MeasureText(GetToolTip(c),c.Font,new Size(c.Font.Height*32,0),Flags);
                e.ToolTipSize=new Size(size.Width+16,size.Height+12);
            };
            Draw+=(s,e)=>{
                var c=e.AssociatedControl;
                e.Graphics.Clear(PluginTheme.Pane);
                ControlPaint.DrawBorder(e.Graphics,e.Bounds,PluginTheme.Edge,ButtonBorderStyle.Solid);
                TextRenderer.DrawText(e.Graphics,e.ToolTipText,c==null?e.Font:c.Font,
                    Rectangle.Inflate(e.Bounds,-8,-6),PluginTheme.Ink,Flags);
            };
        }
    }

    internal sealed class PluginButton : Button {
        internal void AlignTo(Control field) {
            // The flat GDI renderer clips the lower strokes at single-line input height.
            UseCompatibleTextRendering=true;
            Margin=new Padding(Margin.Left,field.Margin.Top,Margin.Right,field.Margin.Bottom);
            MatchHeight(field.Height);
            field.SizeChanged+=(s,e)=>{if(Height!=field.Height)MatchHeight(field.Height);};
        }
        void MatchHeight(int height) {
            // Preserve auto-sized captions and column widths, including DockStyle.Fill.
            MinimumSize=new Size(MinimumSize.Width,height);
            MaximumSize=new Size(MaximumSize.Width,height);
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(Enabled){base.OnPaint(e);return;}
            e.Graphics.Clear(PluginTheme.Window);
            if(FlatAppearance.BorderSize!=0)
                ControlPaint.DrawBorder(e.Graphics,ClientRectangle,PluginTheme.Divider,ButtonBorderStyle.Solid);
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,PluginTheme.Muted,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }
    }

    // Let WinForms keep its keyboard, popup and selection behaviour. Its flat
    // drop-down button still paints in the Windows light colour by default.
    internal sealed class PluginGrid : DataGridView {
        internal PluginGrid(){
            DoubleBuffered=!SystemInformation.TerminalServerSession;
        }
    }
    internal sealed class PluginCheckBox : CheckBox {
        protected override void OnPaint(PaintEventArgs e) {
            using(var back=new SolidBrush(Parent==null?PluginTheme.Window:Parent.BackColor))
                e.Graphics.FillRectangle(back,ClientRectangle);
            int side=Math.Max(11,Font.Height-3);
            var box=new Rectangle(1,(Height-side)/2,side,side);
            var caption=new Rectangle(side+6,0,Math.Max(0,Width-side-6),Height);
            var color=Enabled?ForeColor:PluginTheme.Muted;
            using(var fill=new SolidBrush(Checked?PluginTheme.Active:PluginTheme.Field))
            using(var edge=new Pen(Focused?PluginTheme.Accent:Enabled?PluginTheme.Secondary:PluginTheme.Divider)) {
                e.Graphics.FillRectangle(fill,box);e.Graphics.DrawRectangle(edge,box);
            }
            if(Checked)using(var pen=new Pen(Color.White,Math.Max(1.6f,side/7f))) {
                e.Graphics.DrawLines(pen,new[]{new Point(box.Left+side/5,box.Top+side/2),
                    new Point(box.Left+side*2/5,box.Top+side*3/4),new Point(box.Left+side*4/5,box.Top+side/4)});
            }
            TextRenderer.DrawText(e.Graphics,Text,Font,caption,color,TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|
                TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
        }
    }

    internal sealed class PluginCombo : ComboBox {
        internal PluginCombo() {
            DropDownStyle=ComboBoxStyle.DropDownList;
            FlatStyle=FlatStyle.Flat;
        }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            const int Paint=0xF,PrintClient=0x318;
            if((m.Msg!=Paint && m.Msg!=PrintClient) || Width<24 || !IsHandleCreated)return;
            using(var g=m.Msg==PrintClient && m.WParam!=IntPtr.Zero?Graphics.FromHdc(m.WParam):CreateGraphics()) {
                int w=SystemInformation.VerticalScrollBarWidth;
                using(var bg=new SolidBrush(PluginTheme.Divider))
                    g.FillRectangle(bg,Width-w-1,1,w,Height-2);
                ControlPaint.DrawBorder(g,ClientRectangle,Focused?PluginTheme.Accent:PluginTheme.Edge,ButtonBorderStyle.Solid);
                int x=Width-1-w/2,y=Height/2;
                using(var arrow=new SolidBrush(PluginTheme.Secondary))
                    g.FillPolygon(arrow,new[]{new Point(x-4,y-2),new Point(x+4,y-2),new Point(x,y+2)});
            }
        }
    }

    internal class PluginForm : Form {
        readonly Font uiFont=PluginTheme.BodyFont();
        internal TextBox SearchField;
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
            // Esc is a dialog key. A text box KeyDown handler does not get it
            // when WinForms has already invoked the form's CancelButton.
            if(SearchField!=null && SearchField.CanFocus){
                if(keyData==(Keys.Control|Keys.F)){SearchField.Focus();SearchField.SelectAll();return true;}
                if(keyData==Keys.Escape && SearchField.TextLength>0){SearchField.Clear();SearchField.Focus();return true;}
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        internal PluginForm() {
            var icon=PluginTheme.TitleIcon.Value;
            ShowIcon=icon!=null;
            if(ShowIcon)Icon=icon;
            ShowInTaskbar=false;MinimizeBox=false;
            BackColor=PluginTheme.Window;ForeColor=PluginTheme.Ink;
            Font=uiFont;
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            PluginTheme.Caption(Handle);
        }
        protected override void OnLoad(EventArgs e) {
            var close=CancelButton as Button;
            if(close!=null)close.CausesValidation=false;
            PluginTheme.Inputs(this);
            var screen=Screen.FromControl(this).WorkingArea;
            if(WindowState==FormWindowState.Normal && (Width>screen.Width || Height>screen.Height)){
                MinimumSize=new Size(Math.Min(screen.Width,MinimumSize.Width),Math.Min(screen.Height,MinimumSize.Height));
                Size=new Size(Math.Min(screen.Width,Width),Math.Min(screen.Height,Height));
                CenterToScreen();
            }
            base.OnLoad(e);
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing)uiFont.Dispose();
        }
    }
}
