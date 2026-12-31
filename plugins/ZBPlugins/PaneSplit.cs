using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZBPlugins {
    // Native splitter capture, keyboard movement and DPI scaling. Only the
    // grip and double-click reset are custom. Never replace the scroll bar
    // inside a child grid, or overlay it with a transparent grab target.
    internal sealed class PaneSplit:SplitContainer {
        readonly int percent;
        bool over;
        internal PaneSplit(string id,Orientation direction,int initial,int first,int second) {
            Name=id;percent=initial;
            Dock=DockStyle.Fill;Margin=Padding.Empty;BorderStyle=BorderStyle.None;
            Orientation=direction;
            Size=new Size(Math.Max(1340,first+second+16),Math.Max(740,first+second+16));
            SplitterWidth=9;
            SplitterDistance=Math.Max(first,Math.Min(Span-second,Span*percent/100));
            Panel1MinSize=first;Panel2MinSize=second;
            BackColor=PluginTheme.Window;
            Panel1.BackColor=Panel2.BackColor=PluginTheme.Window;
            AccessibleName=direction==Orientation.Vertical?"调整左右区域宽度":"调整上下区域高度";
            AccessibleDescription="拖动分隔条调整大小，双击复位";
            MouseMove+=(s,e)=>Hover(SplitterRectangle.Contains(e.Location));
            MouseLeave+=(s,e)=>Hover(false);
            MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left && SplitterRectangle.Contains(e.Location))ResetSplit();};
            SplitterMoved+=(s,e)=>Invalidate();
        }
        int Span {get{return (Orientation==Orientation.Vertical?ClientSize.Width:ClientSize.Height)-SplitterWidth;}}
        void Hover(bool value){if(over==value)return;over=value;Invalidate(SplitterRectangle);}
        internal void ResetSplit(){
            if(Span>=Panel1MinSize+Panel2MinSize)
                SplitterDistance=Math.Max(Panel1MinSize,Math.Min(Span-Panel2MinSize,Span*percent/100));
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var r=SplitterRectangle;
            if(r.IsEmpty)return;
            bool vertical=Orientation==Orientation.Vertical;
            int x=r.Left+r.Width/2,y=r.Top+r.Height/2;
            using(var brush=new SolidBrush(over?PluginTheme.Divider:PluginTheme.Window)){
                e.Graphics.FillRectangle(brush,r);
                brush.Color=over?PluginTheme.Accent:PluginTheme.Edge;
                if(vertical)e.Graphics.FillRectangle(brush,x,r.Top,1,r.Height);
                else e.Graphics.FillRectangle(brush,r.Left,y,r.Width,1);
                brush.Color=over?PluginTheme.Accent:PluginTheme.Muted;
                if(vertical)e.Graphics.FillRectangle(brush,x-1,y-18,3,36);
                else e.Graphics.FillRectangle(brush,x-18,y-1,36,3);
            }
        }
    }

    internal static class GridKeys {
        internal static void Find(Form owner,TextBox field,DataGridView target) {
            owner.KeyPreview=true;
            owner.KeyDown+=(s,e)=>{
                if(e.KeyData==(Keys.Control|Keys.F) && field.CanFocus){
                    e.SuppressKeyPress=true;field.Focus();field.SelectAll();
                }
            };
            field.KeyDown+=(s,e)=>{
                if(e.KeyData==Keys.Escape && field.TextLength>0){e.SuppressKeyPress=true;field.Clear();}
                else if((e.KeyData==Keys.Down || e.KeyData==Keys.Enter) && target.CurrentRow!=null) {
                    e.SuppressKeyPress=true;target.Focus();
                }
            };
        }
        internal static void Restore(DataGridView table,object selected,int top) {
            if(table.RowCount==0)return;
            if(selected!=null)foreach(DataGridViewRow row in table.Rows)
                if(Object.Equals(row.Tag,selected)){
                    table.CurrentCell=row.Cells[table.Columns[0].Visible?0:1];
                    if(top>=0 && top<=row.Index && row.Index<top+Math.Max(1,table.DisplayedRowCount(false)))
                        table.FirstDisplayedScrollingRowIndex=top;
                    return;
                }
        }
    }
}
