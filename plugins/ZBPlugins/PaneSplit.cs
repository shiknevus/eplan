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
            SetStyle(ControlStyles.StandardDoubleClick|ControlStyles.ResizeRedraw,true);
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
            SplitterMoved+=(s,e)=>Invalidate();
        }
        int Span {get{return (Orientation==Orientation.Vertical?ClientSize.Width:ClientSize.Height)-SplitterWidth;}}
        void Hover(bool value){if(over==value)return;over=value;Invalidate(SplitterRectangle);}
        internal event Action ResetByUser;
        protected override void WndProc(ref Message m){
            // SplitContainer starts tracking again on a double click. Consume
            // the second down before capture, while the old grip is still here.
            if(m.Msg==0x203 && !Panel1Collapsed && !Panel2Collapsed){
                int point=unchecked((int)m.LParam.ToInt64());
                if(SplitterRectangle.Contains((short)point,(short)(point>>16))){
                    ResetSplit();
                    if(ResetByUser!=null)ResetByUser();
                    m.Result=IntPtr.Zero;return;
                }
            }
            base.WndProc(ref m);
        }
        internal void ResetSplit(){
            if(Span>=Panel1MinSize+Panel2MinSize)
                SplitterDistance=Math.Max(Panel1MinSize,Math.Min(Span-Panel2MinSize,Span*percent/100));
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if(Panel1Collapsed || Panel2Collapsed)return;
            var r=SplitterRectangle;
            if(r.IsEmpty)return;
            bool vertical=Orientation==Orientation.Vertical;
            int x=r.Left+r.Width/2,y=r.Top+r.Height/2;
            using(var brush=new SolidBrush(over?PluginTheme.Divider:PluginTheme.Window)){
                e.Graphics.FillRectangle(brush,r);
                brush.Color=over?PluginTheme.Accent:PluginTheme.Edge;
                if(vertical)e.Graphics.FillRectangle(brush,x,r.Top,1,r.Height);
                else e.Graphics.FillRectangle(brush,r.Left,y,r.Width,1);
                brush.Color=over?PluginTheme.Ink:PluginTheme.Accent;
                for(int i=-2;i<=2;i++){
                    if(vertical)e.Graphics.FillRectangle(brush,x-2,y-1+6*i,5,3);
                    else e.Graphics.FillRectangle(brush,x-1+6*i,y-2,3,5);
                }
            }
        }
    }

    // The anchor is valid only in one visible ordering. Never let a range
    // gesture select hidden rows or carry across a search or filter change.
    internal sealed class CheckRange {
        int anchor=-1;
        bool value;
        internal void Reset(){anchor=-1;}
        internal void Apply(int index,bool extend,bool isChecked,Action<int,bool> set){
            if(!extend || anchor<0 || index==anchor){
                anchor=index;value=!isChecked;
            }
            int step=index>=anchor?1:-1;
            for(int pos=anchor;;pos+=step){
                set(pos,value);
                if(pos==index)return;
            }
        }
    }

    internal static class GridKeys {
        internal static void Find(Form owner,TextBox field,DataGridView target) {
            Find(owner,field,()=>target);
        }
        internal static void Find(Form owner,TextBox field,Func<DataGridView> target) {
            var plugin=owner as PluginForm;
            if(plugin!=null)plugin.SearchField=field;
            owner.KeyPreview=true;
            owner.KeyDown+=(s,e)=>{
                if(e.KeyData==(Keys.Control|Keys.F) && field.CanFocus){
                    e.SuppressKeyPress=true;field.Focus();field.SelectAll();
                }
            };
            field.KeyDown+=(s,e)=>{
                if(e.KeyData==Keys.Escape && field.TextLength>0){e.SuppressKeyPress=true;field.Clear();}
                else if((e.KeyData==Keys.Down || e.KeyData==Keys.Enter) && target().CurrentRow!=null) {
                    e.SuppressKeyPress=true;target().Focus();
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
