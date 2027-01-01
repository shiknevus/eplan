using System;
using System.Collections.Generic;
using System.Linq;

namespace ZBPlugins.Wiring {
    // Sparse, three-axis fallback for two outlets on different sides of
    // a panel. Insert coordinates only for obstacles actually encountered.
    // The last collision check always uses the complete installation space.
    internal sealed class RouteDetour {
        readonly XYZ start,end;
        readonly Direction3 from,to;
        readonly int preferFrom,preferTo;
        readonly double bend;
        readonly List<Body> active=new List<Body>();
        readonly SortedSet<double>[] levels={new SortedSet<double>(),new SortedSet<double>(),new SortedSet<double>()};
        readonly int[] strides=new int[3];
        double[][] values;
        byte[] blocked;
        int count,goal;
        struct Entry:IComparable<Entry> {
            internal int State;
            internal double Estimate,Cost;
            public int CompareTo(Entry x) {
                int order=Estimate.CompareTo(x.Estimate);
                if(order==0)order=x.Cost.CompareTo(Cost);
                return order==0?State.CompareTo(x.State):order;
            }
        }
        internal RouteDetour(RoutePlan plan,IList<Port> pins,RouteOptions opt) {
            start=plan.Outlets[pins[0].Key];end=plan.Outlets[pins[1].Key];
            from=opt.Vector(pins[0]);to=opt.Vector(pins[1]);
            preferFrom=opt.Preference(pins[0]);preferTo=opt.Preference(pins[1]);bend=opt.BendCost;
            for(int i=0;i<3;i++) {
                levels[i].Add(start[i]);levels[i].Add(end[i]);
                double extra=Math.Min(20,Math.Max(5,opt.Exit));
                levels[i].Add(XYZ.Mm(levels[i].Min-extra));levels[i].Add(XYZ.Mm(levels[i].Max+extra));
            }
        }
        int Index(XYZ p) {
            return Array.BinarySearch(values[0],p.X)+strides[1]*Array.BinarySearch(values[1],p.Y)+
                strides[2]*Array.BinarySearch(values[2],p.Z);
        }
        int Coordinate(int at,int axis){return at/strides[axis]%values[axis].Length;}
        XYZ Point(int at) {
            return new XYZ(values[0][Coordinate(at,0)],values[1][Coordinate(at,1)],values[2][Coordinate(at,2)]);
        }
        void Block(Body body) {
            // A bit denotes the outgoing edge in the positive direction.
            // Boundary runs are legal, including those on a box corner.
            var lo=new int[3];var hi=new int[3];
            for(int i=0;i<3;i++) {
                lo[i]=Array.BinarySearch(values[i],body.Lo[i]);hi[i]=Array.BinarySearch(values[i],body.Hi[i]);
            }
            for(int axis=0;axis<3;axis++) {
                int j=(axis+1)%3,k=(axis+2)%3;
                byte bit=(byte)(1<<axis);
                for(int b=lo[j]+1;b<hi[j];b++)for(int c=lo[k]+1;c<hi[k];c++) {
                    int row=b*strides[j]+c*strides[k];
                    for(int a=lo[axis];a<hi[axis];a++)blocked[row+a*strides[axis]]|=bit;
                }
            }
        }
        double Remain(int at) {
            double distance=0;
            for(int i=0;i<3;i++)distance+=Math.Abs(end[i]-values[i][Coordinate(at,i)]);
            return distance;
        }
        List<Run3D> Search() {
            values=levels.Select(row=>row.ToArray()).ToArray();
            strides[0]=1;strides[1]=values[0].Length;strides[2]=strides[1]*values[1].Length;
            count=strides[2]*values[2].Length;
            blocked=new byte[count];
            foreach(var b in active)Block(b);
            int origin=Index(start);
            goal=Index(end);
            var cost=new double[count*3];
            var previous=new int[count*3];
            var queue=new SortedSet<Entry>();
            for(int i=0;i<3;i++) {
                int state=origin*3+i;
                cost[state]=1;previous[state]=-1;
                queue.Add(new Entry{State=state,Estimate=1+Remain(origin),Cost=1});
            }
            while(queue.Count!=0) {
                var next=queue.Min;queue.Remove(next);
                int state=next.State,at=state/3;
                if(next.Cost>cost[state])continue;
                if(at==goal) {
                    var route=new List<Run3D>();
                    int begin=at;
                    while(previous[state]>=0) {
                        int prev=previous[state];
                        if(previous[prev]<0 || prev%3!=state%3) {
                            route.Add(new Run3D(Point(begin),Point(prev/3)));
                            begin=prev/3;
                        }
                        state=prev;
                    }
                    return route;
                }
                for(int k=0;k<3;k++) {
                    int pos=Coordinate(at,k);
                    for(int sign=-1;sign<=1;sign+=2) {
                        int n=pos+sign;
                        if(n<0 || n>=values[k].Length)continue;
                        int dest=at+sign*strides[k],dir=(k+1)*sign;
                        if((blocked[sign>0?at:dest]&(1<<k))!=0)continue;
                        if((at==origin && from[k]*sign< -1e-6) || (dest==goal && to[k]*sign>1e-6))continue;
                        double nextCost=next.Cost+Math.Abs(values[k][n]-values[k][pos])+(k==state%3?0:bend);
                        if(at==origin && preferFrom!=0 && preferFrom!=dir)nextCost+=bend;
                        if(dest==goal && preferTo!=0 && preferTo!=-dir)nextCost+=bend;
                        int newState=dest*3+k;
                        if(cost[newState]!=0 && cost[newState]<=nextCost)continue;
                        cost[newState]=nextCost;previous[newState]=state;
                        queue.Add(new Entry{State=newState,Cost=nextCost,Estimate=nextCost+Remain(dest)});
                    }
                }
            }
            return null;
        }
        internal List<Run3D> Connect(IList<Body> boxes) {
            if(start.Equals(end) || boxes.Any(b=>b.Blocks(start,start) || b.Blocks(end,end)))return null;
            for(int pass=0;pass<16;pass++) {
                if((long)levels[0].Count*levels[1].Count*levels[2].Count>160000)return null;
                var route=Search();
                if(route==null)return null;
                bool clear=true;
                foreach(var line in route) {
                    var hits=boxes.Where(b=>b.Blocks(line.A,line.B)).ToArray();
                    if(hits.Length==0)continue;
                    clear=false;
                    // Include the nearest faces on both ends before adding
                    // detail from regions the new path may never traverse.
                    foreach(var hit in hits.OrderBy(b=>b.Lo[line.Axis]).Take(2)
                        .Concat(hits.OrderByDescending(b=>b.Hi[line.Axis]).Take(2))) {
                        if(active.Contains(hit))continue;
                        active.Add(hit);
                        for(int k=0;k<3;k++){levels[k].Add(hit.Lo[k]);levels[k].Add(hit.Hi[k]);}
                    }
                }
                if(clear)return route;
            }
            return null;
        }
    }
}
