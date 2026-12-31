using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.Graphics;

namespace ZBPlugins {
 internal static partial class PageLabels {
   // PropertyPlacement.Create requires a SymbolReference. A model view part
   // is a Block, so its own property arrangement must provide the host slot.
   enum Binding { Graphic, Available, Native }

   // The property base point includes the hidden insertion mark in the
   // view block. The projected body used for collision checks excludes it.
   static PointD PropertyOrigin(ViewPart part,PointD lo,PointD hi,double scale){
     var origin=part.Location;
     foreach(var line in part.SubPlacements.OfType<Line>()){
       if(line.IsSetAsVisible!=Placement.Visibility.Invisible || !Near(line.StartPoint,line.EndPoint,0.001))continue;
       var a=new PointD(origin.X+line.StartPoint.X/scale,origin.Y+line.StartPoint.Y/scale);
       if(!Valid(a))continue;
       lo=new PointD(Math.Min(lo.X,a.X),Math.Min(lo.Y,a.Y));
       hi=new PointD(Math.Max(hi.X,a.X),Math.Max(hi.Y,a.Y));
     }
     return new PointD((lo.X+hi.X)/2,(lo.Y+hi.Y)/2);
   }
   // With an existing property, GetBoundingBox() includes its text.
   // The geometry inside the block still gives the actual projected shape.
   static bool InkBounds(ViewPart part,double scale,out PointD lo,out PointD hi){
     lo=hi=part.Location;
     if(!Valid(lo) || !(scale>0 && scale<10000))return false;
     bool seen=false;
     var origin=lo;
     foreach(var shape in part.SubPlacements){
       if(shape is TextBase || shape.IsSetAsVisible==Placement.Visibility.Invisible)continue;
       var box=shape.GetBoundingBox();
       if(!Valid(box[0]) || !Valid(box[1]) || box[0].X>box[1].X || box[0].Y>box[1].Y)continue;
       var a=new PointD(origin.X+box[0].X/scale,origin.Y+box[0].Y/scale);
       var b=new PointD(origin.X+box[1].X/scale,origin.Y+box[1].Y/scale);
       lo=seen?new PointD(Math.Min(lo.X,a.X),Math.Min(lo.Y,a.Y)):a;
       hi=seen?new PointD(Math.Max(hi.X,b.X),Math.Max(hi.Y,b.Y)):b;
       seen=true;
     }
     return seen && HasBody(lo,hi);
   }
   static bool NeedsLeader(ViewPlacement view,Projection entry,PointD lo,PointD hi,Line[] lines){
     var label=entry.Tags[0];
     if(!entry.Part.UseLocalPropertyPlacements || label.IsLeaderLineActivated || label.IsDocked ||
        label.HasBox || Math.Abs(label.Rotation)>0.001 ||
        label.Justification!=TextBase.JustificationType.MiddleCenter ||
        label.Centered!=PropertyPlacement.TextDockingStyle.AllPropertyTexts ||
        entry.Part.IsSetAsVisible==Placement.Visibility.Invisible ||
        entry.Properties.Any(a=>a.IsVisible && !TagProperty(a) && !String.IsNullOrWhiteSpace(a.GetDisplayString())))return false;
     double height=PaperHeight(label,view.Scale);
     var text=label.GetDisplayString();
     if(!ToolRules.MatchesDevice(Key(entry.Name),text) || height<ToolRules.MinimumLabelHeight)return false;
     var origin=PropertyOrigin(entry.Part,lo,hi,view.Scale);
     double x=origin.X+label.Location.X/view.Scale,y=origin.Y+label.Location.Y/view.Scale;
     double half=text.Sum(c=>c<128?0.375:0.55)*height;
     var rect=view.Rectangle;
     if(x-half<rect.LowerLeftCorner.X || x+half>rect.UpperRightCorner.X ||
        y-height<rect.LowerLeftCorner.Y || y+height>rect.UpperRightCorner.Y)return false;
     // Leave captions inside a device, docked labels and existing separate
     // callouts alone. A label clearly outside the body needs only the flag.
     if(!ToolRules.OutsideBody(x,y,half,height,lo.X,lo.Y,hi.X,hi.Y))return false;
     Func<PointD,bool> nearText=z=>Math.Abs(z.X-x)<=half+0.35 && Math.Abs(z.Y-y)<=height+0.35;
     return !lines.Any(l=>nearText(l.StartPoint)||nearText(l.EndPoint));
   }
   static string RepairNative(List<PropertyPlacement> labels,bool write){
     if(labels.Count==0)return "";
     if(write)foreach(var label in labels){
       var pos=label.Location;var content=label.GetDisplayString();
       label.IsLeaderLineActivated=true;
       if(!label.IsLeaderLineActivated || !IsNativeTag(label) || label.GetDisplayString()!=content ||
          !Near(pos,label.Location,0.01))throw new InvalidOperationException("原生引线回读失败 "+content);
     }
     return "\r\n"+(write?"已为":"可为")+" "+labels.Count+" 个轮廓外的原生位号开启直引线。";
   }

   sealed class NativeWriter {
     // IDs are project-defined. Cache a verified choice just for this command
     // and check its actual text, alignment and visibility on every part.
     int? preferred;
     static bool EmptyLocal(ViewPart part){
       return part.IsSetAsVisible!=Placement.Visibility.Invisible &&
         part.UseLocalPropertyPlacements && part.PropertyPlacements.Length==0;
     }
     static bool MatchSlot(PropertyPlacement a){
       return !a.IsDocked && !a.HasBox && !a.IsLeaderLineActivated &&
         (a.DisplayedProperty.AsInt==20002 || TagProperty(a)) &&
         a.Justification==TextBase.JustificationType.MiddleCenter &&
         a.Centered==PropertyPlacement.TextDockingStyle.AllPropertyTexts &&
         Math.Abs(a.Location.X)<0.01 && Math.Abs(a.Location.Y)<0.01 && Math.Abs(a.Rotation)<0.001;
     }
     static IEnumerable<Target> Anchors(List<Target> devices){
       // A strip may consist of many independent pins. A repeated article
       // with no pin identity cannot safely be treated as one device.
       if(devices.Count>1 && (!devices.All(d=>d.HasPin) ||
          devices.Select(d=>Layout.Source(d.Part).Name).Distinct().Count()!=devices.Count))yield break;
       foreach(var d in devices){
         if(!d.Composite){
           yield return d;
           continue;
         }
         // The main article sometimes has no drawing. The outermost child
         // on the side of the caption is the one that the arrow must hit.
         var parent=Layout.Source(d.Part);
         foreach(var member in d.Siblings){
           if(member.Source.ArticleReferences.Length!=0 || !BelongsTo(member.Source,parent) ||
              member.Part.IsSetAsVisible==Placement.Visibility.Invisible || member.Properties.Length!=0)continue;
           var box=member.Part.GetBoundingBox();
           if(!HasBody(box[0],box[1]))continue;
           yield return new Target{View=d.View,Part=member.Part,Tag=d.Tag,Lo=box[0],Hi=box[1]};
         }
       }
     }
     static Target Choose(List<Target> devices,double y){
       double left=devices.Min(t=>t.Lo.X),right=devices.Max(t=>t.Hi.X);
       double low=devices.Min(t=>t.Lo.Y),high=devices.Max(t=>t.Hi.Y);
       if(y>=low && y<=high)return null;
       double centre=(left+right)/2;
       bool top=y>high;
       var anchor=Anchors(devices)
         .Where(d=>Math.Abs(top?d.Hi.Y-high:d.Lo.Y-low)<0.12)
         .OrderBy(d=>Math.Abs((d.Lo.X+d.Hi.X)/2-centre))
         .ThenByDescending(d=>(d.Hi.X-d.Lo.X)*(d.Hi.Y-d.Lo.Y)).ThenBy(d=>d.Lo.X).FirstOrDefault();
       if(anchor==null || !EmptyLocal(anchor.Part))return null;
       PointD lo,hi;
       var source=Layout.Source(anchor.Part);
       if(source==null || !Body(anchor.View,anchor.Part,source,out lo,out hi))return null;
       // A terminal projection can show more than the individual connection
       // point's 3D box. Its actual pre-label 2D centre defines the offset.
       return anchor;
     }
     internal Binding Bind(List<Target> devices,double x,double y,double height,bool write,Text prior=null){
       var original=devices.Count==1?devices[0].Native():null;
       if(original!=null){
         if(prior!=null && original.GetDisplayString()!=prior.GetDisplayString())return Binding.Graphic;
         if(write)devices[0].Place(original,x,y,height,prior);
         return Binding.Native;
       }
       var anchor=Choose(devices,y);
       if(anchor==null)return Binding.Graphic;
       var part=anchor.Part;
       var layouts=part.PropertyPlacementsSchemas;
       var initial=layouts.Selected;
       var choices=layouts.All.Where(s=>s.IsCustom).OrderByDescending(s=>preferred==s.ID).ToArray();
       if(choices.Length==0)return Binding.Graphic;
       if(!write)return Binding.Available;
       // Switching a scheme discards prior properties. An empty local slot
       // is a precondition. The outer command owns the undo transaction.
       if(!EmptyLocal(part))throw new InvalidOperationException("位号属性已变化 "+anchor.Tag);
       foreach(var scheme in choices){
         layouts.Selected=scheme;
         var visible=part.PropertyPlacements.Where(a=>a.IsVisible).ToArray();
         if(visible.Length!=1 || !MatchSlot(visible[0]))continue;
         var label=visible[0];
         // Identifying DT without project structures excludes the pin and
         // preceding sign. For a nested device request its subordinate DT.
         label.DisplayedProperty=20008;
         if(label.GetDisplayString()!=anchor.Tag)label.DisplayedProperty=20004;
         if(label.GetDisplayString()!=anchor.Tag)continue;
         anchor.Place(label,x,y,height,prior);
         var saved=part.PropertyPlacements.Where(IsNativeTag).ToArray();
         if(saved.Length!=1 || !saved[0].IsLeaderLineActivated || saved[0].GetDisplayString()!=anchor.Tag)
           throw new InvalidOperationException("设备原生引线回读失败 "+anchor.Tag);
         preferred=scheme.ID;
         return Binding.Native;
       }
       // Switching back to a user-defined arrangement can leave the trial
       // slots in place. Only these newly created properties can be removed.
       layouts.Selected=initial;
       foreach(var added in part.PropertyPlacements.Reverse())if(added.IsValid)added.Remove();
       if(!EmptyLocal(part) || layouts.Selected.ID!=initial.ID)
         throw new InvalidOperationException("未能还原部件的空属性排列 "+anchor.Tag);
       return Binding.Graphic;
     }
   }

   sealed class OldLeader {
     internal Text Text;
     internal Group Group;
     internal Line Tip,Link;
     internal bool AtStart,SelectedText;
     internal PointD Contact,End;
     internal bool HasArrow{get{return Tip!=null && (AtStart?Tip.StartArrow:Tip.EndArrow);}}
     internal bool CanConvert{get{return Group!=null || SelectedText && Text.TextColorId>=0;}}
     internal List<Target> Devices;
     internal double[] Replacement;
     internal void RemoveOld(){
       if(Group!=null)Group.Remove();
       else{
         if(!SelectedText)throw new InvalidOperationException("未选择要替换的手工位号");
         if(Link!=null)Link.Remove();
         if(Tip!=null)Tip.Remove();
         Text.Remove();
       }
       if(Text.IsValid || (Tip!=null && Tip.IsValid) || (Group!=null && Group.IsValid) || (Link!=null && Link.IsValid))
         throw new InvalidOperationException("旧标注未能完整替换 "+Devices[0].Tag);
     }
     internal void EnableArrow(){
       if(Tip==null)Tip=Segment(Text.Page,Contact,End);
       if(AtStart)Tip.StartArrow=true;else Tip.EndArrow=true;
       if(Tip.StartArrow!=AtStart || Tip.EndArrow==AtStart)
         throw new InvalidOperationException("设备端箭头回读失败 "+Devices[0].Tag);
     }
   }
   static bool Near(PointD a,PointD b,double tolerance){
     return Math.Abs(a.X-b.X)<=tolerance && Math.Abs(a.Y-b.Y)<=tolerance;
   }
   static bool PlainText(Text t,string name){
     if(t.GetType()!=typeof(Text) || t.Height<ToolRules.MinimumLabelHeight || t.HasBox || t.IsDocked ||
        t.DrawAlignmentBox!=TextBase.AlignmentBoxType.None || t.IsLeaderLineActivated ||
        t.Justification!=TextBase.JustificationType.MiddleCenter || t.IsSetAsVisible==Placement.Visibility.Invisible ||
        (t.Rotation>-10000 && Math.Abs(t.Rotation)>0.001))return false;
     var ml=t.Contents;var languages=new LanguageList();
     return ml.GetLanguageList(ref languages)==1 && ml.GetString(languages.get_Language(0))==name &&
       t.GetDisplayString()==name;
   }
   static bool PlainLine(Line line,bool arrowAllowed=false){
     return line.GetType()==typeof(Line) && (arrowAllowed || !line.StartArrow && !line.EndArrow) &&
       line.Pen.ColorId==0 && (line.Pen.StyleId==0 || line.Pen.StyleId==-16002) &&
       line.Pen.Width>0 && line.Pen.Width<=0.25 && line.IsSetAsVisible!=Placement.Visibility.Invisible;
   }
   // Only a complete group with the exact geometry, pen, text and device
   // contact of a previous Draw() can be replaced. Never erase a loose note.
   static OldLeader OldGroup(Text text,List<Target> devices,PointD tip,int sign){
     var group=text.Group;
     if(group==null || group.GetType()!=typeof(Group) || group.Group!=null ||
        text.Contents.GetString(ISOCode.Language.L___)!=devices[0].Tag ||
        Math.Abs(text.Height-ToolRules.LabelHeight)>0.001 || text.TextColorId!=1 ||
        text.IsLeaderLineActivated || text.HasBox || text.GetDisplayString()!=devices[0].Tag)return null;
     var items=group.SubPlacements;
     var lines=items.OfType<Line>().ToArray();
     if(items.Length!=3 || lines.Length!=2 || lines.Any(l=>!PlainLine(l) || Math.Abs(l.Pen.Width-0.13)>0.001))return null;
     foreach(var stem in lines){
       var lead=lines.First(l=>l!=stem);
       var bend=stem.EndPoint;
       if(!Near(stem.StartPoint,tip,0.065) || Math.Abs(stem.StartPoint.X-bend.X)>0.001 ||
          (bend.Y-stem.StartPoint.Y)*sign<0.9 || (lead.EndPoint.Y-bend.Y)*sign<0.6 ||
          !Near(lead.StartPoint,bend,0.001) ||
          !Near(lead.EndPoint,new PointD(text.Location.X,text.Location.Y-sign*1.55),0.01))continue;
       return new OldLeader{Text=text,Group=group,Tip=stem,AtStart=true,Devices=devices};
     }
     return null;
   }
   // A hand-drawn leader may run in either direction and have one bend.
   // Only explicitly selected loose captions can be replaced.
   static OldLeader LooseLeader(Text text,List<Target> devices,PointD contact,int sign,Line[] loose){
     if(text.Group!=null)return null;
     var pos=text.Location;
     var found=new List<OldLeader>();
     foreach(var line in loose){
       bool start=Near(line.StartPoint,contact,0.22);
       if(!start && !Near(line.EndPoint,contact,0.22))continue;
       var head=start?line.StartPoint:line.EndPoint;
       var end=start?line.EndPoint:line.StartPoint;
       if((end.Y-head.Y)*sign<0.35 || loose.Any(q=>q!=line &&
          (Near(q.StartPoint,head,0.02)||Near(q.EndPoint,head,0.02))))continue;
       var links=loose.Where(q=>q!=line && (Near(q.StartPoint,end,0.02)||Near(q.EndPoint,end,0.02))).ToArray();
       if(links.Length>1 || !PlainLine(line,true) || (start?line.EndArrow:line.StartArrow))continue;
       if(links.Length==1){
         var link=links[0];
         if(!PlainLine(link))continue;
         var last=Near(link.StartPoint,end,0.02)?link.EndPoint:link.StartPoint;
         if((last.Y-end.Y)*sign<0.1 || loose.Any(q=>q!=link &&
            (Near(q.StartPoint,last,0.02)||Near(q.EndPoint,last,0.02))))continue;
         end=last;
       }
       double gap=(pos.Y-end.Y)*sign;
       if(Math.Abs(pos.X-end.X)>0.08 || gap<text.Height*0.48 || gap>text.Height*0.98)continue;
       found.Add(new OldLeader{Text=text,Tip=line,Link=links.FirstOrDefault(),AtStart=start,Devices=devices,Contact=contact,End=end});
     }
     return found.Count==1?found[0]:null;
   }
   // A short, centred gap may be an omitted leader. Accept it only in a
   // recognised row of callouts, with an unobstructed path to this body.
   static OldLeader BareCaption(Text text,List<Target> devices,PointD contact,int sign,Line[] lines,List<PointD[]> blocked){
     var pos=text.Location;
     double gap=(pos.Y-contact.Y)*sign;
     if(!ToolRules.BareLeaderGap(pos.X-contact.X,gap,text.Height))return null;
     var end=new PointD(pos.X,pos.Y-sign*Math.Min(gap-1.0,text.Height*0.88));
     var x0=Math.Min(contact.X,end.X)-0.18;var x1=Math.Max(contact.X,end.X)+0.18;
     var y0=Math.Min(contact.Y,end.Y);var y1=Math.Max(contact.Y,end.Y);
     if(lines.Any(l=>Math.Min(l.StartPoint.X,l.EndPoint.X)<=x1 && Math.Max(l.StartPoint.X,l.EndPoint.X)>=x0 &&
        Math.Min(l.StartPoint.Y,l.EndPoint.Y)<=y1+0.25 && Math.Max(l.StartPoint.Y,l.EndPoint.Y)>=y0-0.25))return null;
     // Allow for the device contour and the text's own bounding box.
     if(blocked.Any(a=>a[0].X<x1 && a[1].X>x0 && a[0].Y<y1-0.25 && a[1].Y>y0+0.25))return null;
     return new OldLeader{Text=text,Devices=devices,Contact=contact,End=end,AtStart=true};
   }
   static bool SameRow(OldLeader a,OldLeader b){
     return b.Group==null && b.Tip!=null && b.Devices!=a.Devices &&
       a.Devices[0].View.ObjectIdentifier==b.Devices[0].View.ObjectIdentifier &&
       b.Text.TextColorId==a.Text.TextColorId && Math.Abs(b.Text.Height-a.Text.Height)<0.01 &&
       Math.Abs(b.Contact.X-a.Contact.X)<12 && Math.Abs(b.Contact.Y-a.Contact.Y)<1.0 &&
       (b.Text.Location.Y-b.Contact.Y)*(a.Text.Location.Y-a.Contact.Y)>0;
   }
   static List<OldLeader> OldLeaders(List<Text> texts,Line[] pageLines,IEnumerable<List<Target>> all,
       StorableObject[] selection,List<Frame> frames,List<PointD[]> boundaries){
     var lookup=all.Where(list=>list.All(d=>d.Existing==null)).ToLookup(list=>list[0].Tag,StringComparer.Ordinal);
     var selected=new HashSet<long>(selection.OfType<Text>().Select(t=>(long)t.ObjectIdentifier));
     var loose=pageLines.Where(l=>l.Group==null && frames.Any(f=>f.Intersects(l.StartPoint,l.StartPoint) ||
       f.Intersects(l.EndPoint,l.EndPoint))).ToArray();
     var allMatches=new List<OldLeader>();
     var byValue=texts.ToLookup(t=>Module.SavedText(t),StringComparer.Ordinal);
     foreach(var value in byValue){
       if(!lookup.Contains(value.Key))continue;
       foreach(var text in value){
         if(!PlainText(text,value.Key))continue;
         var point=text.Location;
         var matches=new List<OldLeader>();
         foreach(var list in lookup[value.Key]){
           var rect=list[0].View.Rectangle;
           var low=rect.LowerLeftCorner;var high=rect.UpperRightCorner;
           if(point.X<low.X || point.X>high.X || point.Y<low.Y || point.Y>high.Y)continue;
           if(value.Any(t=>t.ObjectIdentifier!=text.ObjectIdentifier && t.Location.X>=low.X &&
              t.Location.X<=high.X && t.Location.Y>=low.Y && t.Location.Y<=high.Y))continue;
           double top=list.Max(d=>d.Hi.Y),bottom=list.Min(d=>d.Lo.Y);
           if(point.Y<=top && point.Y>=bottom)continue;
           int sign=point.Y>top?1:-1;
           var tip=new PointD((list.Min(d=>d.Lo.X)+list.Max(d=>d.Hi.X))/2,sign==1?top:bottom);
           var old=text.Group!=null?OldGroup(text,list,tip,sign):
             LooseLeader(text,list,tip,sign,loose)??BareCaption(text,list,tip,sign,loose,boundaries);
           if(old==null)continue;
           old.SelectedText=selected.Contains(text.ObjectIdentifier);
           matches.Add(old);
         }
         if(matches.Count==1)allMatches.Add(matches[0]);
       }
     }
     // Ambiguous ownership and T-junctions stay untouched. A bare caption
     // needs an adjacent matching callout or explicit selection of the text.
     return allMatches.Where(a=>allMatches.Count(b=>b.Devices==a.Devices ||
       (a.Tip!=null && (a.Tip.Equals(b.Tip) || a.Tip.Equals(b.Link))) ||
       (a.Link!=null && (a.Link.Equals(b.Tip) || a.Link.Equals(b.Link))))==1 &&
       (a.Tip!=null || a.SelectedText || allMatches.Any(b=>SameRow(a,b))) &&
       (!a.HasArrow || a.SelectedText)).ToList();
   }

   static string Upgrade(List<OldLeader> leaders,NativeWriter writer,bool write,out int converted,LabelReview review){
     converted=0;
     int arrows=0,added=0,manual=0;
     foreach(var old in leaders){
       string operation=null;
       var pos=old.Replacement==null?old.Text.Location:new PointD(old.Replacement[0],old.Replacement[1]);
       double height=old.Replacement==null?old.Text.Height:old.Replacement[5];
       if(old.CanConvert && writer.Bind(old.Devices,pos.X,pos.Y,height,write,old.Text)!=Binding.Graphic){
         if(old.Group==null)manual++;
         if(write)old.RemoveOld();
         operation="转换原生位号和引线";
         converted++;
       }else if(!old.HasArrow){
         operation=old.Tip==null?"补齐引线和箭头":"补齐引线箭头";
         if(old.Tip==null)added++;else arrows++;
         if(write){
           if(old.Replacement!=null){
             Draw(old.Text.Page,old.Devices[0].Tag,old.Replacement);
             old.RemoveOld();
           }else old.EnableArrow();
         }
       }
       if(review!=null && operation!=null){
         var device=old.Devices[0];
         review.Add(LabelReview.Repair,operation,device.View,device.Tag,Key(Layout.Source(device.Part).Name),old.Text);
       }
     }
     return (converted==0?"":"\r\n"+(write?"已将":"可尝试将")+" "+converted+" 组旧标注转为原生位号和直引线。"+
            (manual>0?"其中选中的手工位号 "+manual+" 处。":""))+
       (arrows==0?"":"\r\n"+(write?"已为":"可为")+" "+arrows+" 条原有引线补上设备端箭头。")+
       (added==0?"":"\r\n"+(write?"已为":"可为")+" "+added+" 处手工位号补上带箭头的引线。");
   }
 }
}
