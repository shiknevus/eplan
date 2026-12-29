using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Regex=System.Text.RegularExpressions.Regex;
using System.Threading.Tasks;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.Graphics;

namespace ZBPlugins {
 internal static class PageLabels {
   static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
   static string Field(string s){return s.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');}
   static bool Valid(PointD p){return Math.Abs(p.X)<1000000 && Math.Abs(p.Y)<1000000;}
   static void Record(StringBuilder data,string prefix,PointD lo,PointD hi){
     if(!Valid(lo)||!Valid(hi)||lo.X>hi.X||lo.Y>hi.Y)return;
     data.AppendFormat(Invariant,"{0}\t{1:R}\t{2:R}\t{3:R}\t{4:R}\n",prefix,lo.X,lo.Y,hi.X,hi.Y);
   }
   static string Plan(string path,string data){
     if(!File.Exists(path))throw new FileNotFoundException("未找到排版引擎，请将 ZBPlugins.Layout.exe 与插件 DLL 放在同一目录。");
     var start=new ProcessStartInfo(path){
       UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
       RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
     };
     using(var p=Process.Start(start)){
       var output=p.StandardOutput.ReadToEndAsync();
       var error=p.StandardError.ReadToEndAsync();
       var send=Task.Run(()=>{
         var bytes=Encoding.UTF8.GetBytes(data);
         using(var input=p.StandardInput.BaseStream)input.Write(bytes,0,bytes.Length);
       });
       if(!p.WaitForExit(15000)){
         p.Kill();
         throw new TimeoutException("Rust 排版超时，未提交改动。");
       }
       if(p.ExitCode!=0)throw new InvalidOperationException("Rust 排版失败。"+error.Result);
       send.GetAwaiter().GetResult();
       return output.Result;
     }
   }
   static Line Segment(Page page,PointD a,PointD b){
     var line=new Line();
     line.Create(page,a,b);
     var pen=line.Pen;pen.Width=0.13;pen.ColorId=0;line.Pen=pen;
     return line;
   }
   static void Draw(Page page,string tag,double[] v){
     double x=v[0],y=v[1],anchor=v[2],edge=v[3],elbow=v[4];
     var text=new Text();
     text.Create(page,tag,2.2);
     text.TextColorId=1;
     text.Justification=TextBase.JustificationType.MiddleCenter;
     text.Location=new PointD(x,y);
     var bend=new PointD(anchor,elbow);
     var stem=Segment(page,new PointD(anchor,edge),bend);
     var lead=Segment(page,bend,new PointD(x,y-Math.Sign(y-elbow)*1.55));
     var group=new Group();
     group.Create(new Placement[]{text,stem,lead});
     if(group.SubPlacements.Length!=3 || text.GetDisplayString()!=tag ||
        Math.Abs(text.Location.X-x)>0.04 || Math.Abs(text.Location.Y-y)>0.04)
       throw new InvalidOperationException("组合标注回读失败 "+tag);
   }
   static string Key(string name){int i=name.IndexOf(':');return i<0?name:name.Substring(0,i);}
   // The Rust planner ignores every other automatic tag. Avoid asking EPLAN to
   // compute boxes and load articles for the rest of the cabinet's components.
   static readonly Regex AutoTag=new Regex(@"-(?:XT?|QF)[0-9]+\z",System.Text.RegularExpressions.RegexOptions.CultureInvariant);
   static bool IsNativeTag(PropertyPlacement a){
     if(!a.IsVisible)return false;
     int property=a.DisplayedProperty.AsInt;
     return (property==20215 || property==20009 || property==20010) && !String.IsNullOrWhiteSpace(a.GetDisplayString());
   }
   // The planner only accepts text and leader segments inside the view.
   // Include a margin for the line width and avoid rendering unrelated tables.
   struct Frame {
     readonly double left, bottom, right, top;
     public Frame(PointD lo, PointD hi){
       left=lo.X-0.2;bottom=lo.Y-0.2;right=hi.X+0.2;top=hi.Y+0.2;
     }
     public bool Intersects(PointD lo,PointD hi){
       return lo.X<=right && hi.X>=left && lo.Y<=top && hi.Y>=bottom;
     }
   }
   internal static string Apply(Page page,StorableObject[] selection,bool write){
     if(page==null)throw new InvalidOperationException("请先打开包含模型视图的布局页。");
     var first=page.AllFirstLevelPlacements;
     var views=first.OfType<ViewPlacement>().ToArray();
     if(views.Length==0)throw new InvalidOperationException("当前页没有模型视图。");
     var selectedViews=selection.OfType<ViewPlacement>().ToArray();
     var selectedParts=selection.OfType<ViewPart>().ToArray();
     bool scoped=selectedViews.Length+selectedParts.Length>0;
     if(!scoped && selection.Any(s=>s is Placement))
       throw new InvalidOperationException("请选择模型视图或视图部件。清空选择后可检查整页。");
     if(selectedViews.Cast<Placement>().Concat(selectedParts).Any(v=>!page.Equals(v.Page)))
       throw new InvalidOperationException("所选对象不在当前页。");
     bool calibrated=Layout.Matches(page,views);
     bool nativeDetail=calibrated && selectedViews.Any(Layout.IsDetail);
     string native=calibrated && (!scoped || nativeDetail) ? Layout.Apply(page,first,views,write,scoped)+"\r\n" : "";
     var selected=selectedParts.Select(b=>new {Parent=b.Group,Source=b.Source as Function3D})
       .Where(b=>b.Parent!=null && b.Source!=null && !String.IsNullOrEmpty(b.Source.Name))
       .ToLookup(b=>b.Parent.ObjectIdentifier,b=>Key(b.Source.Name));
     var explicitKeys=new HashSet<string>(selected.SelectMany(k=>k));
     var data=new StringBuilder("ZB2\n");
     var frames=new List<Frame>();
     int scanned=0,stale=0,candidates=0;
     foreach(var view in views){
       bool whole=!scoped || selectedViews.Any(v=>v.ObjectIdentifier==view.ObjectIdentifier);
       var keys=new HashSet<string>(selected[view.ObjectIdentifier]);
       if(!whole && keys.Count==0)continue;
       if(!view.IsUpToDate){stale++;continue;}
       var r=view.Rectangle;
       string id=view.ObjectIdentifier.ToString(Invariant);
       var lo=r.LowerLeftCorner;var hi=r.UpperRightCorner;
       Record(data,"V\t"+id,lo,hi);
       frames.Add(new Frame(lo,hi));
       scanned++;
       foreach(var b in view.SubPlacements.OfType<ViewPart>()){
         var source=b.Source as Function3D;
         if(source==null)continue;
         string name=source.Name;
         if(String.IsNullOrEmpty(name))continue;
         string key=Key(name);
         if(!AutoTag.IsMatch(key) && !explicitKeys.Contains(key))continue;
         if(calibrated && Layout.IsBreaker(name)){
           if(keys.Contains(key) && !nativeDetail)
             throw new InvalidOperationException("这组断路器采用原生引线，请选中断路器局部视图或清空选择后执行。");
           continue;
         }
         if(b.PropertyPlacements.Any(IsNativeTag)){
           // Native records only suppress a duplicate. Their geometry isn't used.
           data.Append("P\t").Append(id).Append("\tnative\t").Append(Field(name)).Append("\t0\t0\t0\t0\n");
           continue;
         }
         bool chosen=keys.Contains(key);
         if(!chosen && key.Length==name.Length && !key.Contains("-QF"))continue;
         if(source.ArticleReferences.Length==0)continue;
         var box=b.GetBoundingBox();
         string mode=chosen?"selected":whole?"auto":"context";
         Record(data,"P\t"+id+"\t"+mode+"\t"+Field(name),box[0],box[1]);
         candidates++;
       }
     }
     if(scanned==0 && stale==0)throw new InvalidOperationException("未找到所选部件所属的模型视图。");
     string scope=(scoped?"选区":"当前页")+"已检查 "+scanned+" 个视图";
     string skipped=stale==0?"":"\r\n跳过 "+stale+" 个过期视图，请更新模型视图后再试。";
     if(candidates==0)return native+scope+"，没有需要补标的设备。"+skipped;
     foreach(var t in page.AllPlacements.OfType<Text>()){
       var box=t.GetBoundingBox();
       if(!frames.Any(f=>f.Intersects(box[0],box[1])))continue;
       string value=Module.SavedText(t);
       if(String.IsNullOrWhiteSpace(value))continue;
       Record(data,"T\t"+Field(value),box[0],box[1]);
     }
     string path=Path.Combine(Path.GetDirectoryName(Module.AssemblyPath),"ZBPlugins.Layout.exe");
     var rows=Plan(path,data.ToString()).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
     var header=rows.FirstOrDefault()==null?new string[0]:rows[0].Split('\t');
     int kept;
     if(header.Length!=3 || header[0]!="ZB2" || !int.TryParse(header[1],out kept))
       throw new InvalidDataException("排版引擎版本不匹配。");
     var tags=new List<string>();
     foreach(string row in rows.Skip(1)){
       var fields=row.Split('\t');
       if(fields.Length!=6 || !Regex.IsMatch(fields[0],@"^[A-Z]+[0-9]+$"))throw new InvalidDataException("无效标注。");
       var v=fields.Skip(1).Select(s=>double.Parse(s,Invariant)).ToArray();
       if(!v.All(x=>Math.Abs(x)<1000000))throw new InvalidDataException("标注坐标无效。");
       if(write)Draw(page,fields[0],v);
       tags.Add(fields[0]);
     }
     return native+scope+"，保留 "+kept+" 个已有标注。"+
       "\r\n"+(write?"已补齐":"可补齐")+" "+tags.Count+" 组文字和引线。"+
       (tags.Count==0?"":"\r\n"+String.Join("  ",tags.Take(30))+(tags.Count>30?" …":""))+
       (header[2]==""?"":"\r\n重名、重叠或空间不足，跳过 "+header[2])+
       skipped;
   }
 }
}
