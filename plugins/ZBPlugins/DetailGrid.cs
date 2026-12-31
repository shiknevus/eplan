using System;
using System.Collections.Generic;
using System.Linq;

namespace ZBPlugins {
    // A hand-drawn table is editable only if each border is an unambiguous
    // continuous line. Column widths and row heights come from the drawing.
    internal sealed class DetailGrid {
        internal double[] X,Y;
        internal int Count {get{return Y.Length-2;}}
        internal int Columns {get{return X.Length-1;}}
        internal double Width {get{return X.Last()-X[0];}}
        internal double MidX(int column){return (X[column]+X[column+1])/2;}
        internal double MidY(int row){return (Y[row]+Y[row+1])/2;}
        internal bool Contains(int column,int row,double x,double y) {
            return X[column]<x && x<X[column+1] && Y[row+1]<y && y<Y[row];
        }
        internal static DetailGrid Create(double x,double y,double[] widths,double height,int count) {
            if(widths==null || widths.Length<2 || widths.Any(w=>!(w>1 && w<100000)) ||
               !(height>1 && height<100000) || count<1 || count>10000 || !(x>=0 && y>=0 && x<1000000 && y<1000000))
                throw new ArgumentException("请设置至少两列，输入有效的列宽、行高和起点。");
            var borders=new double[widths.Length+1];borders[0]=x;
            for(int i=0;i<widths.Length;i++)borders[i+1]=borders[i]+widths[i];
            return new DetailGrid{X=borders,
                Y=Enumerable.Range(0,count+2).Select(i=>y+(count+1-i)*height).ToArray()};
        }
        static bool Near(double a,double b){return Math.Abs(a-b)<0.06;}
        static bool Gaps(double[] values) {
            return Enumerable.Range(0,values.Length-1).All(i=>Math.Abs(values[i]-values[i+1])>0.12);
        }
        internal static IEnumerable<DetailGrid> Detect(IEnumerable<double[]> lines) {
            var segments=lines.Select(a=>new{Left=Math.Min(a[0],a[2]),Right=Math.Max(a[0],a[2]),
                Bottom=Math.Min(a[1],a[3]),Top=Math.Max(a[1],a[3])}).ToList();
            var vertical=segments.Where(s=>Near(s.Left,s.Right) && s.Top-s.Bottom>1).ToList();
            var horizontal=segments.Where(s=>Near(s.Top,s.Bottom) && s.Right-s.Left>1).ToList();
            foreach(var top in horizontal) {
                var edges=vertical.Where(s=>Near(s.Top,top.Top) && s.Left>=top.Left-0.06 && s.Left<=top.Right+0.06)
                    .OrderBy(s=>s.Left).ToArray();
                if(edges.Length<3 || !Near(edges[0].Left,top.Left) || !Near(edges.Last().Left,top.Right) ||
                    !edges.All(s=>Near(s.Bottom,edges[0].Bottom)))continue;
                double bottom=edges[0].Bottom;
                var y=horizontal.Where(s=>Near(s.Left,top.Left) && Near(s.Right,top.Right) &&
                    s.Top>=bottom-0.06 && s.Top<=top.Top+0.06).Select(s=>s.Top).OrderByDescending(v=>v).ToArray();
                var x=edges.Select(s=>s.Left).ToArray();
                if(y.Length<3 || !Near(y.Last(),bottom) || !Gaps(y) || !Gaps(x))continue;
                // A partial divider can indicate a merged cell or another table.
                if(horizontal.Any(s=>s.Top<top.Top-0.06 && s.Top>bottom+0.06 && s.Right>top.Left+0.06 &&
                    s.Left<top.Right-0.06 && (!Near(s.Left,top.Left) || !Near(s.Right,top.Right))))continue;
                if(vertical.Any(s=>s.Left>top.Left+0.06 && s.Left<top.Right-0.06 && s.Top>bottom+0.06 &&
                    s.Bottom<top.Top-0.06 && (!Near(s.Bottom,bottom) || !Near(s.Top,top.Top))))continue;
                yield return new DetailGrid{X=x,Y=y};
            }
        }
        internal enum Field {Unknown,Location,Tag,Description,Part,Variant,Order,Quantity}
        static readonly Dictionary<Field,string[]> Roles=new Dictionary<Field,string[]> {
            {Field.Location,new[]{"安装位置","位置","安装地点","布局空间","Location","Installation site","Installation space","Mounting location"}},
            {Field.Tag,new[]{"设备标识","设备标识符","位号","设备位号","Device tag","Tag","DT","Device ID"}},
            {Field.Description,new[]{"元件名称","部件名称","名称","描述","Description","Component","Part name","Designation"}},
            {Field.Part,new[]{"部件编号","部件号","物料编号","物料号","Part","Part number","Part no.","Article number"}},
            {Field.Variant,new[]{"变型","变体","Variant","Part variant"}},
            {Field.Order,new[]{"订货号","订货编号","Order number","Order no."}},
            {Field.Quantity,new[]{"数量","用量","Quantity","Qty","Qty."}}
        };
        internal static Field[] HeaderFields(string[] headers,bool explicitHeader=false) {
            if(headers==null || headers.Length<2 || headers.Any(String.IsNullOrWhiteSpace) ||
                headers.Select(s=>s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=headers.Length)return null;
            var fields=headers.Select(h=>Roles.FirstOrDefault(k=>k.Value.Contains(h.Trim(),StringComparer.OrdinalIgnoreCase)).Key).ToArray();
            var known=fields.Where(f=>f!=Field.Unknown).ToArray();
            if(known.Distinct().Count()!=known.Length)return null;
            if(!explicitHeader && (known.Length<2 || !(known.Contains(Field.Tag) || known.Contains(Field.Part))))return null;
            return fields;
        }
    }
}
