using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZBPlugins.Electrical {
    // A pin is a function occurrence plus a pin index. Never key a circuit by
    // potential name, a short DT, wire number or a displayed page reference.
    internal sealed class Contact {
        internal long Function;
        internal int Index,Limit;
        internal string Device="",Plug="",Pin="",Page="",Caption="",Kind="",Direction="",DirectionRaw="";
        internal bool Terminal,Connector,Duplicate,Picked,AllowRepeat,Placed,Partial,OtherSide;
        internal JumpTarget Target;
        internal readonly List<string> Forward=new List<string>();
        internal readonly List<CircuitWire> Wires=new List<CircuitWire>();
        internal string Key {get{return KeyOf(Function,Index);}}
        internal string Junction;
        internal int Ways;
        internal bool SameJunction(Contact other){return other!=null && Junction!=null && Junction==other.Junction;}
        internal static string KeyOf(long fn,int slot){return fn+"/"+slot;}
        internal string DeviceRoot {
            get{int k=Device.LastIndexOf(':');return k>0 && k>Device.LastIndexOf('-')?Device.Substring(0,k):Device;}
        }
        internal string Number {get{return DeviceRoot.Length<Device.Length?Device.Substring(DeviceRoot.Length+1):Pin;}}
        internal string Side {get{return DeviceRoot!=Device && Pin!=Number?Pin:"";}}
        internal string TerminalName {get{return Number+(Side!=""?" / "+Side:"");}}
        internal string Face {get{return DeviceRoot+(Plug==""?"":"/"+Plug)+(Number==""?"":":"+Number);}}
        internal string Label {get{return Face+(Side!=""?" / "+Side:Number=="" || Kind=="Plug" || Terminal?" / 侧 "+(Index+1):"");}}
        internal bool Reserved {get{return Regex.IsMatch(Caption??"",@"备用|预留|\bspare\b|\breserved\b",RegexOptions.IgnoreCase);}}
        internal bool Over {get{return Limit>0 && Wires.Count>Limit;}}
        internal string State {
            get{
                var issues=new List<string>();
                if(Duplicate)issues.Add("重名针脚");
                if(Over)issues.Add("超过接线数");
                if(Partial)issues.Add("数据不全");
                if(Reserved)issues.Add(Wires.Count==0 && !OtherSide?"预留":"预留已接");
                if(issues.Count==0)issues.Add(Wires.Count==0?(OtherSide?"另侧已用":"空闲"):"已用");
                return String.Join(" / ",issues);
            }
        }
        internal string Signal {get{return String.Join(" / ",Wires.Select(w=>w.Signal).Where(s=>!String.IsNullOrEmpty(s)).Distinct());}}
        internal string Potential {get{return String.Join(" / ",Wires.Select(w=>w.Potential).Where(s=>!String.IsNullOrEmpty(s)).Distinct());}}
    }
    internal sealed class CircuitWire {
        internal long Id,ModelId;
        // Valid only for the current modal review. No native object is retained.
        internal string LocationKey="";
        internal Contact A,B;
        internal string Number="",Cable="",Core="",Signal="",Potential="",Text="",Spec="",Source="",Destination="",Issue="";
        internal bool Picked,Template;
        internal JumpTarget[] Places=new JumpTarget[0];
        internal Contact Other(Contact c){return A==c?B:B==c?A:null;}
        internal string Code {get{return String.IsNullOrWhiteSpace(Number)?"#"+Id:Number;}}
        internal string CableCore {get{return Cable+(Core==""?"":" / "+Core);}}
        internal string Ends {get{return (A==null?Source:A.Label)+" → "+(B==null?Destination:B.Label);}}
    }
    internal sealed class CircuitStep {
        internal Contact From,To;
        internal CircuitWire Wire;
        internal int Depth;
        internal bool Seen;
        internal string Summary {get{return (Wire==null?"电位传递":Wire.Code)+(Seen?"（汇合或回路）":"");}}
    }
    internal sealed class CircuitBook {
        internal string Project,Path;
        internal readonly Dictionary<string,Contact> Pins=new Dictionary<string,Contact>();
        internal readonly List<CircuitWire> Wires=new List<CircuitWire>();
        internal readonly List<string> Notes=new List<string>();
        internal void Add(CircuitWire w){
            Wires.Add(w);
            if(w.A!=null)w.A.Wires.Add(w);
            if(w.B!=null && w.B!=w.A)w.B.Wires.Add(w);
        }
        internal void Complete(){
            // A two-sided terminal or plug is a single physical contact.
            // Keep both pin indices for tracing and flag only repeated addresses.
            foreach(var p in Pins.Values){p.Duplicate=false;p.Junction=null;p.OtherSide=false;}
            // A four-sided terminal can have twelve opposite-pin references
            // but only two real wires. Count external ways once per contact.
            foreach(var p in Pins.Values){
                if(p.Junction!=null)continue;
                var group=new List<Contact>{p};
                p.Junction=p.Key;
                if(p.Terminal || p.Connector)for(int i=0;i<group.Count;i++){
                    foreach(var key in group[i].Forward){
                        Contact other;
                        if(Pins.TryGetValue(key,out other) && other.Junction==null &&
                            other.Function==p.Function && other.Face==p.Face){
                            other.Junction=p.Key;group.Add(other);
                        }
                    }
                }
                int ways=group.SelectMany(x=>x.Wires).Where(w=>w.A==null || !w.A.SameJunction(w.B)).Select(w=>w.Id).Distinct().Count()+
                    group.SelectMany(x=>x.Forward).Where(key=>Pins.ContainsKey(key) && !p.SameJunction(Pins[key])).Distinct().Count();
                int used=group.Count(x=>x.Wires.Count!=0);
                foreach(var side in group){
                    side.Ways=ways;side.OtherSide=used>(side.Wires.Count==0?0:1);
                }
            }
            foreach(var g in Pins.Values.Where(x=>x.Number!="" && x.Device!="" && !x.AllowRepeat && !x.Partial)
                .GroupBy(x=>new{x.Face,x.Kind})){
                bool sides=g.First().Terminal || g.First().Kind=="Plug" || g.First().Kind=="Socket" ||
                    g.First().DeviceRoot!=g.First().Device;
                if(g.Count()>1 && (!sides || g.Select(p=>p.Function).Distinct().Count()>1))
                    foreach(var p in g)p.Duplicate=true;
            }
        }
        static string Root(Dictionary<string,string> paths,string key){
            string parent;
            while(paths.TryGetValue(key,out parent))key=parent;
            return key;
        }
        // Forward through EPLAN's explicit opposite-pin mapping only. This
        // prevents crossing from one circuit of a relay or cable into another.
        internal List<CircuitStep> Trace(Contact start,bool forward) {
            var result=new List<CircuitStep>();
            if(start==null)return result;
            var seen=new HashSet<string>{start.Key};
            var wires=new HashSet<long>();
            var joins=new HashSet<string>();
            var internalJoins=new Dictionary<string,string>();
            var queue=new Queue<KeyValuePair<Contact,int>>();
            queue.Enqueue(new KeyValuePair<Contact,int>(start,0));
            while(queue.Count>0) {
                var at=queue.Dequeue();
                Action<Contact,CircuitWire> visit=(to,w)=>{
                    bool again=to!=null && !seen.Add(to.Key);
                    result.Add(new CircuitStep{From=at.Key,To=to,Wire=w,Depth=at.Value+1,Seen=again});
                    if(to!=null && !again)queue.Enqueue(new KeyValuePair<Contact,int>(to,at.Value+1));
                };
                foreach(var w in at.Key.Wires.OrderBy(x=>x.Id))
                    if(wires.Add(w.Id))visit(w.Other(at.Key),w);
                if(!forward)continue;
                foreach(string other in at.Key.Forward) {
                    Contact target;
                    if(other==at.Key.Key || !Pins.TryGetValue(other,out target))continue;
                    string pair=String.CompareOrdinal(at.Key.Key,other)<0?at.Key.Key+"|"+other:other+"|"+at.Key.Key;
                    if(!joins.Add(pair))continue;
                    if(at.Key.SameJunction(target)){
                        // Preserve actual declared forwarding edges and all
                        // real wires, suppress only redundant internal loops.
                        var a=Root(internalJoins,at.Key.Key);var b=Root(internalJoins,other);
                        if(a==b)continue;
                        internalJoins[b]=a;
                    }
                    visit(target,null);
                }
            }
            return result;
        }
    }
}
