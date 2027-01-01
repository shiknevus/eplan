using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ZBPlugins.Electrical;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal enum WireMode { Check,Trace,Reroute,Clearance,Duct,Bend,Separation }
    internal sealed class WireNode {
        internal long Id,Parent;
        internal string Name="",Filter="",Allowed="",Denied="";
        internal double Area,Fill=-1,Opening,Slot,Finger;
        internal bool Duct,Manual,Curved;
        internal XYZ A,B;
        internal JumpTarget Target;
        internal string Label {get{return (Name==""?"路径":Name)+" ["+Id+"]";}}
        internal string Rule {get{return (Allowed!=""?"仅允许 "+Allowed:Denied!=""?"禁止 "+Denied:"")+
            (Filter==""?"":"  EPLAN 筛选器 "+Filter);}}
    }
    internal sealed class WireSlot {
        internal WireNode Node;
        internal WireRun Wire;
        internal int At,Axis,Side;
        internal XYZ Point;
    }
    internal sealed class WireFinding {
        internal WireMode Kind;
        internal string Issue,Advice;
        internal int At=-1;
        internal XYZ? Point;
        internal WireNode Node;
        internal bool Missing;
        internal bool Schematic;
        internal string Detail {get{return Issue+(Advice==""?"":"。"+Advice);}}
    }
    internal sealed class WireRun {
        internal long Id,Source,Destination;
        internal string Number="",Start="",End="",AKey="",BKey="",Length="",Cable="",Spec="",Color="",Size="",Signal="",Potential="";
        internal string Locked="",Routing="",Preset="",Material="",Note="",Group="",GaugeOrigin="",RadiusOrigin="";
        string initialGauge,initialRadius,initialGroup;
        double initialDiameter,initialBend;
        internal bool Routed,Selected,Complete,ManualGroup;
        internal double Diameter,Radius;
        internal RouteLink Link;
        internal Port A,B;
        internal CircuitWire Circuit;
        internal XYZ[] Points=new XYZ[0];
        internal long[] RouteIds=new long[0];
        internal readonly List<WireNode> Nodes=new List<WireNode>();
        internal readonly List<WireSlot> Slots=new List<WireSlot>();
        internal readonly List<JumpTarget> Places=new List<JumpTarget>();
        internal readonly List<WireFinding> Findings=new List<WireFinding>();
        // A read-only view of the measured geometry. While the command thread
        // joins the schematic, its findings, slots and jump targets stay private.
        internal WireRun Preview(){
            var row=new WireRun{Id=Id,Source=Source,Destination=Destination,Number=Number,Start=Start,End=End,
                AKey=AKey,BKey=BKey,A=A,B=B,Length=Length,Cable=Cable,Spec=Spec,Color=Color,Size=Size,Signal=Signal,
                Potential=Potential,Material=Material,Note=Note,Group=Group,GaugeOrigin=GaugeOrigin,RadiusOrigin=RadiusOrigin,
                Locked=Locked,Routing=Routing,Preset=Preset,Routed=Routed,Selected=Selected,Complete=Complete,
                Diameter=Diameter,Radius=Radius,Link=Link,Points=Points,RouteIds=RouteIds};
            row.Nodes.AddRange(Nodes);
            return row;
        }
        internal string Code {get{return Number!=""?Number:Id>0?"#"+Id:Circuit!=null?"图 #"+Circuit.Id:"—";}}
        internal string PathText {get{return String.Join(" → ",Nodes.Select(n=>n.Label));}}
        internal string Sheath {get{return Cable!=""?"C:"+Cable:"W:"+Id;}}
        internal string Vertices {get{return String.Join(" → ",Points.Select(x=>x.ToString()));}}
        internal string State {get{return Id==0?(Circuit==null?"疑似断点":"无三维连接"):Routed?"已布线":"未布线";}}
        internal string Title {get{return Code+"    "+Start+" → "+End;}}
        internal string Block {
            get {
                if(Id<=0)return "需要先在 EPLAN 创建三维连接";
                if(Locked!="")return Locked;
                if(!Complete || A==null || B==null || A==B || Source==0 || Destination==0)return "两端连接点不完整";
                if(Routing!="RoutingWithNetwork" && Routing!="RoutingWithoutNetwork")return "未知布线类型";
                return "";
            }
        }
        internal bool Available {get{return Block=="";}}
        internal bool Has(long id){return Source==id || Destination==id || Nodes.Any(n=>n.Id==id || n.Parent==id);}
        internal void Flag(WireMode kind,string issue,string remedy="",bool missing=false,int at=-1,WireNode node=null,XYZ? point=null){
            Findings.Add(new WireFinding{Kind=kind,Issue=issue,Advice=remedy,Missing=missing,At=at,Node=node,Point=point});
        }
        internal string Text {
            get{return Title+" "+Id+" "+Length+" "+Cable+" "+Spec+" "+Color+" "+Size+" "+Signal+" "+Potential+" "+Material+" "+
                Note+" "+Group+" "+PathText+" "+String.Join(" ",Findings.Select(f=>f.Issue));}
        }
        internal static string Measure(double value){return value>0?XYZ.Number(value)+" mm":"未提供";}
        internal double Distance {get{return WireGeometry.Length(Points);}}
        internal string Category {get{return Group==""?"未分类":Group+(ManualGroup?"（指定）":"（推断）");}}
        internal string Delta(WireRun old){
            decimal? diff=AuditRules.Metres(Length,"")-AuditRules.Metres(old.Length,"");
            return !diff.HasValue?"不可比较":(diff.Value>0?"+":"")+(diff.Value*1000).ToString("0.###",CultureInfo.InvariantCulture)+" mm";
        }
        internal bool SameEnds(WireRun other){
            return other!=null && other.Id==Id && Source==other.Source && Destination==other.Destination &&
                AKey==other.AKey && BKey==other.BKey && Start==other.Start && End==other.End && Number==other.Number;
        }
        internal bool SamePath(WireRun other) {
            return other!=null && Routed==other.Routed && Points.SequenceEqual(other.Points) && RouteIds.SequenceEqual(other.RouteIds);
        }
        internal string Comparison(WireRun other){
            if(other==null)return "";
            if(Routed!=other.Routed)return Routed?"已完成布线":"已失去布线";
            if(!Points.SequenceEqual(other.Points))return "走向改变";
            return !RouteIds.SequenceEqual(other.RouteIds)?"仅路径对象更新":"路径未变";
        }
        internal bool SameAttributes(WireRun other){
            return other!=null && Routing==other.Routing && Signal==other.Signal && Potential==other.Potential && Note==other.Note &&
                Preset==other.Preset && Locked==other.Locked && Material==other.Material &&
                Spec==other.Spec && Size==other.Size && Color==other.Color && Cable==other.Cable;
        }
        internal bool SameRecord(WireRun other){
            return SameEnds(other) && SamePath(other) && Length==other.Length && SameAttributes(other);
        }
        internal void SetParameters(double? od,double? bend,string category){
            if(initialGauge==null){
                initialGauge=GaugeOrigin;initialRadius=RadiusOrigin;initialGroup=Group;
                initialDiameter=Diameter;initialBend=Radius;
            }
            if(od.HasValue){
                Diameter=od.Value==0?initialDiameter:od.Value;
                GaugeOrigin=od.Value==0?initialGauge:"本次指定";
            }
            if(bend.HasValue){
                Radius=bend.Value==0?initialBend:bend.Value;
                RadiusOrigin=bend.Value==0?initialRadius:"本次指定";
            }
            if(category!=null){
                ManualGroup=category!="";
                Group=ManualGroup?category:initialGroup;
            }
        }
        internal void CopyOverrides(WireRun old) {
            if(old==null)return;
            SetParameters(old.GaugeOrigin=="本次指定"?old.Diameter:(double?)null,
                old.RadiusOrigin=="本次指定"?old.Radius:(double?)null,old.ManualGroup?old.Group:null);
        }
    }
    internal sealed class WireBook {
        internal string Project,Path,Space,Scope="";
        internal long SpaceId;
        internal bool ReadOnly,Scoped;
        internal RouteScene Scene=new RouteScene();
        internal readonly List<WireRun> Rows=new List<WireRun>();
        internal readonly Dictionary<long,WireNode> Nodes=new Dictionary<long,WireNode>();
        internal readonly List<string> Notes=new List<string>();
        internal readonly Dictionary<long,WireRun> Before=new Dictionary<long,WireRun>();
        internal readonly HashSet<long> Review=new HashSet<long>();
        internal readonly Dictionary<long,string> Reverted=new Dictionary<long,string>();
        internal readonly HashSet<long> PreviousPick=new HashSet<long>();
        internal readonly HashSet<long> SelectedNodes=new HashSet<long>();
        internal readonly List<DuctResult> Ducts=new List<DuctResult>();
        internal readonly WireLimits Limits=new WireLimits();
        internal string NetworkStamp="";
        internal IEnumerable<WireRun> Visible {get{return Rows.Where(x=>x.Selected);}}
        internal WireBook Preview(){
            var view=new WireBook{Project=Project,Path=Path,Space=Space,SpaceId=SpaceId,Scope=Scope,ReadOnly=ReadOnly,
                Scoped=Scoped,Scene=Scene};
            view.Rows.AddRange(Visible.Select(w=>w.Preview()));
            return view;
        }
        internal void KeepParameters(WireBook last){
            Limits.Warning=last.Limits.Warning;Limits.Full=last.Limits.Full;
            Limits.Gap=last.Limits.Gap;Limits.Parallel=last.Limits.Parallel;Limits.Opening=last.Limits.Opening;
            var prior=last.Rows.Where(w=>w.Id>0).ToDictionary(w=>w.Id);
            foreach(var w in Rows){
                WireRun old;
                if(prior.TryGetValue(w.Id,out old) && w.SameEnds(old) && w.SameAttributes(old))w.CopyOverrides(old);
            }
            foreach(var n in Nodes.Values){
                WireNode old;
                if(!last.Nodes.TryGetValue(n.Id,out old) || n.Parent!=old.Parent || !n.A.Equals(old.A) || !n.B.Equals(old.B))continue;
                n.Opening=old.Opening;n.Allowed=old.Allowed;n.Denied=old.Denied;
            }
        }
        internal void Analyse(Action check=null) {
            var bodies=Scene.Bodies.ToArray();
            foreach(var w in Rows){
                if(check!=null)check();
                w.Findings.RemoveAll(x=>x.Kind!=WireMode.Check);
                if(w.Id==0)continue;
                if(w.Diameter<=0)w.Flag(WireMode.Clearance,"缺少绝缘外径","请核实部件外径或为本次检查指定数值，截面积不能代替外径",true);
                if(w.Group=="")w.Flag(WireMode.Separation,"回路类别未确认","请指定动力、控制、模拟、通信或光纤等类别",true);
                if(w.Preset!="" && w.Nodes.Any(x=>x.Filter!=""))
                    w.Flag(WireMode.Separation,"已指定布线途径","请复核指定途径和连接筛选器，指定途径可能优先");
                if(!w.Routed || w.Points.Length<2){
                    foreach(var kind in new[]{WireMode.Clearance,WireMode.Bend,WireMode.Separation})
                        w.Flag(kind,"没有有效轨迹","暂不进行几何检查",true);
                    if(!w.Routed)w.Flag(WireMode.Duct,"未布线","不参与路径占用计算",true);
                    continue;
                }
                if(w.Nodes.Count==0)w.Flag(WireMode.Duct,"没有途经路径数据","请核对是否采用无路径网络布线",true);
                WireGeometry.Bends(w);
                if(w.Diameter>0)WireGeometry.Obstacles(w,bodies,Limits.Gap,check);
            }
            Ducts.Clear();
            Ducts.AddRange(WireGeometry.Occupation(Rows,Nodes.Values,Limits,check));
            WireGeometry.Separate(Rows,Limits,check);
        }
    }
    internal sealed class WireSideEffect:InvalidOperationException {
        internal readonly long[] Ids;
        readonly IList<WireRun> initial;
        readonly Dictionary<long,string> reasons;
        static string Change(WireRun old,WireRun now){
            var notes=new List<string>();
            if(!old.SameEnds(now))notes.Add("端点或线号变化");
            if(!old.SameAttributes(now))notes.Add("连接属性变化");
            if(old.Length!=now.Length)notes.Add("线长 "+old.Length+" → "+now.Length);
            if(!old.SamePath(now))notes.Add(now.Comparison(old));
            return String.Join("，",notes);
        }
        internal WireSideEffect(WireRun[] extra,IList<WireRun> before,Dictionary<long,WireRun> actual)
            :base("EPLAN 联动修改了 "+extra.Length+" 条未勾选连接，已中止重布。\r\n"+
            String.Join("\r\n",extra.Take(8).Select(w=>w.Code+"    "+Change(w,actual[w.Id])+"    "+w.Start+" → "+w.End))+
            (extra.Length>8?"\r\n…":"")+"\r\n请复核路径网络、共用途径或电缆芯。不会自动扩大重布范围。"){
            initial=before;
            Ids=extra.Select(w=>w.Id).ToArray();
            reasons=extra.ToDictionary(w=>w.Id,w=>Change(w,actual[w.Id]));
        }
        internal void ReviewRollback(WireBook reviewed,WireBook fresh,long[] chosen){
            var rows=fresh.Rows.Where(w=>w.Id>0).ToDictionary(w=>w.Id);
            if(fresh.Path!=reviewed.Path || fresh.SpaceId!=reviewed.SpaceId || fresh.NetworkStamp!=reviewed.NetworkStamp ||
                rows.Count!=initial.Count || initial.Any(w=>!rows.ContainsKey(w.Id) || !w.SameRecord(rows[w.Id])))
                throw new InvalidOperationException("中止后重新读取的连接或路径网络与写入前不一致。请先在 EPLAN 核实，暂不继续重布。");
            fresh.Scope=reviewed.Scope;
            fresh.PreviousPick.UnionWith(chosen);
            fresh.Review.UnionWith(chosen.Concat(Ids));
            foreach(var pair in reasons)fresh.Reverted.Add(pair.Key,pair.Value);
        }
    }
    internal static class WireGuard {
        static void Require(bool condition,string error){if(!condition)throw new InvalidOperationException(error);}
        internal static WireRun[] Verify(WireBook reviewed,WireBook live,long[] ids) {
            Require(reviewed!=null && live!=null && !reviewed.ReadOnly && !live.ReadOnly,"工程或布局空间为只读。");
            Require(reviewed.SpaceId==live.SpaceId && reviewed.Path==live.Path && reviewed.NetworkStamp==live.NetworkStamp,
                "布局空间、路径网络或部件位置已变化，请重新检查。");
            Require(ids!=null && ids.Length>0 && ids.All(i=>i>0) && ids.Distinct().Count()==ids.Length,"请明确勾选要重布的三维连接。");
            var old=reviewed.Visible.Where(x=>x.Id>0).ToDictionary(w=>w.Id);
            var current=live.Rows.Where(x=>x.Id>0).ToDictionary(w=>w.Id);
            var result=new List<WireRun>();
            foreach(long id in ids){
                WireRun w,now;
                Require(old.TryGetValue(id,out w) && w.Available,"连接不在已核对的可写范围 #"+id);
                Require(current.TryGetValue(id,out now) && now.Available && w.SameRecord(now),"连接、保护状态、端点或线长已变化，请重新检查 "+w.Code);
                result.Add(now);
            }
            return result.ToArray();
        }
        internal static void CheckResult(IList<WireRun> before,IList<WireRun> after,ISet<long> requested) {
            var actual=after.ToDictionary(w=>w.Id);
            Require(requested.Count>0 && before.Count==after.Count && requested.All(id=>actual.ContainsKey(id)),
                "重布后连接数量或标识改变，已中止。");
            var sideEffects=before.Where(w=>!requested.Contains(w.Id) && actual.ContainsKey(w.Id) && !w.SameRecord(actual[w.Id])).ToArray();
            if(sideEffects.Length>0)throw new WireSideEffect(sideEffects,before,actual);
            foreach(var w in before){
                WireRun now;
                Require(actual.TryGetValue(w.Id,out now) && w.SameEnds(now),"连接端点或线号发生改变 "+w.Code);
                if(!requested.Contains(w.Id))continue;
                Require(now.Available && w.SameAttributes(now),"线材、电位、信号、描述、布线类型或指定途径改变 "+w.Code);
                Require(now.Routed && now.Points.Length>=2 && now.Distance>0,"重布未得到有效路径 "+w.Code);
                var length=AuditRules.Metres(now.Length,"");
                Require(length.HasValue && length.Value>0,"线长缺失、为零或单位不明 "+w.Code+" "+now.Length);
            }
        }
    }
}
