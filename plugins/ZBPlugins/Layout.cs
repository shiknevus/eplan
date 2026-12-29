using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.Graphics;
namespace ZBPlugins {
 // Compatibility path for the original, calibrated native property placements.
 internal static class Layout {
   internal static bool Matches(Page page,ViewPlacement[] views){
     if(page.Name!="=Y044+Prod.布局图.145.z/7")return false;
     var detail=views.SingleOrDefault(v=>v.ObjectIdentifier==357367);
     return detail!=null && views.Any(v=>v.ObjectIdentifier==309160)
       && !detail.Properties[36507].IsEmpty && detail.Properties[36507].ToString()=="Y044_Breakers";
   }
   internal static bool IsDetail(ViewPlacement view){return view.ObjectIdentifier==357367;}
   internal static bool IsBreaker(string name){return Regex.IsMatch(name,@"^=Y044\+A4-QF\d+$");}
   const int Tag=20215;
   static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
   static bool Near(double a,double b){return Math.Abs(a-b)<0.04;}
   static string NameOf(ViewPart b){var s=b.Source as Function3D;return s==null?"":s.Name;}
   static PropertyPlacement Label(ViewPart b){
     var arr=b.PropertyPlacements.Where(a=>a.DisplayedProperty.AsInt==Tag).ToArray();
     Require(arr.Length==1,"视图部件缺少唯一的设备标识属性 20215。请核对组件标签方案。");
     return arr[0];
   }
   static void CheckView(ViewPlacement v){
     Require(v.ViewDirection.ToString()=="FromFront" && Near(v.Scale,10) && !v.ModelRotated90Degrees && !v.ModelRotated270Degrees,"仅支持本图未旋转的 1∶10 正视图。");
   }
   static void SetLabel(PropertyPlacement a,PointD offset,double height,bool leader){
     if(a.IsVisible && a.TextColorId==1 && Near(a.Height,height) &&
        a.Justification==TextBase.JustificationType.MiddleCenter &&
        Near(a.Location.X,offset.X) && Near(a.Location.Y,offset.Y) &&
        a.IsLeaderLineActivated==leader &&
        (!leader || (a.Pen.ColorId==0 && Math.Abs(a.Pen.Width-0.13)<0.001)))return;
     a.IsVisible=true;a.Height=height;a.TextColorId=1;
     a.Justification=TextBase.JustificationType.MiddleCenter;
     a.Location=offset;a.IsLeaderLineActivated=leader;
     if(leader){var pen=a.Pen;pen.ColorId=0;pen.Width=0.13;a.Pen=pen;}
   }
   // Handle partial manual cleanup. A missing object is harmless; a modified one is protected.
   static List<Placement> Legacy(Placement[] first){
     var old=new List<Placement>();
     string[] names={"QF1","QF2","QF4","QF3","QF5"};
     double[] end={45.24,48.84,52.44,55.08,56.92};
     var all=first.ToLookup(b=>(long)b.ObjectIdentifier);
     for(int i=0;i<5;i++){
       double x=35+i*8.5;
       var txt=all[411967+2*i].FirstOrDefault();
       var seg=all[411968+2*i].FirstOrDefault();
       if(txt!=null){
         var t=txt as Text;
         Require(t!=null&&t.GetDisplayString()==names[i]&&Near(t.Location.X,x)&&Near(t.Location.Y,113)
           &&Near(t.Height,2.2)&&t.TextColorId==1,
           names[i]+" 旧文字与原图不符，已保留。请检查对象 "+txt.ObjectIdentifier+"。");
         old.Add(t);
       }
       if(seg!=null){
         var l=seg as Line;
         Require(l!=null&&Near(l.StartPoint.X,x)&&Near(l.StartPoint.Y,111.1)
           &&Near(l.EndPoint.X,end[i])&&Near(l.EndPoint.Y,103.7),
           names[i]+" 旧引线与原图不符，已保留。请检查对象 "+seg.ObjectIdentifier+"。");
         old.Add(l);
       }
     }

     return old;
   }
   public static string Apply(Page page,Placement[] first,ViewPlacement[] views,bool write,bool detailOnly){
     Require(page!=null && page.Name=="=Y044+Prod.布局图.145.z/7","请打开 Y044 布局图 145.z 第 7 页。");
     var main=views.SingleOrDefault(v=>v.ObjectIdentifier==309160);
     var detail=views.SingleOrDefault(v=>v.ObjectIdentifier==357367);
     Require(main!=null&&detail!=null&&detail.Properties[36507].ToString()=="Y044_Breakers","未找到配套的正视图和 Y044_Breakers 局部视图。");
     if(!detailOnly)CheckView(main);
     CheckView(detail);
     var old=Legacy(first);
     bool stale=!detail.IsUpToDate||(!detailOnly&&!main.IsUpToDate);
     if(write){
       if(!detailOnly&&!main.IsUpToDate)main.Update();
       if(!detail.IsUpToDate)detail.Update();
       Require((detailOnly||main.IsUpToDate)&&detail.IsUpToDate,"视图没有成功刷新。");
     }
     if(!detailOnly){
       var front=main.SubPlacements.OfType<ViewPart>().ToLookup(NameOf);
       foreach(var id in new[]{"-A4","-A5"}){
         var b=front["=Y044+A4"+id].SingleOrDefault(x=>((Function3D)x.Source).ArticleReferences.Length>0);
         Require(b!=null,"缺少主视图设备 "+id);
         var a=Label(b);
         Require(a.GetDisplayString()==id,"主视图属性与设备不符。");
         // A5's open left panel avoids the ventilation grille. Preserve user offsets.
         if(write && (!a.IsVisible || a.TextColorId!=1 || !Near(a.Height,24))) SetLabel(a,a.Location,24,false);
       }
     }
     var parts=detail.SubPlacements.OfType<ViewPart>().Where(b=>IsBreaker(NameOf(b))).ToArray();
     var items=parts.GroupBy(NameOf).Select(grp=>{
       var roots=grp.Where(b=>((Function3D)b.Source).ArticleReferences.Length>0).ToArray();
       Require(roots.Length==1,"无法确定主部件 "+grp.Key);
       var root=roots[0];var no=((Function3D)root.Source).ArticleReferences[0].PartNr;
       bool one=no=="IC65N-D16A-1P";
       Require(one||no=="IC65N-D63A-2P"||no=="IC65N-D32A-2P","未标定的断路器宏 "+no);
       // Pick the top subcomponent of the 1P macro so its leader terminates at the top edge.
       var target=one?grp.SingleOrDefault(z=>Near(z.Location.Y-root.Location.Y,8.62)&&Near(z.Location.X-root.Location.X,0.64)):root;
       Require(target!=null,"单极开关上端几何已变化，请核对部件宏。");
       var label=Label(target);
       var tag=label.GetDisplayString();
       Require(grp.Key.EndsWith(tag)&&tag.StartsWith("-QF"),"位号不匹配 "+grp.Key);
       var labels=grp.SelectMany(z=>z.PropertyPlacements).Where(q=>q.DisplayedProperty.AsInt==Tag).ToArray();
       Require(labels.All(a=>a.GetDisplayString()==tag),"同一组件内存在不同位号。");
       return new {target,label,tag,one,labels,center=root.Location.X+(one?0.94:1.82),top=root.Location.Y+(one?8.9:9.4)};
     }).OrderBy(q=>q.center).ToArray();
     Require(items.Length>0&&items.Length<=6,"局部视图支持一排 1 至 6 个断路器。");
     var r=detail.Rectangle;var ll=r.LowerLeftCorner;var ur=r.UpperRightCorner;
     Require(Near(ur.X-ll.X,45)&&Near(ur.Y-ll.Y,30),"局部视图尺寸与模板不符。");
     double y=items.Max(q=>q.top)+9.58;
     double gap=Math.Max(8.5,items.Max(q=>q.tag.Length)*1.65+1.6);
     double mid=Math.Round(items.Average(q=>q.center),0);
     double start=mid-gap*(items.Length-1)*0.5;
     Require(items.All(q=>Math.Abs(q.top+9.58-y)<0.65)&&y<=ur.Y+0.35&&y>ll.Y+12&&start-gap*.42>ll.X && start+gap*(items.Length-1+.42)<ur.X,"可用空间不足，已停止排版。");
     for(int i=1;i<items.Length;i++)Require(items[i].center-items[i-1].center>1.3,"设备投影重叠。");
     foreach(var t in first.OfType<Text>()){
       if(!old.Any(z=>z.ObjectIdentifier==t.ObjectIdentifier)&&Math.Abs(t.Location.Y-y)<3.2&&t.Location.X>start-gap&&t.Location.X<start+gap*items.Length)
         throw new InvalidOperationException("拟排版区域存在其他文字，请核对。");
     }
     int textCount=old.OfType<Text>().Count(), lineCount=old.OfType<Line>().Count();
     if(write){
       for(int i=0;i<items.Length;i++){
         var q=items[i];
         foreach(var a in q.labels)if(a.ObjectIdentifier!=q.label.ObjectIdentifier && a.IsVisible)a.IsVisible=false;
         // Local property origins, in model mm, measured from the macro's projection.
         var p=q.target.Location;
         var point=new PointD((start+gap*i-p.X)*detail.Scale-(q.one?3:18.2),(y-p.Y)*detail.Scale-(q.one?1.35:47));
         SetLabel(q.label,point,22,true);
         var check=Label(q.target);
         Require(check.IsVisible && check.IsLeaderLineActivated && check.GetDisplayString()==q.tag && Near(check.Location.X,point.X)&&Near(check.Location.Y,point.Y)
           && q.labels.Count(a=>a.IsVisible)==1,"属性回读失败 "+q.tag);
       }
       foreach(var obj in old)obj.Remove();
     }
     return (detailOnly?"":"A4、A5 保留原生位号和位置。"+Environment.NewLine)+"断路器从左到右为 "+string.Join("  ",items.Select(q=>q.tag))+
       Environment.NewLine+(write?"已排版":"预计排版")+" "+items.Length+" 个断路器原生位号和引线。"+(old.Count==0?"":(write?"已替换":"将替换")+" "+textCount+" 个旧文字和 "+lineCount+" 条旧引线。")+
       (stale&&!write?"\r\n有过期视图，执行时会先刷新并重新检查。":"");
   }
 }
}
