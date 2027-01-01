using System;
using System.Collections.Generic;
using System.Linq;

namespace ZBPlugins.Wiring {
    // A rectilinear visibility graph on the harness plane. Coordinates come
    // from outlets and obstacle edges, not a fixed pitch or a voxel mesh.
    internal sealed class RouteGrid {
        readonly double[] u,v;
        readonly double depth;
        readonly int width,normal;
        readonly bool[] tree,right,up;
        readonly int[] previous,preferred;
        readonly double[] distance;
        readonly List<int> touched=new List<int>();
        readonly List<Run3D> runs=new List<Run3D>();
        readonly double bend;
        readonly HashSet<int> shared=new HashSet<int>();
        readonly SortedSet<Step> queue=new SortedSet<Step>();

        struct Step:IComparable<Step> {
            internal int State;
            internal double Cost;
            public int CompareTo(Step other) {
                int byCost=Cost.CompareTo(other.Cost);
                return byCost!=0?byCost:State.CompareTo(other.State);
            }
        }

        internal RouteGrid(IList<XYZ> points,IEnumerable<Body> boxes,int axis,double penalty,bool directed=false,
            IEnumerable<Run3D> trunk=null,double stepSize=0) {
            depth=points[0].Z;normal=axis;bend=penalty;
            var us=new SortedSet<double>(points.Select(p=>p.X));
            var vs=new SortedSet<double>(points.Select(p=>p.Y));
            // Ignore remote CAD detail. Any box crossing the local search
            // boundary stays blocked all the way to the edge of the graph.
            double pad=Math.Max(100,Math.Max(us.Max-us.Min,vs.Max-vs.Min));
            double left=us.Min-pad,bottom=vs.Min-pad,rightEdge=us.Max+pad,top=vs.Max+pad;
            if(trunk!=null){left=XYZ.Mm(left);bottom=XYZ.Mm(bottom);rightEdge=XYZ.Mm(rightEdge);top=XYZ.Mm(top);}
            // Give two pins on the same line room to turn around a device
            // without ever travelling back down either pin's lead-out.
            if(directed) {
                double step=Math.Min(20,stepSize>0?stepSize:penalty);
                us.Add(XYZ.Mm(us.Max+step));us.Add(XYZ.Mm(us.Min-step));
                vs.Add(XYZ.Mm(vs.Max+step));vs.Add(XYZ.Mm(vs.Min-step));
            }
            // Include both boundaries of a shared interval. Never discount
            // an entire graph edge just because it touches another wire.
            var nearby=(trunk??Enumerable.Empty<Run3D>()).Where(r=>r.A[axis]==depth && r.B[axis]==depth)
                .Select(r=>new Run3D(r.A.Project(axis),r.B.Project(axis)))
                .Where(r=>r.A.X<rightEdge && r.B.X>left && r.A.Y<top && r.B.Y>bottom)
                .OrderByDescending(r=>r.Length).Take(128).ToArray();
            foreach(var r in nearby){
                us.Add(Math.Max(left,r.A.X));us.Add(Math.Min(rightEdge,r.B.X));
                vs.Add(Math.Max(bottom,r.A.Y));vs.Add(Math.Min(top,r.B.Y));
            }
            var slice=boxes.Where(b=>b.Lo.Z<depth && b.Hi.Z>depth && b.Lo.X<=rightEdge && b.Hi.X>=left &&
                b.Lo.Y<=top && b.Hi.Y>=bottom).ToList();
            foreach(var box in slice) {
                if(box.Lo.X>=left)us.Add(box.Lo.X);
                if(box.Hi.X<=rightEdge)us.Add(box.Hi.X);
                if(box.Lo.Y>=bottom)vs.Add(box.Lo.Y);
                if(box.Hi.Y<=top)vs.Add(box.Hi.Y);
            }
            u=us.ToArray();v=vs.ToArray();width=u.Length;
            if((long)width*v.Length>500000)
                throw new InvalidOperationException("此平面上的轮廓过多，请缩小选区或改变汇线深度。");
            int n=width*v.Length;
            tree=new bool[n];right=new bool[n];up=new bool[n];
            preferred=new int[n];
            previous=new int[2*n];distance=new double[2*n];
            foreach(var box in slice)Block(box);
            foreach(var r in nearby){
                int a=Index(new XYZ(Math.Max(left,r.A.X),Math.Max(bottom,r.A.Y),depth));
                int b=Index(new XYZ(Math.Min(rightEdge,r.B.X),Math.Min(top,r.B.Y),depth));
                if(a<0 || b<0)continue;
                for(int i=a;i<b;i+=r.Axis==0?1:width)shared.Add(i*2+r.Axis);
            }
        }
        void Block(Body box) {
            int x1=box.Lo.X<u[0]?-1:Array.BinarySearch(u,box.Lo.X);
            int x2=box.Hi.X>u[width-1]?width:Array.BinarySearch(u,box.Hi.X);
            int y1=box.Lo.Y<v[0]?-1:Array.BinarySearch(v,box.Lo.Y);
            int y2=box.Hi.Y>v[v.Length-1]?v.Length:Array.BinarySearch(v,box.Hi.Y);
            // Block edge interiors, including narrow bodies with no vertex
            // strictly inside their bounds. Moving along a boundary is legal.
            for(int y=y1+1;y<y2;y++)
                for(int x=Math.Max(x1,0);x<x2;x++)right[y*width+x]=true;
            for(int x=x1+1;x<x2;x++)
                for(int y=Math.Max(y1,0);y<y2;y++)up[y*width+x]=true;
        }
        int Index(XYZ p){return Array.BinarySearch(v,p.Y)*width+Array.BinarySearch(u,p.X);}
        int OnPlane(int d) {
            if(d==0 || Math.Abs(d)==normal+1)return 0;
            return Math.Sign(d)*(Math.Abs(d)==(normal==0?2:1)?1:2);
        }
        internal void Guide(XYZ point,Direction3 direction,int preference) {
            int node=Index(point.Project(normal)),x=node%width,y=node/width;
            // A tilted port can constrain two axes at once. The first
            // guide must point into the forward half-space of the outlet.
            double dx=direction[normal==0?1:0],dy=direction[normal==2?1:2];
            if(dx>1e-6 && x>0)right[node-1]=true;
            if(dx< -1e-6 && x+1<width)right[node]=true;
            if(dy>1e-6 && y>0)up[node-width]=true;
            if(dy< -1e-6 && y+1<v.Length)up[node]=true;
            preferred[node]=OnPlane(preference);
        }
        XYZ World(int node){return new XYZ(u[node%width],v[node/width],depth).Restore(normal);}
        void Visit(int state,int from,double cost) {
            if(from>=0 && (preferred[from/2]!=0 || preferred[state/2]!=0)) {
                int direction=((state&1)+1)*Math.Sign(state/2-from/2);
                if(preferred[from/2]!=0 && preferred[from/2]!=direction)cost+=bend;
                if(preferred[state/2]!=0 && preferred[state/2]!=-direction)cost+=bend;
            }
            if(distance[state]!=0 && distance[state]<=cost)return;
            if(distance[state]==0)touched.Add(state);
            distance[state]=cost;
            previous[state]=from;
            queue.Add(new Step{State=state,Cost=cost});
        }
        double Weight(int start,int axis,double length){
            return shared.Count>0 && shared.Contains(start*2+axis)?length*.30:length;
        }
        bool Join(int node) {
            if(tree[node])return true;
            foreach(int state in touched)distance[state]=0;
            touched.Clear();queue.Clear();
            // Keep the incoming axis as part of the state. The shorter of
            // two prefixes is not necessarily cheaper after the next bend.
            Visit(2*node,-1,1);Visit(2*node+1,-1,1);
            while(queue.Count>0) {
                Step next=queue.Min;queue.Remove(next);
                int state=next.State,at=state/2;
                if(distance[state]!=next.Cost)continue;
                if(tree[at]) {
                    int begin=at;
                    while(previous[state]!=-1) {
                        int prev=previous[state];
                        tree[prev/2]=true;
                        if(previous[prev]==-1 || (prev&1)!=(state&1)) {
                            runs.Add(new Run3D(World(begin),World(prev/2)));
                            begin=prev/2;
                        }
                        state=prev;
                    }
                    return true;
                }
                int x=at%width,y=at/width;
                double h=next.Cost+((state&1)==0?0:bend),w=next.Cost+((state&1)==1?0:bend);
                if(x>0 && !right[at-1])Visit((at-1)*2,state,h+Weight(at-1,0,u[x]-u[x-1]));
                if(x+1<width && !right[at])Visit((at+1)*2,state,h+Weight(at,0,u[x+1]-u[x]));
                if(y>0 && !up[at-width])Visit((at-width)*2+1,state,w+Weight(at-width,1,v[y]-v[y-1]));
                if(y+1<v.Length && !up[at])Visit((at+width)*2+1,state,w+Weight(at,1,v[y+1]-v[y]));
            }
            return false;
        }
        // An optional pair of trunk endpoints is placed first. Later branches
        // terminate on the first reachable part of the accumulated network.
        internal List<Run3D> Connect(IList<XYZ> ordered,Action<int,int> progress=null) {
            tree[Index(ordered[0])]=true;
            for(int i=1;i<ordered.Count;i++) {
                var point=ordered[i];
                if(!Join(Index(point)))throw new InvalidOperationException("无法连通 "+point.Restore(normal)+
                    " mm 附近的出线点。请换一侧汇线、改变深度或缩小选区。");
                if(progress!=null)progress(i,ordered.Count-1);
            }
            return runs;
        }
    }
}
