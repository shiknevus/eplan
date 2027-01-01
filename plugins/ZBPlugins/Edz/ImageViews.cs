using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal sealed class ImageView:Control {
        Bitmap picture;
        float zoom=1;
        PointF offset;
        PointF? mark;
        internal event Action<PointF,float> Pick;
        Point start;
        bool dragging;
        string message="";
        internal ImageView(){
            DoubleBuffered=true;ResizeRedraw=true;Dock=DockStyle.Fill;
            BackColor=PluginTheme.Pane;ForeColor=PluginTheme.Secondary;TabStop=true;
            MouseDown+=(s,e)=>{Focus();if(picture!=null && e.Button==MouseButtons.Left){start=e.Location;dragging=true;Capture=true;}};
            MouseMove+=(s,e)=>{
                if(!dragging || picture==null)return;
                offset.X+=e.X-start.X;offset.Y+=e.Y-start.Y;start=e.Location;Invalidate();
            };
            MouseCaptureChanged+=(s,e)=>dragging=false;
            MouseUp+=(s,e)=>{dragging=false;Capture=false;};
            MouseClick+=(s,e)=>{
                if(e.Button!=MouseButtons.Left || picture==null || Pick==null ||
                    Math.Abs(e.X-start.X)+Math.Abs(e.Y-start.Y)>4)return;
                float scale=ImageScale;
                if(scale<=0)return;
                Pick(new PointF((e.X-Width*.5f-offset.X)/scale+picture.Width*.5f,
                    (e.Y-Height*.5f-offset.Y)/scale+picture.Height*.5f),10/scale);
            };
            MouseWheel+=(s,e)=>ScaleAt(e.Delta>0?1.2f:1/1.2f,e.Location);
            DoubleClick+=(s,e)=>Fit();
        }
        internal static Bitmap Decode(byte[] data,int limit=2400) {
            if(data==null || !Review.LooksLikePicture(data))throw new InvalidDataException("图片格式无法显示。");
            using(var input=new MemoryStream(data,false)){
                var frame=System.Windows.Media.Imaging.BitmapFrame.Create(input,
                    System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,System.Windows.Media.Imaging.BitmapCacheOption.None);
                if(frame.PixelWidth<1 || frame.PixelHeight<1 || (long)frame.PixelWidth*frame.PixelHeight>40000000L)
                    throw new InvalidDataException("图片像素数过大。");
                input.Position=0;
                using(var src=Image.FromStream(input,false,true)){
                    double factor=Math.Min(1,(double)limit/Math.Max(src.Width,src.Height));
                    var output=new Bitmap(Math.Max(1,(int)Math.Round(src.Width*factor)),Math.Max(1,(int)Math.Round(src.Height*factor)));
                    try{
                        using(var draw=Graphics.FromImage(output)){
                            draw.Clear(Color.White);draw.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            draw.DrawImage(src,0,0,output.Width,output.Height);
                        }
                        return output;
                    }catch{output.Dispose();throw;}
                }
            }
        }
        internal void Set(Bitmap image,string hint=""){
            if(picture!=null)picture.Dispose();
            picture=image;mark=null;message=hint;Cursor=image==null?Cursors.Default:Cursors.Hand;Fit();
        }
        float ImageScale {get{return zoom*Math.Min((float)Width/picture.Width,(float)Height/picture.Height);}}
        internal void Highlight(PointF? location){mark=location;Invalidate();}
        internal void Fit(){offset=PointF.Empty;zoom=1;Invalidate();}
        internal void Zoom(float factor){ScaleAt(factor,new Point(Width/2,Height/2));}
        void ScaleAt(float factor,Point position){
            if(picture==null)return;
            float next=Math.Min(16,Math.Max(0.2f,zoom*factor)),ratio=next/zoom;
            float x=position.X-Width/2f,y=position.Y-Height/2f;
            offset=new PointF(x-(x-offset.X)*ratio,y-(y-offset.Y)*ratio);zoom=next;Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(picture==null){
                var r=Rectangle.Inflate(ClientRectangle,-12,-10);
                TextRenderer.DrawText(e.Graphics,message,Font,r,ForeColor,TextFormatFlags.NoPrefix|
                    TextFormatFlags.WordBreak|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);return;
            }
            e.Graphics.Clear(Color.White);
            float scale=ImageScale;
            float w=picture.Width*scale,h=picture.Height*scale;
            float left=(Width-w)*.5f+offset.X,top=(Height-h)*.5f+offset.Y;
            e.Graphics.InterpolationMode=InterpolationMode.HighQualityBilinear;
            e.Graphics.DrawImage(picture,left,top,w,h);
            if(mark.HasValue){
                float x=left+mark.Value.X*scale,y=top+mark.Value.Y*scale,r=Math.Max(9,scale*7);
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var ring=new Pen(Color.FromArgb(196,26,87),2.5f))
                    e.Graphics.DrawEllipse(ring,x-r,y-r,r*2,r*2);
            }
        }
        protected override void Dispose(bool disposing){if(disposing && picture!=null)picture.Dispose();base.Dispose(disposing);}
    }

    internal static class PointMap {
        internal static readonly string[] Axes={"XY","XZ","YZ"};
        internal static Bitmap Render(IEnumerable<XElement> pins,string axes,List<PointF?> locations){
            string first=axes[0].ToString().ToLowerInvariant(),second=axes[1].ToString().ToLowerInvariant();
            var p=new List<double[]>();var names=new List<string>();var ids=new List<int>();
            locations.Clear();
            foreach(var pin in pins){
                int id=locations.Count;locations.Add(null);
                double x,y,u,v;
                if(!Review.Number(Parts.Field(pin,first+"pos"),out x) || !Review.Number(Parts.Field(pin,second+"pos"),out y))continue;
                if(!Review.Number(Parts.Field(pin,first+"dir"),out u))u=0;
                if(!Review.Number(Parts.Field(pin,second+"dir"),out v))v=0;
                p.Add(new[]{x,y,u,v});names.Add(Parts.Field(pin,"name"));ids.Add(id);
            }
            if(p.Count==0)throw new InvalidDataException("没有有效的连接点坐标。");
            const int width=1200,height=850;
            double minX=p.Min(a=>a[0]),maxX=p.Max(a=>a[0]),minY=p.Min(a=>a[1]),maxY=p.Max(a=>a[1]);
            double scale=Math.Min((width-215)/Math.Max(1,maxX-minX),(height-220)/Math.Max(1,maxY-minY));
            var result=new Bitmap(width,height);
            try {
                using(var g=Graphics.FromImage(result))
                using(var line=new Pen(Color.FromArgb(215,224,233),1f))
                using(var arrow=new Pen(Color.FromArgb(221,108,32),3f){EndCap=LineCap.ArrowAnchor})
                using(var font=new Font(PluginTheme.Typeface,19,GraphicsUnit.Pixel)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.White);
                    for(int i=0;i<width;i+=40)g.DrawLine(line,i,70,i,height-50);
                    for(int i=80;i<height-50;i+=40)g.DrawLine(line,0,i,width,i);
                    g.DrawString(axes+"  投影    "+p.Count+" 个点    橙色箭头表示平面内的出线方向    点击重叠点可轮换查看",font,Brushes.DarkSlateGray,18,18);
                    g.DrawString(String.Format("{0}  {1:0.###} ~ {2:0.###} mm         {3}  {4:0.###} ~ {5:0.###} mm",
                        axes[0],minX,maxX,axes[1],minY,maxY),font,Brushes.DarkSlateGray,18,height-36);
                    var labels=new Dictionary<Point,List<string>>();
                    for(int i=0;i<p.Count;i++){
                        var a=p[i];float x=(float)(width/2+(a[0]-(minX+maxX)/2)*scale),y=(float)(height/2-(a[1]-(minY+maxY)/2)*scale);
                        locations[ids[i]]=new PointF(x,y);
                        var key=Point.Round(new PointF(x,y));
                        List<string> group;
                        if(!labels.TryGetValue(key,out group))labels.Add(key,group=new List<string>());
                        group.Add(names[i]);
                        double len=Math.Sqrt(a[2]*a[2]+a[3]*a[3]);
                        if(len>.001)g.DrawLine(arrow,x,y,x+(float)(a[2]/len*35),y-(float)(a[3]/len*35));
                        g.FillEllipse(Brushes.SteelBlue,x-5,y-5,10,10);
                    }
                    if(labels.Count<=140){
                        var used=labels.Keys.Select(k=>new RectangleF(k.X-6,k.Y-6,12,12)).ToList();
                        foreach(var pair in labels){
                            string name=String.Join(" / ",pair.Value.Take(4));
                            if(pair.Value.Count>4)name+="  +"+(pair.Value.Count-4);
                            if(name.Length>36)name=name.Substring(0,35)+"…";
                            var size=g.MeasureString(name,font);
                            foreach(var delta in new[]{new PointF(8,-size.Height-2),new PointF(-8-size.Width,-size.Height-2),
                                new PointF(8,2),new PointF(-8-size.Width,2)}){
                                var box=new RectangleF(pair.Key.X+delta.X,pair.Key.Y+delta.Y,size.Width,size.Height);
                                if(box.Left<3 || box.Right>width-3 || box.Top<65 || box.Bottom>=height-45 ||
                                    used.Any(r=>r.IntersectsWith(box)))continue;
                                g.DrawString(name,font,Brushes.MidnightBlue,box.Location);
                                used.Add(box);break;
                            }
                        }
                    }
                }
                return result;
            }catch{result.Dispose();throw;}
        }
    }
}
