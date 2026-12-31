using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ZBPlugins.Wiring {
    // All geometry crossing the SDK boundary uses installation-space coordinates
    // in mm. Quantize once so that mirrored transforms share exact graph nodes.
    internal struct XYZ : IEquatable<XYZ> {
        internal readonly double X,Y,Z;
        internal XYZ(double x,double y,double z) {
            X=Mm(x);Y=Mm(y);Z=Mm(z);
        }
        internal static double Mm(double a) {
            if(Double.IsInfinity(a) || Double.IsNaN(a))throw new ArgumentException("三维坐标或距离无效。");
            return Math.Round(a,3,MidpointRounding.AwayFromZero);
        }
        internal double this[int i] {get{return i==0?X:i==1?Y:Z;}}
        internal XYZ With(int i,double v){return new XYZ(i==0?v:X,i==1?v:Y,i==2?v:Z);}
        internal XYZ Project(int normal){return normal==2?this:normal==1?new XYZ(X,Z,Y):new XYZ(Y,Z,X);}
        internal XYZ Restore(int normal){return normal==2?this:normal==1?new XYZ(X,Z,Y):new XYZ(Z,X,Y);}
        internal double Distance(XYZ p){return Math.Abs(X-p.X)+Math.Abs(Y-p.Y)+Math.Abs(Z-p.Z);}
        internal static string Number(double n){return n.ToString("0.###",CultureInfo.InvariantCulture);}
        public override string ToString(){return Number(X)+", "+Number(Y)+", "+Number(Z);}
        public bool Equals(XYZ p){return X==p.X && Y==p.Y && Z==p.Z;}
        public override bool Equals(object obj){return obj is XYZ && Equals((XYZ)obj);}
        public override int GetHashCode(){unchecked{return (X.GetHashCode()*397^Y.GetHashCode())*397^Z.GetHashCode();}}
    }

    // A direction is a unit vector, not a point. Preserve oblique connector
    // axes until projecting the real lead-out into installation-space mm.
    internal struct Direction3 {
        internal readonly double X,Y,Z;
        internal Direction3(double x,double y,double z) {
            double len=Math.Sqrt(x*x+y*y+z*z);
            if(Double.IsInfinity(len) || Double.IsNaN(len))throw new ArgumentException("连接点方向无效。");
            X=len<1e-8?0:x/len;Y=len<1e-8?0:y/len;Z=len<1e-8?0:z/len;
        }
        internal bool Valid {get{return X!=0 || Y!=0 || Z!=0;}}
        internal int Axis {get{
            for(int i=0;i<3;i++)if(Math.Abs(this[i])>1-1e-12)return (i+1)*Math.Sign(this[i]);
            return 0;
        }}
        internal double this[int i] {get{return i==0?X:i==1?Y:Z;}}
        internal static Direction3 Along(int d) {
            return new Direction3(Math.Abs(d)==1?d:0,Math.Abs(d)==2?d:0,Math.Abs(d)==3?d:0);
        }
        internal XYZ Travel(XYZ start,double length) {
            return new XYZ(start.X+length*X,start.Y+length*Y,start.Z+length*Z);
        }
        public override string ToString(){
            return !Valid || Axis!=0?Port.AxisName(Axis):"("+XYZ.Number(X)+", "+XYZ.Number(Y)+", "+XYZ.Number(Z)+")";
        }
    }

    internal sealed class Body {
        internal readonly long Id;
        internal readonly string Label;
        internal XYZ Lo {get;private set;}
        internal XYZ Hi {get;private set;}
        internal XYZ Center {get{return new XYZ((Lo.X+Hi.X)/2,(Lo.Y+Hi.Y)/2,(Lo.Z+Hi.Z)/2);}}
        internal Body(long id,string label,XYZ lo,XYZ hi) {
            if(lo.X>hi.X || lo.Y>hi.Y || lo.Z>hi.Z)throw new ArgumentException("三维外框无效 "+label);
            Id=id;Label=label;Lo=lo;Hi=hi;
        }
        internal void Include(XYZ min,XYZ max) {
            Lo=new XYZ(Math.Min(Lo.X,min.X),Math.Min(Lo.Y,min.Y),Math.Min(Lo.Z,min.Z));
            Hi=new XYZ(Math.Max(Hi.X,max.X),Math.Max(Hi.Y,max.Y),Math.Max(Hi.Z,max.Z));
        }
        internal Body Inflate(double gap) {
            return new Body(Id,Label,new XYZ(Lo.X-gap,Lo.Y-gap,Lo.Z-gap),new XYZ(Hi.X+gap,Hi.Y+gap,Hi.Z+gap));
        }
        internal Body Project(int n){return new Body(Id,Label,Lo.Project(n),Hi.Project(n));}
        // Applies to a point or an axis-aligned line only. A run may touch the
        // clearance boundary but may never cut across the inflated interior.
        internal bool Blocks(XYZ a,XYZ b) {
            for(int i=0;i<3;i++)
                if(Math.Min(a[i],b[i])>=Hi[i] || Math.Max(a[i],b[i])<=Lo[i])return false;
            return true;
        }
        // The lead can be tilted. A diagonal segment's bounding box alone
        // would flag parts in the unoccupied corners of that box.
        internal bool Crosses(XYZ a,XYZ b) {
            double enter=0,leave=1;
            for(int i=0;i<3;i++) {
                double delta=b[i]-a[i];
                if(delta==0) {if(a[i]<=Lo[i] || a[i]>=Hi[i])return false;continue;}
                double x=(Lo[i]-a[i])/delta,y=(Hi[i]-a[i])/delta;
                enter=Math.Max(enter,Math.Min(x,y));leave=Math.Min(leave,Math.Max(x,y));
                if(enter>=leave)return false;
            }
            return true;
        }
        internal double Limit(XYZ p,Direction3 v,double distance) {
            double enter=0,leave=distance;
            for(int i=0;i<3;i++) {
                if(Math.Abs(v[i])<1e-8) {
                    if(p[i]<=Lo[i] || p[i]>=Hi[i])return distance;
                    continue;
                }
                double a=(Lo[i]-p[i])/v[i],b=(Hi[i]-p[i])/v[i];
                enter=Math.Max(enter,Math.Min(a,b));leave=Math.Min(leave,Math.Max(a,b));
                if(enter>=leave)return distance;
            }
            // If a pin already starts within the clearance apron of a
            // neighbouring solid, test its actual lead and final outlet.
            return enter==0?distance:enter;
        }
        internal double Distance(XYZ p) {
            double sum=0;
            for(int i=0;i<3;i++)sum+=Math.Max(0,Math.Max(Lo[i]-p[i],p[i]-Hi[i]));
            return sum;
        }
        internal double Escape(XYZ p,Direction3 v) {
            if(Distance(p)>0)return 0;
            double distance=Double.PositiveInfinity;
            for(int i=0;i<3;i++)if(Math.Abs(v[i])>1e-8)
                distance=Math.Min(distance,((v[i]>0?Hi:Lo)[i]-p[i])/v[i]);
            return distance;
        }
    }

    internal sealed class Port {
        internal string Key,Name,Pin,Connector;
        internal XYZ Point;
        internal Body Owner;
        // ±1, ±2 and ±3 stand for signed world X,Y,Z. 0 means an exact
        // waypoint, or a part without a defined exit direction.
        internal int Direction,Normal,Preferred;
        internal Direction3 Vector;
        internal bool Partner;
        internal Direction3 Original {get{return Vector.Valid?Vector:Direction3.Along(Direction);}}
        internal bool SamePin(Port p) {
            return Key==p.Key && Name==p.Name && Pin==p.Pin && (Connector??"")==(p.Connector??"") &&
                Point.Equals(p.Point) && Preferred==p.Preferred &&
                Original.Equals(p.Original);
        }
        internal string ShortName {
            get {string s=Name??"";int i=s.LastIndexOf('-');return i>=0 && i+1<s.Length?s.Substring(i+1):s.TrimStart('=','+');}
        }
        internal string PointName {get{return String.IsNullOrWhiteSpace(Connector)?Pin:Connector+":"+Pin;}}
        internal string Terminal {get{return ShortName+" / "+PointName;}}
        internal static string AxisName(int d){return d==0?"—":(d>0?"+":"-")+"XYZ"[Math.Abs(d)-1];}
        internal string Label {get{return Name+" / "+PointName;}}
        internal XYZ Exit(double offset,int d) {
            if(Owner==null)return Point;
            if(d==0)throw new InvalidOperationException(Label+" 未定义出线方向，请指定方向。");
            int axis=Math.Abs(d)-1;
            return Point.With(axis,d>0?Math.Max(Point[axis],Owner.Hi[axis])+offset:
                Math.Min(Point[axis],Owner.Lo[axis])-offset);
        }
    }

    internal sealed class Run3D {
        internal readonly XYZ A,B;
        internal readonly int Axis;
        internal readonly bool Existing;
        internal double Length {get{return B[Axis]-A[Axis];}}
        internal Run3D(XYZ a,XYZ b,bool existing=false) {
            Axis=a.X!=b.X?0:a.Y!=b.Y?1:2;
            if(a.Equals(b) || !a.With(Axis,b[Axis]).Equals(b))
                throw new ArgumentException("路径必须为非零正交线段。");
            A=a[Axis]<b[Axis]?a:b;B=a[Axis]<b[Axis]?b:a;Existing=existing;
        }
        internal bool Covers(double pos){return pos>=A[Axis] && pos<=B[Axis];}
        internal bool SameLine(Run3D r) {
            return Axis==r.Axis && A.With(Axis,r.A[Axis]).Equals(r.A);
        }
        internal bool SameAs(Run3D r){return Existing==r.Existing && A.Equals(r.A) && B.Equals(r.B);}
        internal static IEnumerable<Run3D> Combine(IEnumerable<Run3D> raw,IList<Run3D> old) {
            // Collapse runs shared by many pins. Introduce real endpoints at
            // branches so routing does not rely on a visual crossing.
            var merged=new List<Run3D>();
            foreach(var group in raw.GroupBy(r=>new{r.Axis,Base=r.A.With(r.Axis,0)})) {
                int k=group.Key.Axis;
                Run3D current=null;
                foreach(var r in group.OrderBy(s=>s.A[k])) {
                    if(current==null || r.A[k]>current.B[k]) {
                        if(current!=null)merged.Add(current);
                        current=r;
                    } else if(r.B[k]>current.B[k])current=new Run3D(current.A,r.B);
                }
                if(current!=null)merged.Add(current);
            }
            foreach(var line in merged.OrderBy(r=>r.Axis).ThenBy(r=>r.A.X).ThenBy(r=>r.A.Y).ThenBy(r=>r.A.Z)) {
                int k=line.Axis;
                var cuts=new SortedSet<double>{line.A[k],line.B[k]};
                foreach(var other in merged) {
                    if(other.Axis==k)continue;
                    int common=3-other.Axis-k;
                    if(line.A[common]==other.A[common] && other.Covers(line.A[other.Axis]) && line.Covers(other.A[k]))
                        cuts.Add(other.A[k]);
                }
                // Existing manual or automatic runs are immutable. Subtract
                // covered intervals even when endpoints or orientation differ.
                var occupied=old.Where(r=>line.SameLine(r) && r.B[k]>line.A[k] && r.A[k]<line.B[k]).ToArray();
                foreach(var r in occupied) {
                    if(line.Covers(r.A[k]))cuts.Add(r.A[k]);
                    if(line.Covers(r.B[k]))cuts.Add(r.B[k]);
                }
                double start=line.A[k];
                foreach(double end in cuts.Skip(1)) {
                    yield return new Run3D(line.A.With(k,start),line.A.With(k,end),occupied.Any(r=>r.Covers((start+end)/2)));
                    start=end;
                }
            }
        }
    }

    internal sealed class RouteLink {
        internal string Key,Number;
        internal Port From,To;
        internal bool Routed,Picked;
        internal XYZ[] Trace=new XYZ[0];
        internal bool Has(Port p){return From==p || To==p;}
        internal bool Touches(long owner){return (From.Owner!=null && From.Owner.Id==owner) || (To.Owner!=null && To.Owner.Id==owner);}
    }

    internal sealed partial class RouteScene {
        internal readonly List<RouteLink> Links=new List<RouteLink>();
        internal readonly List<Port> Ports=new List<Port>();
        internal readonly List<Body> Bodies=new List<Body>();
        internal readonly List<Run3D> Existing=new List<Run3D>();
    }
}
