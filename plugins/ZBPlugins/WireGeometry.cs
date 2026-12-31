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
        internal int Missing,Shells;
        internal double Effective {get{return Node.Fill>=0?Node.Fill:Missing==0?Calculated:-1;}}
        internal static string Percent(double f){return f>=0?XYZ.Number(f)+"%":"未计算";}
        internal string Report {
            get{return Node.Label+"    "+Wires.Length+" 条连接    原生 "+Percent(Node.Fill)+
                "    可用截面 "+(Node.Area>0?XYZ.Number(Node.Area)+" mm²":"未知")+
                "    已知外径合计截面 "+XYZ.Number(KnownArea)+" mm²"+(Missing>0?"（缺 "+Missing+" 项）":"")+
                "    "+(Missing>0?"占用下限 ":"估算 ")+Percent(Calculated)+
                (Opening>0?"    指定槽口 "+WireRun.Measure(Opening)+"    最大已知外径 "+WireRun.Measure(MaxDiameter):"");}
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
        internal static void Obstacles(WireRun wire,IList<Body> solids,double gap,Action check) {
            var skip=new HashSet<long>(wire.Nodes.Where(n=>n.Duct).Select(n=>n.Parent));
            var p=wire.Points;
            double radius=wire.Diameter/2+gap;
            var seen=new HashSet<long>();
            for(int i=1;i<p.Length;i++){
                if(check!=null && (i&31)==0)check();
                var a=p[i-1];var b=p[i];
                foreach(var body in solids){
                    if(skip.Contains(body.Id) || seen.Contains(body.Id) ||
                       body.Id==wire.Source && i==1 || body.Id==wire.Destination && i==p.Length-1)continue;
                    if(Math.Max(a.X,b.X)+radius<=body.Lo.X || Math.Min(a.X,b.X)-radius>=body.Hi.X ||
                       Math.Max(a.Y,b.Y)+radius<=body.Lo.Y || Math.Min(a.Y,b.Y)-radius>=body.Hi.Y ||
                       Math.Max(a.Z,b.Z)+radius<=body.Lo.Z || Math.Min(a.Z,b.Z)-radius>=body.Hi.Z)continue;
                    if(!body.Inflate(radius).Crosses(a,b))continue;
                    seen.Add(body.Id);
                    wire.Flag(WireMode.Clearance,"外径包络可能碰到 "+body.Label,
                        "第 "+i+" 段，按外径 "+XYZ.Number(wire.Diameter)+" mm 和附加间隙 "+XYZ.Number(gap)+" mm 核对实际轮廓",false,i-1);
                }
            }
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
                var r=new DuctResult{Node=node,Wires=wires,Opening=node.Opening>0?node.Opening:limits.Opening};
                foreach(var g in wires.GroupBy(w=>w.Cable!=""?"C:"+w.Cable:"W:"+w.Id)){
                    double[] ds=g.Select(w=>w.Diameter).Where(d=>d>0).Distinct().ToArray();
                    r.Shells++;
                    if(ds.Length!=1 || g.Any(w=>w.Diameter<=0)){r.Missing++;continue;}
                    r.KnownArea+=Math.PI*ds[0]*ds[0]/4;
                    r.MaxDiameter=Math.Max(r.MaxDiameter,ds[0]);
                }
                if(node.Area>0 && (r.Missing<r.Shells || r.Shells==0))r.Calculated=100*r.KnownArea/node.Area;
                foreach(var w in wires){
                    double occupied=r.Effective>=0?r.Effective:r.Calculated;
                    if(occupied>=limits.Warning)w.Flag(WireMode.Duct,(occupied>=limits.Full?"达到占用上限 ":"达到占用预警 ")+node.Label,r.Report,false,-1,node);
                    if(r.Effective<0)w.Flag(WireMode.Duct,"占用数据不全 "+node.Label,r.Report,true,-1,node);
                    if(node.Duct && r.Opening>0 && w.Diameter>0 && w.Diameter+2*limits.Gap>=r.Opening-.0001)
                        w.Flag(WireMode.Duct,"槽口余量不足 "+node.Label,"指定宽度减外径剩 "+XYZ.Number(r.Opening-w.Diameter)+
                            " mm，单侧要求 "+XYZ.Number(limits.Gap)+" mm。请核对实际进出槽位置",false,-1,node);
                }
                if(wires.Length>1) {
                    foreach(var w in wires){
                        var other=wires.FirstOrDefault(x=>Conflict(x.Group,w.Group));
                        if(other!=null)w.Flag(WireMode.Separation,"不同类别共用 "+node.Label,w.Code+"（"+w.Group+"）与 "+
                            other.Code+"（"+other.Group+"）共用路径，请核对通道和隔板",false,-1,node);
                    }
                }
                yield return r;
            }
        }
        // Detect overlap of parallel, axis-aligned free runs, including paths
        // without node information. A crossing is not a parallel run.
        internal static void Separate(IList<WireRun> rows,WireLimits limits,Action check){
            var active=rows.Where(w=>w.Routed && w.Group!="" && w.Points.Length>=2).ToArray();
            if(!active.Any(w=>w.Group=="动力"))return;
            var runs=new List<Tuple<WireRun,int,Run3D>>();
            foreach(var w in active)for(int i=1;i<w.Points.Length;i++){
                var a=w.Points[i-1];var b=w.Points[i];
                if((a.X!=b.X?1:0)+(a.Y!=b.Y?1:0)+(a.Z!=b.Z?1:0)==1)runs.Add(Tuple.Create(w,i-1,new Run3D(a,b)));
            }
            var pairs=new HashSet<string>();
            foreach(var group in runs.GroupBy(x=>x.Item3.Axis)){
                int k=group.Key;
                var ordered=group.OrderBy(x=>x.Item3.A[k]).ToArray();
                for(int i=0;i<ordered.Length;i++){
                    if(check!=null)check();
                    var a=ordered[i];var u=a.Item3;var w=a.Item1;
                    for(int j=i+1;j<ordered.Length && ordered[j].Item3.A[k]<u.B[k]-.001;j++){
                        var b=ordered[j];var v=b.Item3;var other=b.Item1;
                        if(!Conflict(w.Group,other.Group))continue;
                        double d=Dist(u.A.With(k,0),v.A.With(k,0));
                        if(d>.001 && (limits.Parallel<=0 || d>=limits.Parallel))continue;
                        if(!pairs.Add(Math.Min(w.Id,other.Id)+"/"+Math.Max(w.Id,other.Id)))continue;
                        string issue=d<=.001?"强弱电路径重合":"强弱电平行间距不足";
                        string note="中心距 "+XYZ.Number(d)+" mm，平行 "+XYZ.Number(Math.Min(u.B[k],v.B[k])-v.A[k])+" mm";
                        w.Flag(WireMode.Separation,issue,"与 "+other.Code+" "+note,false,a.Item2);
                        other.Flag(WireMode.Separation,issue,"与 "+w.Code+" "+note,false,b.Item2);
                    }
                }
            }
        }
    }
}
