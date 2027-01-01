using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZBPlugins.Mounting {
    // All intervals are in mm along the target rail's own start-to-end axis.
    // These values can be used by the preview thread without any EPLAN calls.
    internal enum RailMode { Insert,Move,Inspect }
    internal enum RailPosition { FromStart,FromEnd,At,Shift }
    internal sealed class RailLine {
        internal long Id;
        internal string Name,Frame,Origin,End,Direction,Problem;
        internal bool StartsAtRight;
        internal double Length;
        internal readonly List<RailBlock> Obstacles=new List<RailBlock>();
        internal readonly List<RailBlock> Surroundings=new List<RailBlock>();
        public override string ToString(){return Name+"    "+RailPlan.Mm(Length)+" mm";}
    }
    internal sealed class RailBlock {
        internal string Key,Name;
        internal double Left,Right;
        internal RailSection Section;
    }
    // Y and Z are measured in the rail frame. A free rail interval can
    // still be unusable for tall equipment next to a wiring duct.
    internal struct RailSection {
        internal double Bottom,Top,Back,Front;
        internal bool Intersects(RailSection other) {
            return Math.Min(Top,other.Top)-Math.Max(Bottom,other.Bottom)>RailPlan.Epsilon &&
                Math.Min(Front,other.Front)-Math.Max(Back,other.Back)>RailPlan.Epsilon;
        }
    }
    internal sealed class RailPart {
        internal string Key,Name,Number,Variant,Description,Shape,Mate,Problem;
        internal long ObjectId,Group,Source;
        internal bool Pending,Plate,Picked;
        internal int Reference,Unit,Remaining;
        internal double Left,Width,Grip;
        internal RailSection Section;
        internal double Right {get{return Left+Width;}}
        internal long[] Members=new long[0];
        internal string Label {get{return Name+(Pending && Remaining>1?"  ("+Unit+"/"+Remaining+")":"");}}
        internal string Category {get{return Pending?"待安装":Plate?"端板 / 固定件":Source!=0?"已上轨":"其他已安装";}}
        internal static bool EndPiece(string description) {
            return Regex.IsMatch(description??"",@"端板|挡板|端盖|隔板|终端固定件|端子固定件|终端夹|端夹|终端挡块|端部固定|端子挡块|端子排堵头|端子排止动|\bend[- ]?(plate|cover|bracket|clamp|stop|holder)\b|Abschlussdeckel|Endhalter",RegexOptions.IgnoreCase);
        }
    }
    internal sealed class RailBook {
        internal string Project,Path,Space,Guid;
        internal long SpaceId,PickedRail;
        internal bool ReadOnly;
        internal readonly List<RailLine> Rails=new List<RailLine>();
        internal readonly List<RailPart> Parts=new List<RailPart>();
        internal readonly List<RailWire> Wires=new List<RailWire>();
        internal readonly List<RailAnchor> Anchors=new List<RailAnchor>();
        internal int SkippedAnchors=0;
        internal string RailName(long id) {
            var rail=Rails.FirstOrDefault(r=>r.Id==id);
            return rail==null?"":rail.Name;
        }
    }
    internal sealed class RailRequest {
        internal RailMode Mode;
        internal RailPosition Position;
        internal long Target;
        internal double Distance,Gap,Margin;
        internal bool EndPlates=true;
        internal string[] Keys=new string[0];
    }
    internal sealed class RailChange {
        internal RailPart Part;
        internal double Start;
        internal string Reason;
        internal double End {get{return Start+Part.Width;}}
        internal bool MovesTo(long id) {
            return Part.Pending || Part.Source!=id || Math.Abs(Part.Left-Start)>RailPlan.Epsilon;
        }
    }
    internal sealed class RailPlan {
        internal const double Epsilon=.0001;
        internal static string Mm(double x){return x.ToString("0.###",CultureInfo.InvariantCulture);}
        internal RailRequest Request;
        internal RailLine Target;
        internal string Error;
        internal readonly List<RailChange> Items=new List<RailChange>();
        internal readonly List<RailWire> Wires=new List<RailWire>();
        internal readonly List<RailBlock> Gaps=new List<RailBlock>();
        internal IEnumerable<RailChange> Changes {get{return Items.Where(x=>x.MovesTo(Request.Target));}}
        internal int Extra {get{return Items.Count(x=>x.Reason!="");}}
        internal bool Ready {get{return Error==null && Items.Count!=0;}}
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        static bool Valid(double v){return !Double.IsNaN(v) && !Double.IsInfinity(v);}
        static double Distance(RailPart a,RailPart b) {
            return Math.Max(0,Math.Max(a.Left-b.Right,b.Left-a.Right));
        }
        // A native group is indivisible. Only follow an adjacent end piece
        // when it actually borders this selection, not the next terminal bank.
        static List<RailPart> Expand(RailBook book,RailPart[] chosen,bool plates,Dictionary<string,string> reasons) {
            var set=new HashSet<RailPart>(chosen);
            var queue=new Queue<RailPart>(chosen);
            var groups=book.Parts.Where(x=>x.Group!=0).ToLookup(x=>x.Group);
            var borders=book.Parts.Where(x=>x.Source!=0 && x.Plate).ToLookup(x=>x.Source);
            while(queue.Count>0) {
                var item=queue.Dequeue();
                if(item.Group!=0)foreach(var other in groups[item.Group])if(set.Add(other)) {
                    reasons.Add(other.Key,"原生组");queue.Enqueue(other);
                }
                if(!plates || item.Source==0)continue;
                foreach(var other in borders[item.Source]) {
                    if(set.Contains(other))continue;
                    double d=Distance(item,other);
                    if(d>.5+Epsilon)continue;
                    if(book.Parts.Any(neighbor=>neighbor.Source==item.Source && !neighbor.Plate &&
                        !set.Contains(neighbor) && Distance(other,neighbor)+Epsilon<d))continue;
                    set.Add(other);reasons.Add(other.Key,"随组端板");queue.Enqueue(other);
                }
            }
            return set.OrderBy(p=>p.Source).ThenBy(p=>p.Left).ThenBy(p=>p.Key,StringComparer.Ordinal).ToList();
        }
        internal static List<RailBlock> Free(RailLine target,ISet<string> removed,double gap,double margin) {
            var result=new List<RailBlock>();
            double at=margin,end=target.Length-margin;
            foreach(var p in target.Obstacles.Where(p=>!removed.Contains(p.Key)).OrderBy(p=>p.Left)) {
                double limit=Math.Min(end,p.Left-gap);
                if(limit>at+Epsilon)result.Add(new RailBlock{Left=at,Right=limit});
                at=Math.Max(at,p.Right+gap);
                if(at>=end-Epsilon)break;
            }
            if(end>at+Epsilon)result.Add(new RailBlock{Left=at,Right=end});
            return result;
        }
        internal static RailPlan Build(RailBook book,RailRequest request) {
            return Build(book,request,false);
        }
        internal static RailPlan Pattern(RailBook book,RailRequest request) {
            return Build(book,request,true);
        }
        static RailPlan Build(RailBook book,RailRequest request,bool pattern) {
            var plan=new RailPlan {Request=request,Target=book.Rails.FirstOrDefault(x=>x.Id==request.Target)};
            try{plan.Arrange(book,pattern);}
            catch(InvalidOperationException e){plan.Error=e.Message;}
            return plan;
        }
        void Arrange(RailBook book,bool pattern) {
            var q=Request;
            var choices=book.Parts.ToDictionary(x=>x.Key);
            Require(q.Keys.Length!=0,q.Mode==RailMode.Inspect?"请勾选要核对接线的元件。":"请勾选要排布的元件。");
            Require(q.Keys.Distinct().Count()==q.Keys.Length && q.Keys.All(choices.ContainsKey),"元件或待安装数量已变化，请刷新后重选。");
            var chosen=q.Keys.Select(k=>choices[k]).ToArray();
            Require(q.Mode==RailMode.Insert || chosen.All(x=>!x.Pending),"仅能移动或核对已安装的元件。");
            var reasons=new Dictionary<string,string>();
            var items=Expand(book,chosen,q.EndPlates,reasons);
            foreach(var p in items)Items.Add(new RailChange{Part=p,Start=p.Left,Reason=reasons.ContainsKey(p.Key)?reasons[p.Key]:""});
            var ids=new HashSet<long>(items.SelectMany(x=>x.Members));
            Wires.AddRange(book.Wires.Where(w=>w.Touches(ids)));
            if(q.Mode==RailMode.Inspect)return;
            Require(Target!=null,"请先选择目标导轨。");
            Require(String.IsNullOrEmpty(Target.Problem),Target.Problem);
            Require(Valid(q.Gap) && Valid(q.Margin) && q.Gap>=0 && q.Margin>=0 && Valid(q.Distance),"间距和端部留量须为非负数，位置须为有效数字。");
            Require(Target.Length>q.Margin*2,"两端留量已占满目标导轨。");
            foreach(var p in items) {
                Require(String.IsNullOrEmpty(p.Problem),p.Name+" - "+p.Problem);
                Require(Valid(p.Width) && p.Width>Epsilon,p.Name+" 的实际占宽无效。");
            }
            var removed=new HashSet<string>(items.Select(x=>x.Key));
            Gaps.AddRange(Free(Target,removed,q.Gap,q.Margin));
            if(q.Mode==RailMode.Move) {
                long source=items[0].Source;
                Require(source!=0 && items.All(x=>x.Source==source),"成组移动请选同一根导轨上的元件。其他已安装元件可用「导轨智能插入」。");
                Require(q.Position!=RailPosition.Shift || source==q.Target,"相对移位仅适用于原导轨。跨轨请选择目标起点或自动寻找空位。");
                double start=items.Min(x=>x.Left);
                double width=items.Max(x=>x.Right)-start;
                double to=q.Position==RailPosition.Shift?start+q.Distance:q.Position==RailPosition.At?q.Distance:
                    Find(width,q.Position==RailPosition.FromEnd,Gaps,items,start);
                foreach(var item in Items)item.Start=to+(item.Part.Left-start);
            }else{
                Require(q.Position!=RailPosition.Shift,"插入时请选择目标起点或自动寻找空位。");
                Pack(chosen,q);
            }
            if(pattern)return;
            CheckPositions(q);
            Require(Changes.Any(),"当前位置与预览相同，无需移动。");
            // Stationary members of a loose multi-insert do not belong in
            // the affected wire list.
            ids=new HashSet<long>(Changes.SelectMany(x=>x.Part.Members));
            Wires.RemoveAll(w=>!w.Touches(ids));
        }
        double Find(double width,bool reverse,IEnumerable<RailBlock> gaps,IEnumerable<RailPart> items,double start) {
            // Convert each obstacle to the range of *group origins* that
            // would put one of the individual solids into it.
            var limits=(from x in items from b in Target.Surroundings where x.Section.Intersects(b.Section)
                        select new RailBlock{Left=b.Left-(x.Right-start),Right=b.Right-(x.Left-start),Name=b.Name}).ToList();
            var blocked=reverse?limits.OrderByDescending(b=>b.Right):limits.OrderBy(b=>b.Left);
            string hit=null;
            foreach(var slot in reverse?gaps.Reverse():gaps) {
                if(slot.Right-slot.Left+Epsilon<width)continue;
                double pos=reverse?slot.Right-width:slot.Left;
                foreach(var b in blocked) {
                    if(pos<=b.Left+Epsilon || pos>=b.Right-Epsilon)continue;
                    pos=reverse?b.Left:b.Right;hit=b.Name;
                }
                if(pos>=slot.Left-Epsilon && pos+width<=slot.Right+Epsilon)return pos;
            }
            throw new InvalidOperationException((hit==null?"":"受 "+hit+" 限制，")+"找不到能容纳 "+Mm(width)+
                " mm 的连续空位，请调整目标导轨、间距或留量。");
        }
        void Pack(RailPart[] chosen,RailRequest q) {
            bool reverse=q.Position==RailPosition.FromEnd;
            double cursor=reverse?Target.Length-q.Margin:q.Position==RailPosition.At?q.Distance:q.Margin;
            Require(cursor>=q.Margin-Epsilon && cursor<=Target.Length-q.Margin+Epsilon,"起点超出导轨可用范围。");
            var used=new HashSet<RailPart>();
            var open=Gaps.ToList();
            // Preserve native groups and adjacent end pieces as rigid blocks.
            foreach(var picked in chosen) {
                if(used.Contains(picked))continue;
                var block=new HashSet<RailPart>{picked};
                bool more;
                do {
                    more=false;
                    foreach(var v in Items.Select(i=>i.Part)) {
                        if(used.Contains(v) || block.Contains(v))continue;
                        if(block.Any(x=>(x.Group!=0 && x.Group==v.Group) ||
                            (q.EndPlates && x.Source!=0 && x.Source==v.Source && (x.Plate || v.Plate) && Distance(x,v)<=.5+Epsilon))) {
                            block.Add(v);more=true;
                        }
                    }
                }while(more);
                double left=block.Min(x=>x.Left),width=block.Max(x=>x.Right)-left;
                if(block.Count>1)Require(picked.Source!=0 && block.All(x=>x.Source==picked.Source),"成组元件需共同位于一根导轨。");
                double to=q.Position==RailPosition.At?cursor:Find(width,reverse,open,block,left);
                foreach(var item in Items.Where(i=>block.Contains(i.Part)))item.Start=to+(item.Part.Left-left);
                used.UnionWith(block);
                if(q.Position==RailPosition.At){cursor=to+width+q.Gap;continue;}
                // Reserve this block, retaining shorter gaps for the next
                // device even if an earlier, wider one had to skip them.
                var next=new List<RailBlock>();
                foreach(var g in open) {
                    if(g.Left<to-q.Gap-Epsilon)
                        next.Add(new RailBlock{Left=g.Left,Right=Math.Min(g.Right,to-q.Gap)});
                    if(g.Right>to+width+q.Gap+Epsilon)
                        next.Add(new RailBlock{Left=Math.Max(g.Left,to+width+q.Gap),Right=g.Right});
                }
                open=next;
            }
        }
        void CheckPositions(RailRequest q) {
            var removed=new HashSet<string>(Items.Select(x=>x.Part.Key));
            foreach(var item in Items) {
                Require(item.Start>=q.Margin-Epsilon && item.End<=Target.Length-q.Margin+Epsilon,
                    item.Part.Name+" 超出目标导轨可用范围。");
                var hit=Target.Obstacles.FirstOrDefault(p=>!removed.Contains(p.Key) &&
                    p.Left<item.End+q.Gap-Epsilon && p.Right>item.Start-q.Gap+Epsilon);
                Require(hit==null,item.Part.Name+" 与 "+(hit==null?"":hit.Name)+" 重叠或间距不足。");
                var adjacent=Target.Surroundings.FirstOrDefault(b=>item.Part.Section.Intersects(b.Section) &&
                    b.Left<item.End-Epsilon && b.Right>item.Start+Epsilon);
                Require(adjacent==null,item.Part.Name+" 可能碰到 "+(adjacent==null?"":adjacent.Name)+"，请调整位置。");
            }
        }
        internal bool SameAs(RailPlan other) {
            return Ready && other.Ready && Target!=null && other.Target!=null && Target.Id==other.Target.Id &&
                Target.Frame==other.Target.Frame && Target.Length==other.Target.Length && Items.Count==other.Items.Count &&
                Items.Zip(other.Items,(a,b)=>a.Part.Key==b.Part.Key && a.Part.Name==b.Part.Name &&
                    a.Part.Number==b.Part.Number && a.Part.Variant==b.Part.Variant && a.Part.Source==b.Part.Source &&
                    a.Part.Group==b.Part.Group && a.Part.Shape==b.Part.Shape && a.Part.Mate==b.Part.Mate &&
                    Math.Abs(a.Part.Grip-b.Part.Grip)<Epsilon &&
                    a.Part.Members.SequenceEqual(b.Part.Members) && a.Reason==b.Reason &&
                    Math.Abs(a.Part.Left-b.Part.Left)<Epsilon && Math.Abs(a.Part.Width-b.Part.Width)<Epsilon &&
                    Math.Abs(a.Start-b.Start)<Epsilon).All(x=>x) &&
                Wires.Count==other.Wires.Count && Wires.Zip(other.Wires,(a,b)=>a.Same(b)).All(x=>x);
        }
    }
}
