using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.Graphics;

namespace ZBPlugins {
 internal static partial class PageLabels {
   static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
   static string Field(string s){return s.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');}
   static bool Valid(PointD p){return Math.Abs(p.X)<1000000 && Math.Abs(p.Y)<1000000;}
   static void Record(StringBuilder data,string prefix,PointD lo,PointD hi){
     if(!Valid(lo)||!Valid(hi)||lo.X>hi.X||lo.Y>hi.Y)return;
     data.AppendFormat(Invariant,"{0}\t{1:R}\t{2:R}\t{3:R}\t{4:R}\n",prefix,lo.X,lo.Y,hi.X,hi.Y);
   }
   static string Plan(string path,string data,System.Action check){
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
       var clock=Stopwatch.StartNew();
       try{
         while(!p.WaitForExit(70)){
           check();
           if(clock.ElapsedMilliseconds>=15000)throw new TimeoutException("Rust 排版超时，未提交改动。");
         }
       }catch{
         if(!p.HasExited)try{p.Kill();}catch(InvalidOperationException){}
         throw;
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
     text.Create(page,tag,v[5]);
     text.TextColorId=1;
     text.Justification=TextBase.JustificationType.MiddleCenter;
     text.Location=new PointD(x,y);
     var bend=new PointD(anchor,elbow);
     var stem=Segment(page,new PointD(anchor,edge),bend);
     stem.StartArrow=true;
     var lead=Segment(page,bend,new PointD(x,y-Math.Sign(y-elbow)*1.55*v[5]/ToolRules.LabelHeight));
     var group=new Group();
     group.Create(new Placement[]{text,stem,lead});
     if(group.SubPlacements.Length!=3 || !stem.StartArrow || stem.EndArrow || text.GetDisplayString()!=tag ||
        Math.Abs(text.Location.X-x)>0.04 || Math.Abs(text.Location.Y-y)>0.04)
       throw new InvalidOperationException("组合标注回读失败 "+tag);
   }
   static string Key(string name){int i=name.IndexOf(':');return i<0?name:name.Substring(0,i);}
   static bool TagProperty(PropertyPlacement a){
     int property=a.DisplayedProperty.AsInt;
     return property==20215 || property==20004 || property==20008 || property==20009 || property==20010 || property==20211;
   }
   internal static bool IsNativeTag(PropertyPlacement a){
     return a.IsVisible && TagProperty(a) && !String.IsNullOrWhiteSpace(a.GetDisplayString());
   }
   // The projected box returned by EPLAN includes visible property text. Use
   // the model's extents and the view part's insertion point for orthographic views.
   static bool Body(ViewPlacement view,ViewPart part,Function3D source,out PointD lo,out PointD hi) {
     lo=part.Location;hi=lo;
     if(!Valid(lo) || !(view.Scale>0 && view.Scale<10000) ||
        view.ModelRotated90Degrees || view.ModelRotated270Degrees)return false;
     var bounds=source.GetBoundingBox(false);
     if(bounds.IsEmpty)return false;
     double w,h;
     switch(view.ViewDirection){
       case ViewDirectionType.FromFront: case ViewDirectionType.FromBack:
         w=bounds.SizeX;h=bounds.SizeZ;break;
       case ViewDirectionType.FromLeft: case ViewDirectionType.FromRight:
         w=bounds.SizeY;h=bounds.SizeZ;break;
       case ViewDirectionType.FromTop: case ViewDirectionType.FromBelow:
         w=bounds.SizeX;h=bounds.SizeY;break;
       default:return false;
     }
     hi=new PointD(lo.X+w/view.Scale,lo.Y+h/view.Scale);
     return Valid(hi) && w>0 && h>0;
   }
   static void Captions(StringBuilder data,ViewPart part,PropertyPlacement[] properties,PointD lo,PointD hi,double scale){
     if(properties.Length==0)return;
     var origin=PropertyOrigin(part,lo,hi,scale);
     foreach(var label in properties.Where(q=>q.IsVisible)){
       string s=label.GetDisplayString();
       if(String.IsNullOrWhiteSpace(s))continue;
       double x=origin.X+label.Location.X/scale;
       double y=origin.Y+label.Location.Y/scale;
       double height=Math.Max(1.0,PaperHeight(label,scale));
       double dx=s.Sum(c=>c<128?0.375:0.55)*height+0.35;
       double dy=height*0.9;
       if(Math.Abs(label.Rotation)>0.001)dx=dy=Math.Max(dx,dy);
       Record(data,"O",new PointD(x-dx,y-dy),new PointD(x+dx,y+dy));
     }
   }
   static double PaperHeight(PropertyPlacement label,double scale){
     double h=label.Height;
     double layer=0;
     if(h<=0){
       var inherited=label.Layer;
       if(inherited!=null)layer=inherited.TextHeight;
     }
     return ToolRules.PaperHeight(h,scale,layer);
   }
   sealed class Projection {
     internal readonly ViewPart Part;
     internal readonly Function3D Source;
     internal readonly string Name;
     internal readonly PropertyPlacement[] Properties,Tags;
     internal Projection(ViewPart part){
       Part=part;Source=Layout.Source(part);Name=Source==null?null:Source.Name;
       if(String.IsNullOrEmpty(Name))return;
       Properties=part.PropertyPlacements;
       Tags=Properties.Where(IsNativeTag).ToArray();
     }
   }
   static bool HasBody(PointD lo,PointD hi) {
     return Valid(lo) && Valid(hi) && hi.X>lo.X && hi.Y>lo.Y &&
       (hi.X-lo.X)*(hi.Y-lo.Y)>=0.001;
   }
   // A composite article's own view part may be empty or represent just
   // one insert. Combine only verified projections of the same article.
   static bool BelongsTo(Function3D child,Function3D article) {
     var visited=new HashSet<long>();
     try {
       for(var parent=child.Parent;parent!=null && parent.IsValid;parent=parent.Parent){
         if(parent.ObjectIdentifier==article.ObjectIdentifier)return true;
         if(!visited.Add(parent.ObjectIdentifier))break;
         var owner=parent as Function3D;
         if(owner!=null && owner.ArticleReferences.Length!=0)break;
       }
     }catch(InvalidHandleException){return false;}
     return false;
   }
   static bool CompositeBody(Function3D article,IEnumerable<Projection> siblings,PointD[] own,out PointD lo,out PointD hi) {
     lo=hi=new PointD(0,0);
     bool found=false;
     foreach(var item in siblings){
       if(item.Source.ObjectIdentifier==article.ObjectIdentifier ||
          item.Part.IsSetAsVisible==Placement.Visibility.Invisible ||
          item.Source.ArticleReferences.Length!=0 || !BelongsTo(item.Source,article) ||
          item.Properties.Any(a=>a.IsVisible && !String.IsNullOrEmpty(a.GetDisplayString())))continue;
       var b=item.Part.GetBoundingBox();
       if(!Valid(b[0]) || !Valid(b[1]) || b[1].X<b[0].X || b[1].Y<b[0].Y)continue;
       // If the parent already has a body, only a housing that surrounds
       // that body can replace it. Summing distant fittings would turn an
       // open structure into an obstacle covering its entire interior.
       if(own!=null && (b[0].X>own[0].X+0.05 || b[0].Y>own[0].Y+0.05 ||
          b[1].X<own[1].X-0.05 || b[1].Y<own[1].Y-0.05))continue;
       lo=found?new PointD(Math.Min(lo.X,b[0].X),Math.Min(lo.Y,b[0].Y)):b[0];
       hi=found?new PointD(Math.Max(hi.X,b[1].X),Math.Max(hi.Y,b[1].Y)):b[1];
       found=true;
     }
     return found && HasBody(lo,hi);
   }
   // A repeated child template is recognisable by its identical local offset.
   // Leave independently positioned child captions and mixed styles alone.
   static bool SameTemplate(Projection[] entries,Projection article,double scale){
     var labels=entries.Select(x=>x.Tags[0]).ToArray();
     var first=labels[0];
     if(labels.Any(a=>a.DisplayedProperty.AsInt!=first.DisplayedProperty.AsInt ||
         a.Justification!=first.Justification || a.TextColorId!=first.TextColorId ||
         Math.Abs(PaperHeight(a,scale)-PaperHeight(first,scale))>0.001))return false;
     var children=entries.Where(x=>x!=article).Select(x=>x.Tags[0].Location).ToArray();
     if(children.Length==0)return false;
     if(children.Length==1 && article.Tags.Length!=1)return false;
     var offset=children.Length==1?article.Tags[0].Location:children[0];
     return children.All(z=>Math.Abs(z.X-offset.X)<0.01 && Math.Abs(z.Y-offset.Y)<0.01);
   }
   // Resolve native captions as one family before deciding whether the device
   // is already labelled. A macro can repeat the exact same property on every
   // child, even when the article itself has no useful projected body.
   static Target NativeFamily(ViewPlacement view,Projection[] family,string tag,out string reason){
     reason=null;
     var entries=family.Where(x=>x.Tags.Length!=0).ToArray();
     if(entries.Length==0)return null;
     var labels=entries.SelectMany(x=>x.Tags).ToArray();
     bool small=labels.All(a=>ToolRules.SmallLabel(PaperHeight(a,view.Scale)));
     if(!small){
       if(labels.Any(a=>ToolRules.SmallLabel(PaperHeight(a,view.Scale)))){
         reason="同一设备的字高不一致";return null;
       }
       if(labels.Length<2 || labels.Any(a=>PaperHeight(a,view.Scale)<ToolRules.MinimumLabelHeight))return null;
     }
     var name=family[0].Name;
     var key=Key(name);
     var owners=family.Where(x=>x.Source.ArticleReferences.Length!=0).ToArray();
     // A single projected function with its own visible designation may
     // legitimately have no article reference (e.g. an imported assembly).
     if(owners.Length==0 && family.Length==1)owners=family;
     if(owners.Length!=1 || name!=key || entries.Any(x=>x!=owners[0] && !BelongsTo(x.Source,owners[0].Source))){
       if(small)reason="部件归属不唯一";
       return null;
     }
     if(entries.Any(x=>!x.Part.UseLocalPropertyPlacements || x.Part.IsSetAsVisible==Placement.Visibility.Invisible ||
          x.Tags.Length!=1 || x.Properties.Any(a=>!TagProperty(a) && a.IsVisible && !String.IsNullOrWhiteSpace(a.GetDisplayString()))) ||
        labels.Any(a=>a.IsDocked || a.IsLeaderLineActivated || Math.Abs(a.Rotation)>0.001)){
       if(small)reason="已有自定义属性或引线";
       return null;
     }
     string display=labels[0].GetDisplayString().Trim();
     if(!ToolRules.MatchesDevice(key,display) || labels.Any(a=>a.GetDisplayString().Trim()!=display)){
       if(small)reason="显示内容不唯一";
       return null;
     }
     if(labels.Length>1 && !SameTemplate(entries,owners[0],view.Scale)){
       if(small)reason="子件的文字样式或位置不同";
       return null;
     }
     // Prefer the largest visible body. For multipart macros this is often
     // the housing rather than the small piece carrying the article number.
     Target best=null;double area=0;
     foreach(var item in entries){
       PointD a,z;
       if(!Body(view,item.Part,item.Source,out a,out z) || !HasBody(a,z))continue;
       var box=item.Part.GetBoundingBox();
       if(!HasBody(box[0],box[1]))continue;
       double size=(z.X-a.X)*(z.Y-a.Y);
       if(size<=area)continue;
       area=size;
       best=new Target{View=view,Part=item.Part,Tag=tag,Lo=a,Hi=z,Existing=item.Tags[0],Display=display};
     }
     if(best==null){if(small)reason="投影方向或轮廓不确定";return null;}
     // A separate parent designation outside the assembly can be an
     // intentionally placed callout, even if all child offsets are equal.
     var owner=owners[0];
     if(owner.Tags.Length==1 && !Object.ReferenceEquals(owner.Tags[0],best.Existing)){
       PointD low,high;
       bool inside=Body(view,owner.Part,owner.Source,out low,out high);
       if(inside){
         var offset=owner.Tags[0].Location;
         double x=(low.X+high.X)/2+offset.X/view.Scale;
         double y=(low.Y+high.Y)/2+offset.Y/view.Scale;
         inside=x>=best.Lo.X && x<=best.Hi.X && y>=best.Lo.Y && y<=best.Hi.Y;
       }
       if(!inside){
         if(small)reason="部件位号位于轮廓外";
         return null;
       }
     }
     best.KeepPosition=!small;
     best.Repeats=labels.Where(a=>!Object.ReferenceEquals(a,best.Existing)).ToArray();
     return best;
   }
   sealed class Target {
     internal ViewPlacement View;
     internal ViewPart Part;
     internal PointD Lo,Hi;
     internal string Tag;
     internal bool HasPin,Composite,KeepPosition;
     internal Projection[] Siblings;
     internal PropertyPlacement Existing;
     internal PropertyPlacement[] Repeats;
     internal string Display;
     // Only reuse an unambiguous, hidden, local device tag. A shared schema,
     // terminal group, rotated view or another visible caption stays untouched.
     internal PropertyPlacement Native() {
       if(Existing!=null)return Existing;
       if(HasPin || Composite || !Part.UseLocalPropertyPlacements)return null;
       var properties=Part.PropertyPlacements;
       if(properties.Any(a=>a.IsVisible && !String.IsNullOrWhiteSpace(a.GetDisplayString())))return null;
       var matches=properties.Where(a=>TagProperty(a) && !a.IsVisible && !a.IsDocked && !a.HasBox &&
           !a.IsLeaderLineActivated && Math.Abs(a.Rotation)<0.001 &&
           (a.GetDisplayString()??"").TrimStart('-')==Tag).ToArray();
       if(matches.Length!=1)return null;
       PointD lo,hi;
       var source=Layout.Source(Part);
       if(source==null || !Body(View,Part,source,out lo,out hi) ||
          Math.Abs(lo.X-Lo.X)>0.05 || Math.Abs(lo.Y-Lo.Y)>0.05 ||
          Math.Abs(hi.X-Hi.X)>0.05 || Math.Abs(hi.Y-Hi.Y)>0.05)return null;
       return matches[0];
     }
     internal void Place(PropertyPlacement label,double x,double y,double height,Text original) {
       // Property coordinates are model millimetres relative to the projected
       // part centre. Take the box before making any property text visible.
       double scale=View.Scale;
       var origin=PropertyOrigin(Part,Lo,Hi,scale);
       var offset=new PointD((x-origin.X)*scale,(y-origin.Y)*scale);
       short color=original==null?(short)1:original.TextColorId;
       label.IsVisible=true;label.Height=height*scale;label.TextColorId=color;
       label.Justification=TextBase.JustificationType.MiddleCenter;
       label.Location=offset;label.IsLeaderLineActivated=true;
       var pen=label.Pen;pen.ColorId=0;pen.Width=0.13;label.Pen=pen;
       if(!label.IsVisible || !label.IsLeaderLineActivated || label.TextColorId!=color ||
          Math.Abs(PaperHeight(label,scale)-height)>0.01 ||
          (Existing!=null?label.GetDisplayString().Trim()!=Display:(label.GetDisplayString()??"").TrimStart('-')!=Tag) ||
          Math.Abs(label.Location.X-offset.X)>0.04 || Math.Abs(label.Location.Y-offset.Y)>0.04)
         throw new InvalidOperationException("原生标注回读失败 "+Tag);
       if(Repeats!=null)HideRepeats();
     }
     // Keep a verified, visible representative. The caller rolls the page
     // back on any failure, including a change to the retained property.
     internal void HideRepeats(){
       double scale=View.Scale;
       if(!IsNativeTag(Existing) || Existing.GetDisplayString().Trim()!=Display ||
          PaperHeight(Existing,scale)<ToolRules.MinimumLabelHeight)
         throw new InvalidOperationException("保留的位号不可用 "+Tag);
       foreach(var copy in Repeats){
         if(!IsNativeTag(copy) || copy.GetDisplayString().Trim()!=Display ||
            copy.IsLeaderLineActivated || (KeepPosition?
              Math.Abs(PaperHeight(copy,scale)-PaperHeight(Existing,scale))>0.001:
              !ToolRules.SmallLabel(PaperHeight(copy,scale))))
           throw new InvalidOperationException("位号状态已变化 "+Tag);
         copy.IsVisible=false;
         if(copy.IsVisible)throw new InvalidOperationException("重复位号未能隐藏 "+Tag);
       }
       if(!IsNativeTag(Existing))throw new InvalidOperationException("位号已被隐藏 "+Tag);
     }
   }
   static string Consolidate(List<Target> groups,bool write){
     if(groups.Count==0)return "";
     if(write)foreach(var target in groups)target.HideRepeats();
     return "\r\n"+(write?"已隐藏":"可隐藏")+" "+groups.Sum(q=>q.Repeats.Length)+
       " 处同一部件的重复位号，保留原位置和字高。";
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
     return Inspect(page,selection,write,null);
   }
   internal static string Inspect(Page page,StorableObject[] selection,bool write,LabelReview review,JobStatus job=null){
     if(write && review!=null)throw new ArgumentException("检查标注不能写入图纸。");
     System.Action check=job==null ? (System.Action)delegate{} : job.Check;
     check();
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
     var selected=selectedParts.Select(b=>new {Parent=b.Group,Source=Layout.Source(b)})
       .Where(b=>b.Parent!=null && b.Source!=null && !String.IsNullOrEmpty(b.Source.Name))
       .ToLookup(b=>b.Parent.ObjectIdentifier,b=>Key(b.Source.Name));
     var requested=new Dictionary<string,List<Target>>(StringComparer.Ordinal);
     var ambiguous=new HashSet<string>(StringComparer.Ordinal);
     var existingByView=new HashSet<string>(StringComparer.Ordinal);
     var boundaries=new List<PointD[]>();
     string protocol=review==null?"ZB5":"ZB6";
     var data=new StringBuilder(protocol+"\n");
     var restricted=new List<string>();
     var consolidate=new List<Target>();
     var withLeaders=new HashSet<string>(StringComparer.Ordinal);
     var toConnect=new List<PropertyPlacement>();
     var pageLines=first.OfType<Line>().ToArray();
     var frames=new List<Frame>();
     int scanned=0,stale=0,candidates=0;
     var preserved=new HashSet<string>(StringComparer.Ordinal);
     var missing=new Dictionary<string,string>(StringComparer.Ordinal);
     var missingParts=new List<Tuple<ViewPlacement,Projection>>();
     var projected=new HashSet<string>(StringComparer.Ordinal);
     foreach(var view in views){
       check();
       bool whole=!scoped || selectedViews.Any(v=>v.ObjectIdentifier==view.ObjectIdentifier);
       var keys=new HashSet<string>(selected[view.ObjectIdentifier]);
       if(!whole && keys.Count==0)continue;
       if(!view.IsUpToDate){
         stale++;
         if(review!=null)review.Add(LabelReview.Skipped,"模型视图已过期",view,"","",view);
         continue;
       }
       var r=view.Rectangle;
       string id=view.ObjectIdentifier.ToString(Invariant);
       var lo=r.LowerLeftCorner;var hi=r.UpperRightCorner;
       Record(data,"V\t"+id,lo,hi);
       frames.Add(new Frame(lo,hi));
       scanned++;
       var parts=view.SubPlacements.OfType<ViewPart>()
         .Select(b=>new Projection(b)).Where(q=>!String.IsNullOrEmpty(q.Name)).ToArray();
       // An orthographic cabinet or mounting panel may surround a whole
       // group. Only the engine can tell if other bodies actually lie inside.
       foreach(var housing in parts.Where(q=>q.Source is Cabinet || q.Source is MountingPanel)){
         PointD a,z;
         if(Body(view,housing.Part,housing.Source,out a,out z))
           data.Append("H\t").Append(id).Append('\t').Append(Field(Key(housing.Name))).Append('\n');
       }
       // Unlabelled ducts give us clear bands for captions. Leaders can cross an edge.
       foreach(var channel in parts.Where(q=>q.Source is Duct && q.Source.ArticleReferences.Length==0 &&
           q.Part.IsSetAsVisible!=Placement.Visibility.Invisible && q.Tags.Length==0)){
         var edge=channel.Part.GetBoundingBox();
         if(!HasBody(edge[0],edge[1]))continue;
         double w=edge[1].X-edge[0].X,h=edge[1].Y-edge[0].Y;
         if(w>3*h || h>3*w)
           Record(data,"B\t"+id,edge[0],edge[1]);
       }
       // A short inscription alone cannot select between complete device
       // names, even when only one of the two was in the user's selection.
       foreach(var names in parts.Select(q=>Key(q.Name)).Distinct(StringComparer.Ordinal)
           .GroupBy(k=>ToolRules.DeviceTag(k,true),StringComparer.Ordinal)){
         if(names.Key!=null && names.Skip(1).Any())ambiguous.Add(id+"\t"+names.Key);
       }
       foreach(var nativePart in parts.Where(q=>q.Tags.Length!=0))
         existingByView.Add(id+"\t"+Key(nativePart.Name));
       var families=parts.ToLookup(q=>q.Name,StringComparer.Ordinal);
       var adjustments=new HashSet<string>(StringComparer.Ordinal);
       var linkedSlots=new Dictionary<string,Projection>(StringComparer.Ordinal);
       var terminalKeys=new HashSet<string>(parts.Where(q=>q.Name.Contains(":")).Select(q=>Key(q.Name)),StringComparer.Ordinal);
       var tagCounts=parts.Where(q=>q.Tags.Length!=0).GroupBy(q=>Key(q.Name),StringComparer.Ordinal)
         .ToDictionary(f=>f.Key,f=>f.Sum(q=>q.Tags.Length),StringComparer.Ordinal);
       foreach(var family in families){
         check();
         string key=Key(family.Key);
         bool chosen=keys.Contains(key);
         if(!family.Any(m=>m.Tags.Length>0) || !chosen && family.Any(m=>m.Source is MountingRail))continue;
         string tag=ToolRules.DeviceTag(key,true);
         if(tag==null)continue;
         // A designation on a child can be the only visible one after a
         // repair. Keep using the same projected body and its printed width.
         var marked=family.Where(m=>m.Tags.Length>0).ToArray();
         if(marked.Length==1 && marked[0].Tags.Length==1 &&
             marked[0].Source.ArticleReferences.Length==0 && family.Count()>1){
           var owners=family.Where(m=>m.Source.ArticleReferences.Length>0).ToArray();
           if(owners.Length==1 && BelongsTo(marked[0].Source,owners[0].Source))
             linkedSlots.Add(family.Key,marked[0]);
         }
         if(terminalKeys.Contains(key) && key==family.Key)continue;
         string reason;
         var target=NativeFamily(view,family.ToArray(),tag,out reason);
         if(target==null){
           if(reason!=null && (whole || chosen)){
             restricted.Add(tag+"（"+reason+"）");
             if(review!=null)review.Add(LabelReview.Skipped,reason,view,tag,family.Key,marked.Select(m=>m.Part).ToArray());
           }
           continue;
         }
         if(target.KeepPosition){
           if(whole || chosen){
             consolidate.Add(target);
             if(review!=null)review.Add(LabelReview.Repair,"隐藏重复位号",view,tag,family.Key,marked.Select(m=>m.Part).ToArray());
           }
           continue;
         }
         adjustments.Add(family.Key);
         string mode=chosen || whole?"adjust":"adjust_context";
         Record(data,"P\t"+id+"\t"+mode+"\t"+Field(family.Key)+"\t"+Field(target.Display),target.Lo,target.Hi);
         if(whole || chosen){
           string identity=id+"\t"+key;
           projected.Add(key);
           requested[identity]=new List<Target>{target};
           candidates++;
         }else{
           foreach(var member in family.Where(m=>m.Tags.Length>0)){
             PointD a,z;
             if(Body(view,member.Part,member.Source,out a,out z))Captions(data,member.Part,member.Properties,a,z,view.Scale);
           }
         }
       }
       foreach(var item in parts){
         check();
         if(adjustments.Contains(item.Name))continue;
         Projection linked;
         bool linkedChild=linkedSlots.TryGetValue(item.Name,out linked);
         if(linkedChild && item!=linked && item.Source.ArticleReferences.Length!=0)continue;
         var b=item.Part;
         var source=item.Source;
         string name=item.Name;
         string key=Key(name);
         bool chosen=keys.Contains(key);
         string tag=ToolRules.DeviceTag(key,chosen);
         // A rail lies behind its mounted devices. Keep it out of automatic
         // rows even when its designation looks like a device tag.
         bool support=source is MountingRail && !chosen;
         var properties=item.Properties;
         if(item.Tags.Length!=0){
           int before=toConnect.Count;
           if(whole || chosen){
             preserved.Add(key);
             if(item.Tags.Any(q=>q.IsLeaderLineActivated))withLeaders.Add(key);
           }
           string prefix="P\t"+id+"\tnative\t"+Field(name)+"\t"+Field(item.Tags[0].GetDisplayString().Trim());
           PointD a,z;
           if(Body(view,b,source,out a,out z)){
             if(!support && (source.ArticleReferences.Length!=0 || item==linked)){
               PointD left,right;
               if(InkBounds(b,view.Scale,out left,out right)){
                 a=left;z=right;
                 if((whole || chosen) && tag!=null && tagCounts[key]==1 && !ambiguous.Contains(id+"\t"+tag) &&
                    NeedsLeader(view,item,a,z,pageLines))toConnect.Add(item.Tags[0]);
               }
               if(!(source is Cabinet || source is MountingPanel))boundaries.Add(new[]{a,z});
               Record(data,prefix,a,z);
             }
             else data.Append(prefix).Append("\t0\t0\t0\t0\n");
             Captions(data,b,properties,a,z,view.Scale);
           }else{
             data.Append(prefix).Append("\t0\t0\t0\t0\n");
             var occupied=b.GetBoundingBox();
             Record(data,"O",occupied[0],occupied[1]);
           }
           if(review!=null && (whole || chosen)){
             bool connect=before<toConnect.Count;
             review.Add(connect?LabelReview.Repair:LabelReview.Kept,connect?"开启原生直引线":"已有原生位号",
               view,item.Tags[0].GetDisplayString().Trim(),name,b);
           }
           continue;
         }
         if(tag==null || support || source.ArticleReferences.Length==0 ||
            b.IsSetAsVisible==Placement.Visibility.Invisible)continue;
         var box=b.GetBoundingBox();
         bool own=HasBody(box[0],box[1]),composite=false;
         PointD inner,outer;
         if(families[name].Count()>1 && CompositeBody(source,families[name],own?box:null,out inner,out outer)){
           if(own){
             inner=new PointD(Math.Min(box[0].X,inner.X),Math.Min(box[0].Y,inner.Y));
             outer=new PointD(Math.Max(box[1].X,outer.X),Math.Max(box[1].Y,outer.Y));
           }
           composite=!own || box[0].X-inner.X>0.05 || box[0].Y-inner.Y>0.05 ||
             outer.X-box[1].X>0.05 || outer.Y-box[1].Y>0.05;
           if(composite){box[0]=inner;box[1]=outer;}
         }
         if(!own && !composite){
           if(whole || chosen){
             missing[key]=tag;
             if(review!=null)missingParts.Add(Tuple.Create(view,item));
           }
           continue;
         }
         if(!(source is Cabinet || source is MountingPanel))boundaries.Add(box);
         string mode=chosen?"selected":whole?"auto":"context";
         var device=new Target{View=view,Part=b,Lo=box[0],Hi=box[1],Tag=tag,HasPin=key!=name,Composite=composite,
           Siblings=composite?families[name].ToArray():null};
         var hidden=properties.Length==0?null:device.Native();
         var printed=hidden==null?"":"\t"+Field(hidden.GetDisplayString().Trim());
         Record(data,"P\t"+id+"\t"+mode+"\t"+Field(name)+printed,box[0],box[1]);
         if(whole || chosen){
           projected.Add(key);
           string identity=id+"\t"+key;
           List<Target> targets;
           if(!requested.TryGetValue(identity,out targets))requested[identity]=targets=new List<Target>();
           targets.Add(device);
         }
         candidates++;
       }
     }
     if(scanned==0 && stale==0)throw new InvalidOperationException("未找到所选部件所属的模型视图。");
     string scope=(scoped?"选区":"当前页")+"已检查 "+scanned+" 个视图";
     string skipped=stale==0?"":"\r\n跳过 "+stale+" 个过期视图，请更新模型视图后再试。";
     if(restricted.Count>0)skipped+="\r\n小字暂未调整   "+String.Join("、",restricted.Distinct().Take(12));
     if(scanned==0)return "没有可用于排版的最新模型视图。"+skipped;
     var unplaced=missing.Where(q=>!projected.Contains(q.Key) && !preserved.Contains(q.Key)).Select(q=>q.Value).Distinct().OrderBy(x=>x).ToList();
     if(review!=null)foreach(var pair in missingParts) {
       var item=pair.Item2;string key=Key(item.Name);
       if(!projected.Contains(key) && !preserved.Contains(key))
         review.Add(LabelReview.Skipped,"缺少有效投影",pair.Item1,missing[key],item.Name,item.Part);
     }
     if(unplaced.Count>0)skipped+="\r\n缺少有效投影，跳过 "+String.Join("、",unplaced.Take(12))+(unplaced.Count>12?" 等 "+unplaced.Count+" 个":"");
     if(candidates==0 || requested.Count==0){
       string status=preserved.Count==0?"，未找到可标注的设备。":
         "，保留 "+preserved.Count+" 个原生位号"+(withLeaders.Count==0?"":"，其中 "+withLeaders.Count+" 个已带引线")+"。";
       if(preserved.Count>0 && consolidate.Count==0 && toConnect.Count==0 && skipped.Length==0)status+="无需重复标注。";
       return scope+status+RepairNative(toConnect,write)+Consolidate(consolidate,write)+skipped;
     }
     var texts=new List<Text>();
     foreach(var t in page.AllPlacements.OfType<Text>()){
       check();
       if(t.IsSetAsVisible==Placement.Visibility.Invisible)continue;
       var box=t.GetBoundingBox();
       if(!frames.Any(f=>f.Intersects(box[0],box[1])))continue;
       string value=Module.SavedText(t);
       if(String.IsNullOrWhiteSpace(value))continue;
       texts.Add(t);boundaries.Add(box);
       Record(data,"T\t"+Field(value),box[0],box[1]);
     }
     var previous=OldLeaders(texts,pageLines,requested.Where(k=>!existingByView.Contains(k.Key))
       .Select(k=>k.Value).Where(a=>!ambiguous.Contains(a[0].View.ObjectIdentifier.ToString(Invariant)+"\t"+a[0].Tag)),
       selection,frames,boundaries);
     foreach(var item in previous.Where(w=>w.Group!=null)){
       var part=item.Devices[0];
       data.Append("R\t").Append(part.View.ObjectIdentifier.ToString(Invariant)).Append('\t')
         .Append(Field(Key(Layout.Source(part.Part).Name))).Append('\n');
     }
     string path=Path.Combine(Path.GetDirectoryName(Module.AssemblyPath),"ZBPlugins.Layout.exe");
     check();
     if(job!=null)job.Report("正在计算位号和引线位置");
     var rows=Plan(path,data.ToString(),check).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
     if(job!=null)job.Report(write?"正在写入位号和引线":"正在整理检查结果");
     var header=rows.FirstOrDefault()==null?new string[0]:rows[0].Split('\t');
     int kept;
     if(header.Length!=3 || header[0]!=protocol || !int.TryParse(header[1],out kept))
       throw new InvalidDataException("排版引擎版本不匹配。");
     var tags=new List<string>();
     var writer=new NativeWriter();
     int native=0,adjusted=0,duplicates=0;
     foreach(string row in rows.Skip(1)){
       check();
       var fields=row.Split('\t');
       List<Target> targets;
       if(review!=null && fields.Length==5 && fields[0]=="S"){
         if(!requested.TryGetValue(fields[1]+"\t"+fields[2],out targets) || targets[0].Tag!=fields[3])
           throw new InvalidDataException("跳过的标注与选区不匹配。");
         review.Add(LabelReview.Skipped,fields[4],targets[0].View,fields[3],fields[2],targets.Select(t=>t.Part).ToArray());
         continue;
       }
       if(fields.Length!=9 || !requested.TryGetValue(fields[0]+"\t"+fields[1],out targets) || targets[0].Tag!=fields[2])
         throw new InvalidDataException("标注对象与选区不匹配。");
       requested.Remove(fields[0]+"\t"+fields[1]);
       var v=fields.Skip(3).Select(s=>double.Parse(s,Invariant)).ToArray();
       var target=targets[0];
       var rect=target.View.Rectangle;
       if(!v.All(x=>Math.Abs(x)<1000000) || v[5]<ToolRules.MinimumLabelHeight || v[5]>ToolRules.LabelHeight ||
          v[0]<rect.LowerLeftCorner.X || v[0]>rect.UpperRightCorner.X ||
          v[1]<rect.LowerLeftCorner.Y || v[1]>rect.UpperRightCorner.Y ||
          v[2]<rect.LowerLeftCorner.X || v[2]>rect.UpperRightCorner.X ||
          v[3]<rect.LowerLeftCorner.Y || v[3]>rect.UpperRightCorner.Y ||
          (v[1]-v[4])*(v[4]-v[3])<=0)throw new InvalidDataException("标注坐标无效。");
       if(targets.Count!=1 && targets.Any(a=>a.Existing!=null))throw new InvalidDataException("无法唯一定位原生位号 "+target.Tag);
       var moved=previous.SingleOrDefault(a=>a.Group!=null && a.Devices==targets);
       if(moved!=null){moved.Replacement=v;continue;}
       var binding=writer.Bind(targets,v[0],v[1],v[5],write);
       if(binding!=Binding.Graphic) {
         native++;
         if(target.Existing!=null){adjusted++;duplicates+=target.Repeats.Length;}
       }else if(write)Draw(page,target.Tag,v);
       if(review!=null)review.Add(LabelReview.Repair,target.Existing==null?"补齐位号和箭头":"调整原生位号字高",
         target.View,target.Tag,fields[1],targets.Select(t=>t.Part).ToArray());
       tags.Add(target.Tag);
     }
     int converted;
     var repairs=Upgrade(previous,writer,write,out converted,review)+RepairNative(toConnect,write);
     kept=Math.Max(0,kept-converted);
     return scope+(kept>0?"，保留 "+kept+" 个已有标注。":"。")+
       repairs+
       (tags.Count>adjusted?"\r\n"+(write?"已补齐":"可补齐")+" "+(tags.Count-adjusted)+" 组带箭头的标注，"+(write?"其中原生位号 ":"可尝试原生位号 ")+(native-adjusted)+" 组。":"")+
       (adjusted==0?"":"\r\n"+(write?"已调整":"可调整")+" "+adjusted+" 个过小的原生位号，纸面字高 "+ToolRules.LabelHeight.ToString("0.0",Invariant)+" mm，带原生直引线。")+
       (duplicates==0?"":"\r\n"+(write?"已隐藏":"将隐藏")+" "+duplicates+" 处重复小字。")+
       (tags.Count==0?"":"\r\n"+String.Join("、",tags.Take(12))+(tags.Count>12?" 等 "+tags.Count+" 项":""))+
       (tags.Count==0 && repairs.Length==0 && kept>0 && header[2].Length==0 && skipped.Length==0 && consolidate.Count==0?"无需重复标注。":"")+
       Consolidate(consolidate,write)+ToolRules.LabelSkips(header[2])+
       skipped;
   }
 }
}
