using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed class WireLimits {
        internal double Warning=70,Full=80,Gap,Parallel,Opening;
        internal void Validate(){
            if(!(Warning>=0 && Full>Warning && Full<=100 && Gap>=0 && Gap<=10000 &&
                Parallel>=0 && Parallel<=10000 && Opening>=0 && Opening<=10000))
                throw new ArgumentException("请检查 0 ≤ 预警 < 上限 ≤ 100，以及间隙、平行间距和槽口宽度。");
        }
    }
    internal sealed class DuctResult {
        internal WireNode Node;
        internal WireRun[] Wires;
        internal double KnownArea,MaxDiameter,Calculated=-1,Opening;
        internal int Missing,Shells,Entries,Warnings;
        internal string WidthSource="";
        internal string State {get{return Warnings>0?"槽口待复核":Effective<0?"资料不足":"";}}
        internal double Effective {get{return Node.Fill>=0?Node.Fill:Missing==0?Calculated:-1;}}
        internal static string Percent(double f){return f>=0?XYZ.Number(f)+"%":"未计算";}
        internal string Report {
            get{return Node.Label+"    "+Wires.Length+" 条连接    原生 "+Percent(Node.Fill)+
                "    可用截面 "+(Node.Area>0?XYZ.Number(Node.Area)+" mm²":"未知")+
                "    已知外径合计截面 "+XYZ.Number(KnownArea)+" mm²"+(Missing>0?"（缺 "+Missing+" 项）":"")+
                "    "+(Missing>0?"占用下限 ":"估算 ")+Percent(Calculated)+
                (Opening>0?"    "+WidthSource+"槽口 "+WireRun.Measure(Opening)+"    最大已知外径 "+WireRun.Measure(MaxDiameter):"");}
        }
    }
    internal static class WireGeometry {
        internal static double Millimetres(string value,bool requireUnit=false) {
            var m=Regex.Match(value??"",requireUnit?@"^\s*(\d+(?:[.,]\d+)?)\s*(?:mm|毫米)\s*$":
                @"^\s*(\d+(?:[.,]\d+)?)\s*(?:mm|毫米)?\s*$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            double v;
            return m.Success && Double.TryParse(m.Groups[1].Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out v) && v>0 && v<=1000000?v:0;
        }
        internal static double Dist(XYZ a,XYZ b){
            double x=a.X-b.X,y=a.Y-b.Y,z=a.Z-b.Z;return Math.Sqrt(x*x+y*y+z*z);
        }
        internal static double Length(IList<XYZ> points){
            double length=0;for(int i=1;i<points.Count;i++)length+=Dist(points[i-1],points[i]);return length;
        }
        internal static string Guess(string description){
            var d=description??"";
            if(Regex.IsMatch(d,@"光纤|光缆|\bfib(er|re)\b",RegexOptions.IgnoreCase))return "光纤";
            if(Regex.IsMatch(d,@"模拟量|模拟信号|采样|[04]\s*[-~～]\s*20\s*mA|[Aa]nalog",RegexOptions.IgnoreCase))return "模拟";
            if(Regex.IsMatch(d,@"通信|通讯|网线|以太网|\b(CAN|LAN|Ethernet|Profinet|RS[- ]?(232|485|422))\b",RegexOptions.IgnoreCase))return "通信";
            if(Regex.IsMatch(d,@"动力|主回路|^L[123]$|电机供电",RegexOptions.IgnoreCase))return "动力";
            if(Regex.IsMatch(d,@"控制线|数字量|开关量|控制回路",RegexOptions.IgnoreCase))return "控制";
            return "";
        }
        internal static bool Conflict(string a,string b){
            return (a=="动力" && (b=="控制" || b=="模拟" || b=="通信")) ||
                (b=="动力" && (a=="控制" || a=="模拟" || a=="通信"));
        }
        // Required tangent run on both sides of a turn with centreline radius R.
        // Adjacent turns must share the intervening straight, even for an S bend.
        internal static void Bends(WireRun wire) {
            if(wire.Radius<=0){wire.Flag(WireMode.Bend,"缺少最小弯曲半径","请核对部件数据或指定本次使用的半径",true);return;}
            var p=wire.Points;
            var ix=new List<int>();
            for(int k=0;k<p.Length;k++){
                if(ix.Count>0 && p[ix.Last()].Equals(p[k]))continue;
                while(ix.Count>=2) {
                    var a=p[ix[ix.Count-2]];var b=p[ix.Last()];
                    if(Cos(a,b,p[k])<.99999999)break;
                    ix.RemoveAt(ix.Count-1);
                }
                ix.Add(k);
            }
            double used=0;
            for(int i=1;i<ix.Count;i++) {
                int pos=ix[i];
                var previous=p[ix[i-1]];var point=p[pos];
                double cos=i==ix.Count-1?1:Cos(previous,point,p[ix[i+1]]);
                double need=cos<=-.999999?Double.PositiveInfinity:wire.Radius*Math.Sqrt((1-cos)/(1+cos));
                double free=Dist(previous,point);
                if(Double.IsInfinity(need))
                    wire.Flag(WireMode.Bend,"路径折返","请检查 "+point+" mm 处的转向",false,pos);
                else if(used+need>free+.01)
                    wire.Flag(WireMode.Bend,"弯曲空间不足","第 "+(ix[i-1]+1)+" 至 "+(pos+1)+" 点间有 "+
                        XYZ.Number(free)+" mm，半径 "+XYZ.Number(wire.Radius)+" mm 需切线长度 "+XYZ.Number(used+need)+" mm",
                        false,used>need?ix[i-1]:pos);
                used=Double.IsInfinity(need)?0:need;
            }
        }
        static double Cos(XYZ a,XYZ b,XYZ c) {
            double d=Dist(a,b)*Dist(b,c);
            if(d<=0)return 1;
            return Math.Min(1,Math.Max(-1,((b.X-a.X)*(c.X-b.X)+(b.Y-a.Y)*(c.Y-b.Y)+(b.Z-a.Z)*(c.Z-b.Z))/d));
        }
        internal static void Obstacles(WireRun wire,Body[] solids,double gap,Action check) {
            if(solids.Length==0)return;
            var skip=new HashSet<long>(wire.Nodes.Where(n=>n.Duct).Select(n=>n.Parent));
            var p=wire.Points;
            double radius=wire.Diameter/2+gap;
            var seen=new HashSet<long>();
            for(int i=1;i<p.Length;i++){
                if(check!=null && (i&31)==0)check();
                var a=p[i-1];var b=p[i];
                // Reject distant bodies before doing any ID lookups. Compute
                // the clearance bounds once per leg without rounding them.
                double left=Math.Min(a.X,b.X)-radius,right=Math.Max(a.X,b.X)+radius;
                double front=Math.Min(a.Y,b.Y)-radius,back=Math.Max(a.Y,b.Y)+radius;
                double bottom=Math.Min(a.Z,b.Z)-radius,top=Math.Max(a.Z,b.Z)+radius;
                foreach(var body in solids){
                    if(right<=body.Lo.X || left>=body.Hi.X || back<=body.Lo.Y || front>=body.Hi.Y ||
                        top<=body.Lo.Z || bottom>=body.Hi.Z)continue;
                    if(skip.Contains(body.Id) || seen.Contains(body.Id) ||
                       body.Id==wire.Source && i==1 || body.Id==wire.Destination && i==p.Length-1)continue;
                    if(!body.Inflate(radius).Crosses(a,b))continue;
                    seen.Add(body.Id);
                    wire.Flag(WireMode.Clearance,"外径包络可能碰到 "+body.Label,
                        "第 "+i+" 段，按外径 "+XYZ.Number(wire.Diameter)+" mm 和附加间隙 "+XYZ.Number(gap)+" mm 核对实际轮廓",false,i-1);
                }
            }
        }
        internal static void AddSlot(WireRun wire,WireNode node,XYZ point,bool start){
            // Do not interpret internal transitions between network segments
            // as an exit through the wall of a duct.
            var a=node.A;var b=node.B;
            int axis=a.X!=b.X?0:a.Y!=b.Y?1:2;
            if(a.Equals(b) || !a.With(axis,b[axis]).Equals(b))return;
            int step=start?-1:1;
            int at=start?Array.IndexOf(wire.Points,point):Array.LastIndexOf(wire.Points,point);
            if(at<0)return;
            int outside=at+step;
            while(outside>=0 && outside<wire.Points.Length && wire.Points[outside].Equals(point))outside+=step;
            if(outside<0 || outside>=wire.Points.Length)return;
            var adjacent=wire.Points[outside];
            int side=Enumerable.Range(0,3).OrderByDescending(i=>Math.Abs(adjacent[i]-point[i])).First();
            if(side==axis || Math.Abs(adjacent[side]-point[side])<.01)return;
            wire.Slots.Add(new WireSlot{Wire=wire,Node=node,At=at,Point=point,Axis=axis,
                Side=(side+1)*Math.Sign(adjacent[side]-point[side])});
        }
        static void Slots(DuctResult result,WireLimits limits,Action check){
            var node=result.Node;
            if(!node.Duct)return;
            var slots=result.Wires.SelectMany(w=>w.Slots).Where(s=>s.Node==node).ToArray();
            result.Entries=slots.Length;
            var warned=new HashSet<WireRun>();
            double opening=result.Opening,pitch=opening+node.Finger;
            var bySide=node.Finger<=0 || opening<=0?null:slots.Where(t=>t.Wire.Diameter>0).ToLookup(t=>t.Side);
            var clusters=new Dictionary<Tuple<int,int,double>,string>();
            foreach(var s in slots){
                if(check!=null)check();
                var w=s.Wire;
                if(w.Diameter<=0 || opening<=0){
                    w.Flag(WireMode.Duct,"槽口数据不全 "+node.Label,"请核对槽口宽度和绝缘外径",true,s.At,node);
                    continue;
                }
                if(w.Diameter+2*limits.Gap>=opening-.0001){
                    warned.Add(w);
                    w.Flag(WireMode.Duct,"槽口余量不足 "+node.Label,result.WidthSource+"槽宽 "+XYZ.Number(opening)+
                        " mm，外径 "+XYZ.Number(w.Diameter)+" mm，单侧间隙要求 "+XYZ.Number(limits.Gap)+" mm。请核对实际进出槽位置",false,s.At,node);
                    continue;
                }
                if(bySide==null || warned.Contains(w))continue;
                // Slot phase and real layering are unknown. Within one
                // pitch, report a same-side cluster only as a review item.
                double position=s.Point[s.Axis];
                var key=Tuple.Create(s.Side,s.Axis,position);
                string detail;
                if(!clusters.TryGetValue(key,out detail)){
                    var close=bySide[s.Side].Where(t=>t.Axis==s.Axis && Math.Abs(t.Point[s.Axis]-position)<pitch/2+.001)
                        .GroupBy(t=>t.Wire.Sheath).ToArray();
                    double total=close.Sum(g=>g.Max(t=>t.Wire.Diameter));
                    detail=close.Length<2 || total+limits.Gap*2<=opening?null:"半个齿距内 "+close.Length+
                        " 根，若在同一槽口单层并排需 "+XYZ.Number(total)+" mm，槽宽 "+XYZ.Number(opening)+
                        " mm。请核对实际槽口、分层和分流位置";
                    clusters.Add(key,detail);
                }
                if(detail==null)continue;
                warned.Add(w);
                w.Flag(WireMode.Duct,"同侧进出槽集中 "+node.Label,detail,false,s.At,node);
            }
            result.Warnings=warned.Count;
        }
        internal static IEnumerable<DuctResult> Occupation(IList<WireRun> rows,IEnumerable<WireNode> nodes,WireLimits limits,Action check) {
            limits.Validate();
            // Always include hidden connections. Never add the same cable sheath
            // once per core, or a route node repeated at both ends of a span.
            var usage=rows.Where(w=>w.Id!=0 && w.Routed).SelectMany(w=>w.Nodes.Select(n=>n.Id).Distinct()
                .Select(n=>new{Id=n,W=w})).ToLookup(x=>x.Id,x=>x.W);
            foreach(var node in nodes) {
                if(check!=null)check();
                var wires=usage[node.Id].ToArray();
                if(!node.Duct && wires.Length==0 && node.Area==0)continue;
                var r=new DuctResult{Node=node,Wires=wires,Opening=node.Opening>0?node.Opening:node.Slot>0?node.Slot:limits.Opening,
                    WidthSource=node.Opening>0?"本段指定":node.Slot>0?"部件":"默认"};
                foreach(var g in wires.GroupBy(w=>w.Sheath)){
                    double[] ds=g.Select(w=>w.Diameter).Where(d=>d>0).Distinct().ToArray();
                    r.Shells++;
                    if(ds.Length!=1 || g.Any(w=>w.Diameter<=0)){r.Missing++;continue;}
                    r.KnownArea+=Math.PI*ds[0]*ds[0]/4;
                    r.MaxDiameter=Math.Max(r.MaxDiameter,ds[0]);
                }
                if(node.Area>0 && (r.Missing<r.Shells || r.Shells==0))r.Calculated=100*r.KnownArea/node.Area;
                double occupied=r.Effective>=0?r.Effective:r.Calculated;
                string report=occupied>=limits.Warning || r.Effective<0 && !node.Curved?r.Report:null;
                foreach(var w in wires){
                    if(w.Group!="" && (node.Allowed!="" && node.Allowed!=w.Group || node.Denied==w.Group))
                        w.Flag(WireMode.Separation,"不符合通道规则 "+node.Label,w.Category+"，"+node.Rule,false,-1,node);
                    if(occupied>=limits.Warning)w.Flag(WireMode.Duct,(occupied>=limits.Full?"达到占用上限 ":"达到占用预警 ")+node.Label,report,false,-1,node);
                    if(r.Effective<0 && !node.Curved)w.Flag(WireMode.Duct,"占用数据不全 "+node.Label,report,true,-1,node);
                }
                Slots(r,limits,check);
                if(wires.Length>1) {
                    var power=wires.FirstOrDefault(x=>x.Group=="动力");
                    var sensitive=wires.FirstOrDefault(x=>Conflict("动力",x.Group));
                    foreach(var w in wires){
                        var other=w.Group=="动力"?sensitive:Conflict("动力",w.Group)?power:null;
                        if(other!=null)w.Flag(WireMode.Separation,"不同类别共用 "+node.Label,w.Code+"（"+w.Group+"）与 "+
                            other.Code+"（"+other.Group+"）共用路径，请核对通道和隔板",false,-1,node);
                    }
                }
                yield return r;
            }
        }
        sealed class Leg {
            internal readonly WireRun Wire;
            internal readonly int Index,Axis;
            internal readonly XYZ Start,End;
            internal readonly Direction3 Unit;
            internal readonly double Length;
            internal Leg(WireRun wire,int at){
                Wire=wire;Index=at;
                var a=wire.Points[at];var b=wire.Points[at+1];
                int k=0;
                for(int i=1;i<3;i++)if(Math.Abs(b[i]-a[i])>Math.Abs(b[k]-a[k])+.00001)k=i;
                Axis=k;
                Start=a[k]<b[k]?a:b;End=a[k]<b[k]?b:a;
                Length=Dist(Start,End);
                Unit=new Direction3(End.X-Start.X,End.Y-Start.Y,End.Z-Start.Z);
            }
        }
        sealed class ParallelRun {
            internal Leg First,Second;
            internal double Distance,Overlap,Center,Offset;
            internal void Report(){
                string issue=Distance<=.001?"强弱电路径重合":"强弱电平行间距不足";
                string note="中心距 "+XYZ.Number(Distance)+" mm，平行 "+XYZ.Number(Overlap)+" mm";
                First.Wire.Flag(WireMode.Separation,issue,"与 "+Second.Wire.Code+" "+note,false,First.Index,
                    point:First.Unit.Travel(First.Start,Center));
                Second.Wire.Flag(WireMode.Separation,issue,"与 "+First.Wire.Code+" "+note,false,Second.Index,
                    point:Second.Unit.Travel(Second.Start,Center-Offset));
            }
        }
        // Sweep along the dominant coordinate. Project onto the actual
        // 3D axis to handle reversed, oblique and offset parallel runs.
        // A crossing, point contact or end-to-end extension is not overlap.
        internal static void Separate(IList<WireRun> rows,WireLimits limits,Action check){
            var active=rows.Where(w=>w.Routed && (w.Group=="动力" || Conflict("动力",w.Group)) && w.Points.Length>=2).ToArray();
            if(!active.Any(w=>w.Group=="动力") || !active.Any(w=>w.Group!="动力"))return;
            var runs=new List<Leg>();
            foreach(var w in active)for(int i=1;i<w.Points.Length;i++){
                if(!w.Points[i-1].Equals(w.Points[i]))runs.Add(new Leg(w,i-1));
            }
            var pairs=new Dictionary<WireRun,Dictionary<WireRun,ParallelRun>>();
            double range=Math.Max(.001,limits.Parallel);
            foreach(var group in runs.GroupBy(x=>x.Axis)){
                int k=group.Key;
                var ordered=group.OrderBy(x=>x.Start[k]).ToArray();
                // Traverse the opposite category only. Advancing both cursors
                // in the original stable order preserves ties at shared nodes.
                var mains=ordered.Where(x=>x.Wire.Group=="动力").ToArray();
                if(mains.Length==0 || mains.Length==ordered.Length)continue;
                var signals=ordered.Where(x=>x.Wire.Group!="动力").ToArray();
                int mainIndex=0,signalIndex=0;
                for(int i=0;i<ordered.Length;i++){
                    if(check!=null)check();
                    var a=ordered[i];var u=a.Unit;
                    bool power=a.Wire.Group=="动力";
                    if(power)mainIndex++;else signalIndex++;
                    var other=power?signals:mains;
                    double limit=a.End[k]+range;
                    for(int j=power?signalIndex:mainIndex;j<other.Length && other[j].Start[k]<=limit;j++){
                        var b=other[j];var v=b.Unit;
                        if(Math.Abs(u.X-v.X)>1e-6 ||
                            Math.Abs(u.Y-v.Y)>1e-6 || Math.Abs(u.Z-v.Z)>1e-6)continue;
                        double x=b.Start.X-a.Start.X,y=b.Start.Y-a.Start.Y,z=b.Start.Z-a.Start.Z;
                        double t=x*u.X+y*u.Y+z*u.Z;
                        double lo=Math.Max(0,t),hi=Math.Min(a.Length,t+b.Length);
                        if(hi-lo<=.001)continue;
                        x-=t*u.X;y-=t*u.Y;z-=t*u.Z;
                        double distance2=x*x+y*y+z*z;
                        if(distance2>range*range+1e-10)continue;
                        double d=Math.Sqrt(distance2);
                        if(d>.001 && d>=limits.Parallel)continue;
                        var main=power?a.Wire:b.Wire;var weak=power?b.Wire:a.Wire;
                        Dictionary<WireRun,ParallelRun> related;
                        if(!pairs.TryGetValue(main,out related))pairs[main]=related=new Dictionary<WireRun,ParallelRun>();
                        ParallelRun best;
                        if(!related.TryGetValue(weak,out best))related[weak]=best=new ParallelRun();
                        else if(d>best.Distance+.000001 || Math.Abs(d-best.Distance)<=.000001 && hi-lo<=best.Overlap)continue;
                        best.First=a;best.Second=b;best.Distance=d;best.Overlap=hi-lo;best.Offset=t;best.Center=(lo+hi)/2;
                    }
                }
            }
            foreach(var list in pairs.Values){
                if(check!=null)check();
                foreach(var best in list.Values)best.Report();
            }
        }
    }
}
