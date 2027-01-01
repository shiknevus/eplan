using System;
using System.Collections.Generic;
using System.Linq;

namespace ZBPlugins.Wiring {
    internal sealed class BundleSpan {
        internal Run3D Line;
        internal string[] Owners;
        internal bool Shared {get{return Owners.Length>1;}}
        internal string Type {get{return Shared?"共用主干":Owners.Length>0?"分支":"选点路径";}}
        internal int Ties(double pitch){
            if(!Shared || Line.Length<Math.Min(30,pitch/2))return 0;
            return (int)Math.Ceiling(Line.Length/pitch);
        }
        internal IEnumerable<XYZ> Positions(double pitch){
            int n=Ties(pitch);
            for(int i=0;i<n;i++)yield return Line.A.With(Line.Axis,Line.A[Line.Axis]+(i+.5)*Line.Length/n);
        }
    }

    internal sealed class BundlePlan {
        internal static readonly string[] Names={"均衡","短路径优先","少弯优先","共用主干优先"};
        internal readonly RouteGoal Goal;
        internal readonly RoutePlan Plan;
        internal readonly RouteOptions Options;
        internal readonly List<BundleSpan> Spans=new List<BundleSpan>();
        internal double Length,Trunk,Added;
        internal int Turns;
        internal string Name {get{return Names[(int)Goal];}}
        internal bool Valid {get{return Plan.Error==null && Plan.Issues.Count==0 && Plan.Lines.Count!=0;}}
        internal string Issue {get{return Plan.Error??(Plan.Issues.Count>0?Plan.Issues.Values.First():Valid?"":"没有有效路径");}}
        internal int Ties {get{return Spans.Sum(x=>x.Ties(Options.Pitch));}}
        internal static double Estimate(RoutePlan plan,IEnumerable<Port> pins){
            double total=plan.Lines.Sum(r=>r.Length);
            foreach(var p in pins){
                XYZ end;if(!plan.Outlets.TryGetValue(p.Key,out end))continue;
                double x=p.Point.X-end.X,y=p.Point.Y-end.Y,z=p.Point.Z-end.Z;
                total+=Math.Sqrt(x*x+y*y+z*z);
            }
            return total;
        }
        internal static int CountTurns(RoutePlan plan){
            // A cut made for an existing route is not a bend.
            return plan.Lines.SelectMany(r=>new[]{new{P=r.A,K=r.Axis},new{P=r.B,K=r.Axis}})
                .GroupBy(x=>x.P).Sum(g=>Math.Max(0,g.Select(x=>x.K).Distinct().Count()-1));
        }
        internal static bool Better(RoutePlan a,RoutePlan b,IList<Port> pins,RouteGoal goal){
            int length=XYZ.Mm(Estimate(a,pins)).CompareTo(XYZ.Mm(Estimate(b,pins)));
            int turns=CountTurns(a).CompareTo(CountTurns(b));
            return goal==RouteGoal.FewerTurns?(turns<0 || turns==0 && length<0):(length<0 || length==0 && turns<0);
        }
        internal static double Cost(RoutePlan candidate,IList<Run3D> trunk,RouteOptions options){
            double newLength=Run3D.Combine(candidate.Lines,trunk).Where(r=>!r.Existing).Sum(r=>r.Length);
            return .7*newLength+.3*candidate.Lines.Sum(r=>r.Length)+CountTurns(candidate)*options.BendCost;
        }
        internal BundlePlan(RoutePlan plan,RouteOptions options,IList<Port> pins){
            Goal=options.Goal;Options=options;Plan=plan;
            if(!Valid)return;
            Added=plan.Additions.Sum(l=>l.Length);
            if(plan.Paths.Count==0){
                Length=Estimate(plan,pins);Turns=CountTurns(plan);
                foreach(var line in plan.Lines)Spans.Add(new BundleSpan{Line=line,Owners=new string[0]});
                return;
            }
            var members=new Dictionary<string,RouteLink>();
            foreach(var link in options.Connections){
                members.Add(link.Key,link);
                var path=plan.Paths[link.Key];
                Length+=Estimate(path,new[]{link.From,link.To});Turns+=CountTurns(path);
            }
            // Split a merged straight at every change of ownership, even
            // when the branch turns nowhere (two collinear overlapping wires).
            var map=plan.Paths.SelectMany(pair=>pair.Value.Lines.Select(r=>new{Run=r,Id=pair.Key}))
                .ToLookup(x=>new{x.Run.Axis,Base=x.Run.A.With(x.Run.Axis,0)});
            foreach(var line in plan.Lines){
                int k=line.Axis;
                var covered=map[new{line.Axis,Base=line.A.With(k,0)}]
                    .Where(r=>r.Run.A[k]<line.B[k] && r.Run.B[k]>line.A[k]).ToArray();
                var cuts=new SortedSet<double>{line.A[k],line.B[k]};
                foreach(var r in covered){
                    if(line.Covers(r.Run.A[k]))cuts.Add(r.Run.A[k]);
                    if(line.Covers(r.Run.B[k]))cuts.Add(r.Run.B[k]);
                }
                double start=line.A[k];
                foreach(double end in cuts.Skip(1)){
                    var labels=covered.Where(x=>x.Run.Covers((start+end)/2)).Select(x=>x.Id)
                        .Distinct().OrderBy(s=>s,StringComparer.Ordinal).Select(id=>{
                            var link=members[id];return (String.IsNullOrEmpty(link.Number)?"":link.Number+" ")+"["+id+"]";
                        }).ToArray();
                    var span=new BundleSpan{Line=new Run3D(line.A.With(k,start),line.A.With(k,end),line.Existing),Owners=labels};
                    Spans.Add(span);if(span.Shared)Trunk+=end-start;
                    start=end;
                }
            }
        }
        internal static BundlePlan[] Compare(RouteScene scene,IList<Port> points,RouteOptions options,Action<string,int> progress){
            var plans=new List<BundlePlan>();
            foreach(RouteGoal goal in Enum.GetValues(typeof(RouteGoal))){
                var settings=options.For(goal);
                string label=Names[(int)goal];
                if(progress!=null)progress(label,plans.Count*25);
                RoutePlan plan;
                try{
                    plan=RoutePlanner.Build(scene,points,settings,(done,total)=>{
                        if(progress!=null)progress(label,plans.Count*25+24*done/Math.Max(1,total));
                    });
                }catch(InvalidOperationException e){plan=new RoutePlan{Error=e.Message};}
                plans.Add(new BundlePlan(plan,settings,points));
            }
            return plans.ToArray();
        }
    }
}
