using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ZBPlugins.Mounting {
    // Additional schematic connections for a pending part. They participate
    // only in ranking, never in the native connection snapshot or in writing.
    internal sealed class RailAnchor {
        internal string Key="",Other="",Point="",Code="";
    }
    internal sealed class RailSuggestion {
        internal RailPlan Plan;
        internal double Length,Original,Room;
        internal int Count,Unknown,Approx,Bends,Compared;
        internal readonly List<string> Detail=new List<string>();
        internal string Estimated {get{return Count>0?RailPlan.Mm(Length):"—";}}
        internal string Delta {get{return Compared==Count && Count>0?
            (Length>Original?"+":"")+RailPlan.Mm(Length-Original):"—";}}
    }

    internal static class RailRecommend {
        struct Vector {
            internal readonly double A,B,C;
            internal Vector(double a,double b,double c){A=a;B=b;C=c;}
            internal double this[int k]{get{return k==0?A:k==1?B:C;}}
            public static Vector operator +(Vector x,Vector y){return new Vector(x.A+y.A,x.B+y.B,x.C+y.C);}
            public static Vector operator -(Vector x,Vector y){return new Vector(x.A-y.A,x.B-y.B,x.C-y.C);}
            public static Vector operator *(Vector x,double k){return new Vector(x.A*k,x.B*k,x.C*k);}
            internal double Dot(Vector y){return A*y.A+B*y.B+C*y.C;}
            internal double Length {get{return Math.Sqrt(Dot(this));}}
            internal double Travel {get{return Math.Abs(A)+Math.Abs(B)+Math.Abs(C);}}
            internal int Bends {get{return Math.Max(0,(Math.Abs(A)>.01?1:0)+(Math.Abs(B)>.01?1:0)+(Math.Abs(C)>.01?1:0)-1);}}
            internal static Vector? Read(string raw){
                var parts=(raw??"").Split(',');
                if(parts.Length!=3)return null;
                var values=new double[3];
                for(int i=0;i<3;i++)if(!Double.TryParse(parts[i],NumberStyles.Float,CultureInfo.InvariantCulture,out values[i]) ||
                    Double.IsNaN(values[i]) || Double.IsInfinity(values[i]))return null;
                return new Vector(values[0],values[1],values[2]);
            }
        }
        sealed class Frame {
            internal Vector Origin,X,Y,Z;
            internal bool Full;
            internal static Frame Read(RailLine rail){
                Vector? a=Vector.Read(rail.Origin),b=Vector.Read(rail.End);
                if(!a.HasValue || !b.HasValue || (b.Value-a.Value).Length<.001)return null;
                var f=new Frame{Origin=a.Value,X=(b.Value-a.Value)*(1/(b.Value-a.Value).Length)};
                var parts=(rail.Frame??"").Split('|')[0].Split(',');
                if(parts.Length>=9){
                    var y=Vector.Read(String.Join(",",parts.Skip(3).Take(3)));
                    var z=Vector.Read(String.Join(",",parts.Skip(6).Take(3)));
                    if(y.HasValue && z.HasValue){f.Y=y.Value;f.Z=z.Value;f.Full=true;}
                }
                return f;
            }
            internal Vector Center(RailChange c){
                var section=c.Part.Section;
                return Origin+X*(c.Start+c.Part.Width/2)+Y*((section.Top+section.Bottom)/2)+Z*((section.Front+section.Back)/2);
            }
            internal Vector Transform(Frame src,Vector p,double shift){
                var d=p-src.Origin;
                return Origin+X*(d.Dot(src.X)+shift)+Y*d.Dot(src.Y)+Z*d.Dot(src.Z);
            }
        }
        sealed class Path {
            internal string Code;
            internal Vector? A,B;
            internal bool MoveA,MoveB,Approx;
            internal double? Old;
        }
        static Vector? Predict(Vector? pos,RailChange change,Frame dest,Dictionary<long,Frame> rails,ref bool approx){
            if(change==null || dest==null)return change==null?pos:null;
            Frame old;
            if(pos.HasValue && change.Part.Source!=0 && rails.TryGetValue(change.Part.Source,out old) && old!=null){
                double shift=change.Start-change.Part.Left;
                if(old==dest)return pos.Value+old.X*shift;
                if(old.Full && dest.Full)return dest.Transform(old,pos.Value,shift);
            }
            approx=true;
            return dest.Center(change);
        }
        static List<Path> Paths(RailBook book,RailPlan pattern,Dictionary<long,Frame> frames){
            Frame dest=frames[pattern.Target.Id];
            var parts=pattern.Items.SelectMany(item=>item.Part.Members.Select(id=>new{Id=id,Change=item}))
                .GroupBy(x=>x.Id).ToDictionary(g=>g.Key,g=>g.First().Change);
            var paths=new List<Path>();
            foreach(var wire in pattern.Wires){
                var v=Vector.Read(wire.A.Position);var w=Vector.Read(wire.B.Position);
                RailChange a,b;parts.TryGetValue(wire.A.Device,out a);parts.TryGetValue(wire.B.Device,out b);
                var path=new Path{MoveA=a!=null,MoveB=b!=null,Code=wire.Code};
                path.A=Predict(v,a,dest,frames,ref path.Approx);path.B=Predict(w,b,dest,frames,ref path.Approx);
                if(v.HasValue && w.HasValue)path.Old=(v.Value-w.Value).Travel;
                paths.Add(path);
            }
            var keys=pattern.Items.ToDictionary(i=>i.Part.Key);
            foreach(var link in book.Anchors){
                RailChange a,b;
                keys.TryGetValue(link.Key,out a);keys.TryGetValue(link.Other,out b);
                if(a==null && (b==null || !b.Part.Pending))continue;
                var path=new Path{MoveA=a!=null,MoveB=b!=null,Approx=true,Code=link.Code};
                path.A=Predict(null,a,dest,frames,ref path.Approx);
                path.B=Predict(Vector.Read(link.Point),b,dest,frames,ref path.Approx);
                paths.Add(path);
            }
            return paths;
        }
        // The Manhattan length along a straight rail is convex. Its exact
        // minimum for this footprint is a weighted median of the positions
        // where an endpoint aligns with its mate on one global axis.
        static double? Best(List<Path> paths,Frame frame,double origin){
            if(frame==null)return null;
            var events=new List<KeyValuePair<double,double>>();
            foreach(var p in paths.Where(x=>x.A.HasValue && x.B.HasValue && x.MoveA!=x.MoveB)){
                var d=(p.MoveA?p.B.Value-p.A.Value:p.A.Value-p.B.Value);
                for(int i=0;i<3;i++)if(Math.Abs(frame.X[i])>.00001)
                    events.Add(new KeyValuePair<double,double>(origin+d[i]/frame.X[i],Math.Abs(frame.X[i])));
            }
            double half=events.Sum(e=>e.Value)/2;
            foreach(var e in events.OrderBy(x=>x.Key)){
                half-=e.Value;
                if(half<=.000001)return e.Key;
            }
            return null;
        }
        static RailSuggestion Evaluate(RailPlan candidate,List<Path> paths,Frame frame,double shift,double room){
            var item=new RailSuggestion{Plan=candidate,Room=room};
            if(frame==null){item.Unknown=paths.Count;return item;}
            var delta=frame.X*shift;
            foreach(var p in paths){
                if(!p.A.HasValue || !p.B.HasValue){item.Unknown++;continue;}
                var d=(p.A.Value-p.B.Value)+delta*((p.MoveA?1:0)-(p.MoveB?1:0));
                item.Length+=d.Travel;item.Count++;item.Bends+=d.Bends;
                if(p.Old.HasValue){item.Original+=p.Old.Value;item.Compared++;}
                if(p.Approx)item.Approx++;
                item.Detail.Add(p.Code+"    "+(p.Approx?"中心估算 ":"针脚估算 ")+RailPlan.Mm(d.Travel)+" mm，最少 "+d.Bends+" 弯");
            }
            return item;
        }
        static IEnumerable<RailBlock> Ranges(RailPlan p,double origin,double width){
            var stops=(from c in p.Items from b in p.Target.Surroundings where c.Part.Section.Intersects(b.Section)
                select new RailBlock{Left=b.Left-(c.End-origin),Right=b.Right-(c.Start-origin)}).OrderBy(b=>b.Left).ToArray();
            foreach(var g in p.Gaps){
                double at=g.Left,end=g.Right-width;
                if(at>end+RailPlan.Epsilon)continue;
                foreach(var stop in stops){
                    if(stop.Right<=at || stop.Left>end)continue;
                    if(stop.Left>=at)yield return new RailBlock{Left=at,Right=Math.Min(stop.Left,end)};
                    at=Math.Max(at,stop.Right);
                    if(at>end+RailPlan.Epsilon)break;
                }
                if(at<=end+RailPlan.Epsilon)yield return new RailBlock{Left=at,Right=end};
            }
        }
        static RailRequest Request(RailRequest q,long id,double x){
            return new RailRequest{Keys=q.Keys.ToArray(),Gap=q.Gap,Margin=q.Margin,Target=id,Position=RailPosition.At,
                Distance=x,Mode=q.Mode,EndPlates=q.EndPlates};
        }
        internal static RailSuggestion[] Search(RailBook book,RailRequest request,Action check=null){
            if(request==null || request.Mode==RailMode.Inspect || request.Keys.Length==0)return new RailSuggestion[0];
            var frames=book.Rails.ToDictionary(r=>r.Id,r=>Frame.Read(r));
            var result=new List<RailSuggestion>();
            foreach(var rail in book.Rails){
                if(check!=null)check();
                var pattern=RailPlan.Pattern(book,Request(request,rail.Id,request.Margin));
                if(!pattern.Ready)continue;
                var frame=frames[rail.Id];var paths=Paths(book,pattern,frames);
                double origin=pattern.Items.Min(x=>x.Start),width=pattern.Items.Max(x=>x.End)-origin;
                var best=Best(paths,frame,origin);
                var tried=new HashSet<double>();
                foreach(var g in Ranges(pattern,origin,width)){
                    double lo=Math.Ceiling((g.Left-RailPlan.Epsilon)*1000)/1000;
                    double hi=Math.Floor((g.Right+RailPlan.Epsilon)*1000)/1000;
                    if(lo>hi)continue;
                    double mid=(lo+hi)/2;
                    foreach(double pos in new[]{Math.Max(lo,Math.Min(hi,best??mid)),mid,lo,hi}){
                        double at=Math.Round(pos,3);
                        if(!tried.Add(at))continue;
                        if(check!=null)check();
                        // Only the ordinary planner can approve positions. It
                        // checks groups, wall clearances, margins and changes.
                        var candidate=RailPlan.Build(book,Request(request,rail.Id,at));
                        if(!candidate.Ready)continue;
                        result.Add(Evaluate(candidate,paths,frame,at-origin,Math.Max(0,Math.Min(at-g.Left,g.Right-at))));
                    }
                }
            }
            return result.OrderByDescending(s=>s.Count).ThenBy(s=>Math.Round(s.Length,3)).ThenBy(s=>s.Bends)
                .ThenByDescending(s=>s.Room).ThenBy(s=>s.Plan.Target.Id).ThenBy(s=>s.Plan.Request.Distance).ToArray();
        }
    }
}
