using System;
using System.Collections.Generic;
using System.Linq;

namespace ZBPlugins.Wiring {
    internal enum RouteGoal { Balanced,Short,FewerTurns,Bundle }
    internal sealed class RouteOptions {
        internal int Normal=-1,Forced,Side;
        internal RouteGoal Goal;
        internal double Pitch=150;
        internal double Exit=15,Clearance=3,Alignment=5;
        internal bool AutoExit,UsePreference=true;
        internal double? Depth;
        internal readonly Dictionary<string,int> Individual=new Dictionary<string,int>();
        internal readonly List<RouteLink> Connections=new List<RouteLink>();
        internal double BendCost {get{return Goal==RouteGoal.Short?.001:Goal==RouteGoal.FewerTurns?
            Math.Max(250,Exit*20):Math.Max(5,Exit);}}
        internal RouteOptions For(RouteGoal goal){
            var o=new RouteOptions{Goal=goal,Pitch=Pitch,Normal=Normal,Forced=Forced,Side=Side,Exit=Exit,
                Clearance=Clearance,Alignment=Alignment,AutoExit=AutoExit,UsePreference=UsePreference,Depth=Depth};
            foreach(var pair in Individual)o.Individual.Add(pair.Key,pair.Value);
            o.Connections.AddRange(Connections);return o;
        }
        internal int Direction(Port port) {
            if(port.Owner==null)return 0;
            int value;
            return Individual.TryGetValue(port.Key,out value)?value:Forced==0?port.Direction:Forced;
        }
        internal Direction3 Vector(Port p) {
            return p.Owner!=null && Forced==0 && !Individual.ContainsKey(p.Key)?p.Original:Direction3.Along(Direction(p));
        }
        internal int Preference(Port p) {
            return !UsePreference || Forced!=0 || Individual.ContainsKey(p.Key)?0:p.Preferred;
        }
        internal void Check() {
            if(!Enum.IsDefined(typeof(RouteGoal),Goal) || !(Pitch>=1 && Pitch<=10000))
                throw new ArgumentException("扎带参考间距应为 1 到 10000 mm。");
            if(Normal< -1 || Normal>2 || Forced< -3 || Forced>3 || Side<0 || Side>4 ||
                Individual.Values.Any(v=>v==0 || v< -3 || v>3))
                throw new ArgumentException("请选择有效的汇线平面和方向。");
            if(XYZ.Mm(Exit)<=0 || XYZ.Mm(Clearance)<0 || XYZ.Mm(Alignment)<0 || Clearance>Exit)
                throw new ArgumentException("出线距离须大于零且不小于避让间隙。并排容差与间隙不能为负数。");
            if(Depth.HasValue)XYZ.Mm(Depth.Value);
        }
    }
    internal sealed class RoutePlan {
        internal int Normal;
        internal double Depth;
        internal string Error;
        internal readonly Dictionary<string,string> Issues=new Dictionary<string,string>();
        internal readonly Dictionary<string,XYZ> Outlets=new Dictionary<string,XYZ>();
        internal readonly List<Run3D> Lines=new List<Run3D>();
        internal readonly Dictionary<string,RoutePlan> Paths=new Dictionary<string,RoutePlan>();
        internal bool Detour,ApproachFailed;
        internal bool MultipleLevels {get{return Paths.Values.Any(p=>p.Detour || p.Normal!=Normal || p.Depth!=Depth);}}
        internal IEnumerable<Run3D> Additions {get{return Lines.Where(l=>!l.Existing);}}
        internal bool CanCreate {get{return Error==null && Issues.Count==0 && Additions.Any();}}
        internal bool Matches(RoutePlan other) {
            return CanCreate && other.CanCreate && Normal==other.Normal && Depth==other.Depth && Detour==other.Detour &&
                Paths.Count==other.Paths.Count && Paths.All(p=>other.Paths.ContainsKey(p.Key) &&
                    p.Value.Lines.Count==other.Paths[p.Key].Lines.Count &&
                    p.Value.Lines.Zip(other.Paths[p.Key].Lines,(a,b)=>a.SameAs(b)).All(s=>s)) &&
                Outlets.Count==other.Outlets.Count && Outlets.All(pair=>other.Outlets.ContainsKey(pair.Key) &&
                    other.Outlets[pair.Key].Equals(pair.Value)) &&
                Lines.Count==other.Lines.Count && Lines.Zip(other.Lines,(a,b)=>a.SameAs(b)).All(s=>s);
        }
    }

    internal static class RoutePlanner {
        internal static int Plane(IList<Port> ports) {
            if(ports.Count==0)return 1;
            // Prefer a common mounting face. For bare waypoints use the
            // shortest coordinate span as the plane normal.
            return new[]{1,2,0}.OrderByDescending(n=>ports.Count(p=>p.Owner!=null && p.Normal==n))
                .ThenBy(n=>ports.Max(p=>p.Point[n])-ports.Min(p=>p.Point[n])).First();
        }

        static void Align(RoutePlan plan,IList<Port> pins,RouteOptions options,IList<Body> obstacles) {
            // Only extend an exit outwards. Never pull a point back into the
            // part or move it sideways away from its pin.
            foreach(var group in pins.Where(p=>p.Owner!=null).GroupBy(options.Direction)) {
                int axis=Math.Abs(group.Key)-1,sign=Math.Sign(group.Key);
                if(axis<0 || axis==plan.Normal)continue;
                double edge=Double.PositiveInfinity;
                foreach(var p in group.OrderByDescending(p=>sign*plan.Outlets[p.Key][axis])) {
                    XYZ a=plan.Outlets[p.Key];
                    if(edge-sign*a[axis]>options.Alignment)edge=sign*a[axis];
                    XYZ b=a.With(axis,edge*sign);
                    if(!a.Equals(b) && !obstacles.Any(r=>r.Blocks(a,b)))plan.Outlets[p.Key]=b;
                }
            }
        }
        static double AutoDepth(RoutePlan plan,IList<Port> pins,RouteOptions options,IList<Body> obstacles) {
            int n=plan.Normal;
            var levels=plan.Outlets.Values.Select(x=>x[n]).OrderBy(a=>a).ToArray();
            double lower=Double.NegativeInfinity,upper=Double.PositiveInfinity;
            foreach(var port in pins.Where(p=>p.Owner!=null)) {
                double component=options.Vector(port)[n];
                if(component>1e-6)lower=Math.Max(lower,plan.Outlets[port.Key][n]);
                if(component< -1e-6)upper=Math.Min(upper,plan.Outlets[port.Key][n]);
            }
            if(lower>upper)throw new InvalidOperationException("出线点朝向相反，无法共用当前深度。请改选汇线平面或分组生成。");
            // At each outlet, stop at the first obstacle on either side of
            // the depth axis. Choose the closest reachable level to the median
            // to keep the combined length of the vertical legs small.
            double median=Math.Max(lower,Math.Min(upper,levels[(levels.Length-1)/2]));
            int u=(n+1)%3,v=(n+2)%3;
            foreach(var point in plan.Outlets.Values) {
                foreach(var b in obstacles) {
                    if(point[u]<=b.Lo[u] || point[u]>=b.Hi[u] || point[v]<=b.Lo[v] || point[v]>=b.Hi[v])continue;
                    if(point[n]<=b.Lo[n])upper=Math.Min(upper,b.Lo[n]);
                    if(point[n]>=b.Hi[n])lower=Math.Max(lower,b.Hi[n]);
                }
            }
            // For disjoint intervals the leg check below names the offending
            // outlets and obstacles instead of silently discarding a branch.
            return lower<=upper?Math.Max(lower,Math.Min(upper,median)):median;
        }
        static List<XYZ> Order(RoutePlan plan,RouteOptions options,IList<Port> pins) {
            int n=plan.Normal;
            var points=plan.Outlets.Values.Select(p=>p.Project(n).With(2,plan.Depth)).Distinct()
                .OrderBy(p=>p.Y).ThenBy(p=>p.X).ToList();
            if(options.Side!=0) {
                int k=options.Side<=2?0:1;
                bool low=options.Side==1 || options.Side==4;
                var bounds=pins.Where(p=>p.Owner!=null).Select(p=>(low?p.Owner.Lo:p.Owner.Hi).Project(n)[k])
                    .Concat(points.Select(p=>p[k]));
                double edge=low?bounds.Min()-options.Exit:bounds.Max()+options.Exit;
                XYZ a=points.First().With(k,edge);
                points.Insert(0,a.With(1-k,points.Max(p=>p[1-k])));
                points.Insert(0,a.With(1-k,points.Min(p=>p[1-k])));
            }
            return points;
        }

        internal static RoutePlan Build(RouteScene scene,IList<Port> pins,RouteOptions options,Action<int,int> progress=null) {
            options.Check();
            var obstacles=scene.Bodies.Select(b=>b.Inflate(options.Clearance)).ToList();
            if(options.Connections.Count==0)return Choose(scene,pins,options,obstacles,progress);

            // One logical pair per connection. Never join all selected
            // sources and targets into a new, unrelated tree.
            var result=new RoutePlan{Normal=options.Normal<0?Plane(pins):options.Normal};
            var available=scene.Links.ToDictionary(l=>l.Key);
            var requested=new HashSet<string>();
            bool grouping=options.Goal==RouteGoal.Bundle;
            var previous=new List<Run3D>();
            IEnumerable<RouteLink> ordered=options.Connections;
            if(grouping)ordered=ordered.OrderByDescending(l=>l.From.Point.Distance(l.To.Point)).ThenBy(l=>l.Key,StringComparer.Ordinal);
            foreach(var selected in ordered) {
                RouteLink link;
                if(!available.TryGetValue(selected.Key,out link) || result.Paths.ContainsKey(link.Key) ||
                    !link.From.SamePin(selected.From) || !link.To.SamePin(selected.To) || link.Number!=selected.Number) {
                    result.Error="连接或端点已变化，请重新预览。";return result;
                }
                requested.Add(link.From.Key);requested.Add(link.To.Key);
                var path=Choose(scene,new[]{link.From,link.To},options,obstacles,null,grouping?previous:null);
                if(grouping && path.Error==null && path.Issues.Count==0)previous.AddRange(path.Lines);
                if(result.Paths.Count==0){result.Normal=path.Normal;result.Depth=path.Depth;}
                result.Paths.Add(link.Key,path);
                foreach(var item in path.Outlets)result.Outlets[item.Key]=item.Value;
                foreach(var issue in path.Issues)result.Issues[issue.Key]=issue.Value;
                if(result.Error==null && (path.Error!=null || path.Issues.Count!=0)) {
                    var issue=path.Issues.FirstOrDefault();
                    result.Error="连接 "+link.Number+"　"+(path.Error??((link.From.Key==issue.Key?link.From:link.To).Terminal+"　"+issue.Value));
                }
                if(progress!=null)progress(result.Paths.Count,options.Connections.Count);
            }
            if(!requested.SetEquals(pins.Select(p=>p.Key))){result.Error="已选连接与端点不匹配，请重新选择。";return result;}
            result.Lines.AddRange(Run3D.Combine(result.Paths.Values.SelectMany(p=>p.Lines),scene.Existing));
            return result;
        }
        static RoutePlan Choose(RouteScene scene,IList<Port> pins,RouteOptions options,IList<Body> obstacles,
            Action<int,int> progress=null,IList<Run3D> trunk=null) {
            int n=options.Normal<0?Plane(pins):options.Normal;
            var primary=BuildOne(scene,pins,options,obstacles,n,progress,trunk);
            if(options.Goal==RouteGoal.Bundle && trunk!=null && trunk.Count>0 && options.Side==0 &&
                !options.Depth.HasValue && !primary.ApproachFailed && primary.Outlets.Count==2) {
                // Try the busiest reachable level as well. A dedicated depth,
                // outlet direction or side chosen by the operator always wins.
                var level=trunk.Where(line=>line.Axis!=n).GroupBy(line=>line.A[n])
                    .OrderByDescending(g=>g.Sum(line=>line.Length)).ThenBy(g=>g.Key).FirstOrDefault();
                if(level!=null && level.Key!=primary.Depth){
                    var shared=options.For(options.Goal);shared.Depth=level.Key;
                    var alt=BuildOne(scene,pins,shared,obstacles,n,null,trunk);
                    if(alt.Error==null && alt.Issues.Count==0 && (primary.Error!=null || primary.Issues.Count!=0 ||
                        BundlePlan.Cost(alt,trunk,options)<BundlePlan.Cost(primary,trunk,options)))primary=alt;
                }
            }
            bool compare=options.Goal==RouteGoal.Short || options.Goal==RouteGoal.FewerTurns;
            if(options.Normal>=0 || options.Depth.HasValue || options.Side!=0 || pins.Count!=2 ||
                !pins.Any(p=>p.Vector.Valid) || (!compare && primary.Issues.Count==0 && primary.Error==null))return primary;
            if(primary.Outlets.Count!=2 || primary.ApproachFailed)
                return primary;
            // If the mounting plane cannot be reached without a reversal,
            // try the other two orientations, preserving both exit vectors.
            RoutePlan best=primary.Error==null && primary.Issues.Count==0?primary:null;
            for(int i=0;i<3;i++) {
                if(i==n)continue;
                var plan=BuildOne(scene,pins,options,obstacles,i,null,trunk);
                if(plan.Issues.Count!=0 || plan.Error!=null)continue;
                if(best==null || (compare?BundlePlan.Better(plan,best,pins,options.Goal):
                    plan.Lines.Sum(l=>l.Length+5)<best.Lines.Sum(l=>l.Length+5)))best=plan;
            }
            if(best!=null)return best;
            var route=new RouteDetour(primary,pins,options).Connect(obstacles);
            if(route==null || route.Count==0)return primary;
            primary.Lines.AddRange(Run3D.Combine(route,scene.Existing));
            primary.Error=null;primary.Issues.Clear();primary.Detour=true;
            return primary;
        }
        static XYZ Outlet(Port p,RouteOptions options,IList<Body> obstacles,Direction3 axis) {
            if(p.Owner==null)return p.Point;
            if(!p.Vector.Valid)return p.Exit(options.Exit,options.Direction(p));
            double needed=p.Owner.Inflate(options.Clearance).Escape(p.Point,axis);
            if(needed>0 && axis.Axis==0)needed+=.001;
            double distance=Math.Max(options.Exit,needed);
            if(options.AutoExit) {
                foreach(var box in obstacles)distance=box.Limit(p.Point,axis,distance);
                distance=Math.Max(Math.Max(needed,options.Clearance),Math.Max(1,distance));
                // Adjacent terminals may begin inside a neighbour's clearance
                // margin. Leave that margin along the real pin axis. The
                // separate solid-intersection test below remains mandatory.
                foreach(var box in obstacles) {
                    if(box.Blocks(p.Point,p.Point)) {
                        double beyond=box.Escape(p.Point,axis);
                        distance=Math.Max(distance,beyond+(axis.Axis==0?.001:0));
                    }
                }
            }
            return axis.Travel(p.Point,distance);
        }
        static bool BlocksApproach(Body box,Port p,XYZ outlet,Direction3 vector) {
            if(box==p.Owner || (box.Id==p.Owner.Id && p.Key.StartsWith("F",StringComparison.Ordinal)) ||
                !box.Crosses(p.Point,outlet))return false;
            // STEP assemblies sometimes contain a second representation of
            // the electrical device. An overlap wholly inside the device's
            // own body cannot obstruct its external approach. A protruding
            // solid, even from the same assembly, still blocks it.
            if(box.Distance(p.Point)!=0 || p.Owner.Distance(p.Point)!=0)return true;
            for(int k=0;k<3;k++)
                if(Math.Abs(box.Hi[k]-box.Lo[k]-(p.Owner.Hi[k]-p.Owner.Lo[k]))>.01 ||
                    Math.Abs(box.Lo[k]-p.Owner.Lo[k])>1)return true;
            return box.Escape(p.Point,vector)>p.Owner.Escape(p.Point,vector)+.01;
        }
        static RoutePlan BuildOne(RouteScene scene,IList<Port> pins,RouteOptions options,IList<Body> obstacles,int n,
            Action<int,int> progress=null,IList<Run3D> trunk=null) {
            var plan=new RoutePlan{Normal=n};
            if(pins.Count<2) {
                plan.Error="请勾选至少两个出线点，也可选用已有路径的端点。";
                return plan;
            }
            foreach(var p in pins) {
                var vector=options.Vector(p);
                if(p.Owner!=null && !vector.Valid) {
                    plan.Issues[p.Key]="请指定出线方向";
                    continue;
                }
                XYZ a=Outlet(p,options,obstacles,vector);
                plan.Outlets.Add(p.Key,a);
                // EPLAN supplies the pin-to-outlet connection itself. Check
                // this short approach against other solids but do not create
                // a guide inside the endpoint device.
                var hit=p.Owner==null?null:scene.Bodies.FirstOrDefault(b=>BlocksApproach(b,p,a,vector));
                if(hit!=null)plan.Issues[p.Key]="出线受阻　"+hit.Label;
            }
            if(plan.Issues.Count!=0){plan.ApproachFailed=true;return plan;}
            Align(plan,pins,options,obstacles);
            try {
                plan.Depth=options.Depth.HasValue?XYZ.Mm(options.Depth.Value):AutoDepth(plan,pins,options,obstacles);
                var legs=new List<Run3D>();
                foreach(var p in pins) {
                    XYZ a=plan.Outlets[p.Key],b=a.With(n,plan.Depth);
                    double component=options.Vector(p)[n];
                    if(Math.Abs(component)>1e-6 && (plan.Depth-a[n])*component<0) {
                        plan.Issues[p.Key]="深度会使出线折返，请调整深度或出线距离";
                        continue;
                    }
                    Body hit=obstacles.FirstOrDefault(box=>box.Blocks(a,b));
                    if(hit!=null)plan.Issues[p.Key]="汇线深度受阻　"+hit.Label;
                    else if(!a.Equals(b))legs.Add(new Run3D(a,b));
                }
                if(plan.Issues.Count!=0)return plan;
                var points=Order(plan,options,pins);
                if(points.Take(options.Side==0?0:2).Any(p=>obstacles.Any(b=>b.Blocks(p.Restore(n),p.Restore(n)))))
                    throw new InvalidOperationException("主干端点被遮挡，请更换主干位置或调整出线距离。");
                var grid=new RouteGrid(points,obstacles.Select(b=>b.Project(n)),n,options.BendCost,
                    pins.Any(p=>p.Vector.Valid),options.Goal==RouteGoal.Bundle?(trunk??new Run3D[0]).Concat(scene.Existing):null,
                    Math.Max(5,options.Exit));
                foreach(var p in pins) {
                    var q=plan.Outlets[p.Key];
                    if(p.Owner!=null && q[n]==plan.Depth)
                        grid.Guide(q,options.Vector(p),options.Preference(p));
                }
                legs.AddRange(grid.Connect(points,progress));
                var lines=Run3D.Combine(legs,scene.Existing).ToList();
                if(lines.Count==0)plan.Error="勾选的出线点重合，无需新增路径。";
                // Fail closed if a merged run crosses an obstacle, even if
                // the graph or the clipping logic changes in the future.
                if(lines.Any(l=>obstacles.Any(b=>b.Blocks(l.A,l.B))))
                    throw new InvalidOperationException("路径与三维外框冲突，请调整平面或间隙。");
                plan.Lines.AddRange(lines);
            }catch(InvalidOperationException e){plan.Error=e.Message;}
            return plan;
        }
    }
}
