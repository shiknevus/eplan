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
        internal string Name="",Filter="";
        internal double Area,Fill=-1,Opening;
        internal bool Duct,Manual,Curved;
        internal XYZ A,B;
        internal JumpTarget Target;
        internal string Label {get{return (Name==""?"路径":Name)+" ["+Id+"]";}}
    }
    internal sealed class WireFinding {
        internal WireMode Kind;
        internal string Issue,Advice;
        internal int At=-1;
        internal WireNode Node;
        internal bool Missing;
        internal string Detail {get{return Issue+(Advice==""?"":"。"+Advice);}}
    }
    internal sealed class WireRun {
        internal long Id,Source,Destination;
        internal string Number="",Start="",End="",AKey="",BKey="",Length="",Cable="",Spec="",Color="",Size="",Signal="",Potential="";
        internal string Locked="",Routing="",Preset="",Material="",Note="",Group="",GaugeOrigin="",RadiusOrigin="";
        internal bool Routed,Selected,Complete,ManualGroup;
        internal double Diameter,Radius;
        internal RouteLink Link;
        internal Port A,B;
        internal CircuitWire Circuit;
        internal XYZ[] Points=new XYZ[0];
        internal long[] RouteIds=new long[0];
        internal readonly List<WireNode> Nodes=new List<WireNode>();
        internal readonly List<JumpTarget> Places=new List<JumpTarget>();
        internal readonly List<WireFinding> Findings=new List<WireFinding>();
        internal string Code {get{return Number!=""?Number:Id>0?"#"+Id:Circuit!=null?"图 #"+Circuit.Id:"—";}}
        internal string PathText {get{return String.Join(" → ",Nodes.Select(n=>n.Label));}}
        internal string Vertices {get{return String.Join(" → ",Points.Select(x=>x.ToString()));}}
        internal string State {get{return Id==0?"无三维连接":Routed?"已布线":"未布线";}}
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
        internal void Flag(WireMode kind,string issue,string remedy="",bool missing=false,int at=-1,WireNode node=null){
            Findings.Add(new WireFinding{Kind=kind,Issue=issue,Advice=remedy,Missing=missing,At=at,Node=node});
        }
        internal string Text {
            get{return Title+" "+Id+" "+Length+" "+Cable+" "+Spec+" "+Color+" "+Size+" "+Signal+" "+Potential+" "+Material+" "+
                Note+" "+Group+" "+PathText+" "+String.Join(" ",Findings.Select(f=>f.Issue));}
        }
        internal static string Measure(double value){return value>0?XYZ.Number(value)+" mm":"未提供";}
        internal double Distance {get{return WireGeometry.Length(Points);}}
        internal bool SameEnds(WireRun other){
            return other!=null && other.Id==Id && Source==other.Source && Destination==other.Destination &&
                AKey==other.AKey && BKey==other.BKey && Start==other.Start && End==other.End && Number==other.Number;
        }
        internal bool SamePath(WireRun other) {
            return other!=null && Routed==other.Routed && Points.SequenceEqual(other.Points) && RouteIds.SequenceEqual(other.RouteIds);
        }
        internal bool SameRecord(WireRun other){
            return SameEnds(other) && SamePath(other) && Length==other.Length && Routing==other.Routing &&
                Preset==other.Preset && Locked==other.Locked && Material==other.Material &&
                Spec==other.Spec && Size==other.Size && Color==other.Color && Cable==other.Cable;
        }
        internal void CopyOverrides(WireRun old) {
            if(old==null)return;
            if(old.GaugeOrigin=="本次指定"){Diameter=old.Diameter;GaugeOrigin=old.GaugeOrigin;}
            if(old.RadiusOrigin=="本次指定"){Radius=old.Radius;RadiusOrigin=old.RadiusOrigin;}
            if(old.ManualGroup){Group=old.Group;ManualGroup=true;}
        }
    }
    internal sealed class WireBook {
        internal string Project,Path,Space,Scope="";
        internal long SpaceId;
        internal bool ReadOnly;
        internal RouteScene Scene=new RouteScene();
        internal readonly List<WireRun> Rows=new List<WireRun>();
        internal readonly Dictionary<long,WireNode> Nodes=new Dictionary<long,WireNode>();
        internal readonly List<string> Notes=new List<string>();
        internal readonly Dictionary<long,WireRun> Before=new Dictionary<long,WireRun>();
        internal readonly List<DuctResult> Ducts=new List<DuctResult>();
        internal readonly WireLimits Limits=new WireLimits();
        internal string NetworkStamp="";
        internal IEnumerable<WireRun> Visible {get{return Rows.Where(x=>x.Selected);}}
        internal void Analyse(Action check=null) {
            foreach(var w in Rows){
                if(check!=null)check();
                w.Findings.RemoveAll(x=>x.Kind!=WireMode.Check);
                if(w.Id==0)continue;
                if(w.Diameter<=0)w.Flag(WireMode.Clearance,"缺少绝缘外径","请核实部件外径或为本次检查指定数值，截面积不能代替外径",true);
                if(w.Group=="")w.Flag(WireMode.Separation,"回路类别未确认","请指定动力、控制、模拟、通信或光纤等类别",true);
                if(w.Preset!="" && w.Nodes.Any(x=>x.Filter!=""))
                    w.Flag(WireMode.Separation,"已指定布线途径","请复核指定途径和连接筛选器，指定途径可能优先");
                if(!w.Routed || w.Points.Length<2)continue;
                WireGeometry.Bends(w);
                if(w.Diameter>0)WireGeometry.Obstacles(w,Scene.Bodies,Limits.Gap,check);
            }
            Ducts.Clear();
            Ducts.AddRange(WireGeometry.Occupation(Rows,Nodes.Values,Limits,check));
            WireGeometry.Separate(Rows,Limits,check);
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
            foreach(var w in before){
                WireRun now;
                Require(actual.TryGetValue(w.Id,out now) && w.SameEnds(now),"连接端点或线号发生改变 "+w.Code);
                if(!requested.Contains(w.Id)){
                    Require(w.SameRecord(now),"未勾选的连接发生改变 "+w.Code);
                    continue;
                }
                Require(now.Available && now.Routing==w.Routing && now.Material==w.Material && now.Spec==w.Spec &&
                    now.Size==w.Size && now.Color==w.Color && now.Cable==w.Cable && now.Preset==w.Preset,
                    "线材、布线类型或指定途径改变 "+w.Code);
                Require(now.Routed && now.Points.Length>=2 && now.Distance>0,"重布未得到有效路径 "+w.Code);
                var length=AuditRules.Metres(now.Length,"");
                Require(length.HasValue && length.Value>0,"线长缺失、为零或单位不明 "+w.Code+" "+now.Length);
            }
        }
    }
}
