using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZBPlugins.Electrical {
    internal sealed class InterfaceMatch {
        internal InterfaceRow Row;
        internal Contact[] Pins=new Contact[0];
        internal readonly List<string> Problems=new List<string>(),Unknown=new List<string>();
        internal bool Pass {get{return Problems.Count+Unknown.Count==0;}}
        internal bool Incomplete {get{return Problems.Count==0 && Unknown.Count>0;}}
        internal string Status {get{return Problems.Count>0?Problems[0]:Unknown.Count>0?Unknown[0]:"已核对";}}
        internal string Detail {get{return String.Join("，",Problems.Concat(Unknown));}}
        internal string Actual {get{return String.Join(" / ",Pins.Select(p=>p.Face).Distinct());}}
        internal string[] Export(){
            return new[]{Row.Source,Row.Group,Row.Description,Row.Spec,Row.Device,Row.Plug,Row.Pin,Row.Signal,Row.Potential,Row.Direction,
                Row.Peer,Row.PeerPlug,Row.PeerPin,Row.Note,Row.Range,Status,Detail,Actual,
                String.Join(" / ",Pins.Select(p=>p.Signal).Where(x=>x!="").Distinct()),
                String.Join(" / ",Pins.Select(p=>p.Potential).Where(x=>x!="").Distinct()),
                String.Join(" / ",Pins.Select(p=>p.Direction).Where(x=>x!="").Distinct()),
                String.Join(" / ",Pins.SelectMany(p=>p.Wires.Select(w=>w.Other(p))).Where(x=>x!=null).Select(x=>x.Label).Distinct()),
                String.Join(" / ",Pins.Select(p=>p.Page).Distinct())};
        }
    }
    internal sealed class InterfaceIndex {
        readonly Dictionary<string,PinGroup> index=new Dictionary<string,PinGroup>(StringComparer.OrdinalIgnoreCase);
        readonly CircuitBook book;
        // Exact full DT or exact, entire location/device path. Never use
        // Contains/EndsWith, and never pick the first matching short suffix.
        static string Text(string name){return (name??"").Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();}
        static string Path(string name){
            if(name.StartsWith("="))return name;
            return Regex.Replace(name.TrimStart('+','-'),@"[\\/+.-]+","/");
        }
        static string Last(string name){int k=name.LastIndexOf('/');return k<0?name:name.Substring(k+1);}
        // A terminal strip can have hundreds of pins and appear in hundreds of
        // schedule rows. Build secondary indexes only for groups actually read.
        sealed class PinGroup {
            internal readonly List<Contact> Items=new List<Contact>();
            Dictionary<string,PinGroup> plugs;
            Dictionary<string,List<Contact>> numbers;
            internal bool Ambiguous;
            internal void Add(Contact p){
                if(Items.Count!=0){
                    if(Items[Items.Count-1]==p)return;
                    if(!Ambiguous && !String.Equals(Items[0].DeviceRoot,p.DeviceRoot,StringComparison.OrdinalIgnoreCase))Ambiguous=true;
                }
                Items.Add(p);
            }
            internal PinGroup Plug(string key){
                if(Items.Count==1)return Text(Items[0].Plug)==key?this:null;
                PinGroup group;
                if(plugs==null){
                    var byPlug=new Dictionary<string,PinGroup>();
                    foreach(var pin in Items){
                        string name=Text(pin.Plug);
                        if(!byPlug.TryGetValue(name,out group))byPlug.Add(name,group=new PinGroup());
                        group.Add(pin);
                    }
                    plugs=byPlug;
                }
                return plugs.TryGetValue(key,out group)?group:null;
            }
            static void AddNumber(Dictionary<string,List<Contact>> map,string key,Contact pin){
                List<Contact> list;
                if(!map.TryGetValue(key,out list))map.Add(key,list=new List<Contact>());
                list.Add(pin);
            }
            internal Contact[] Pins(string key){
                if(Items.Count==1){
                    var pin=Items[0];
                    return Text(pin.Number)==key || Text(pin.TerminalName)==key?new[]{pin}:new Contact[0];
                }
                if(numbers==null){
                    var byNumber=new Dictionary<string,List<Contact>>();
                    foreach(var pin in Items){
                        string number=Text(pin.Number),side=Text(pin.TerminalName);
                        AddNumber(byNumber,number,pin);
                        if(side!=number)AddNumber(byNumber,side,pin);
                    }
                    numbers=byNumber;
                }
                List<Contact> result;
                return numbers.TryGetValue(key,out result)?result.ToArray():new Contact[0];
            }
        }
        void Put(string key,Contact p){
            if(key=="")return;
            PinGroup group;
            if(!index.TryGetValue(key,out group))index.Add(key,group=new PinGroup());
            group.Add(p);
        }
        internal InterfaceIndex(CircuitBook data,Action check=null){
            book=data;
            foreach(var p in data.Pins.Values){
                if(check!=null)check();
                string device=Text(p.DeviceRoot);
                if(device=="")continue;
                Put(device,p);
                int location=device.IndexOf('+');
                if(location<0 && device.StartsWith("="))location=device.IndexOf('-');
                string relative=Path(location>=0?device.Substring(location):device);
                if(relative=="")continue;
                Put(relative,p);Put(Last(relative),p);
                if(p.Plug!=""){
                    Put(relative+"/"+Text(p.Plug),p);Put(device+"/"+Text(p.Plug),p);
                }
            }
        }
        static bool Short(string dt){return !dt.Contains("/") && !dt.Contains("=") && !dt.Contains("+") && !dt.Contains("-");}
        Contact[] Candidates(string dt,string plug,string pin,InterfaceMatch result,bool target){
            string label=target?"对端":"";
            if(dt==""){result.Problems.Add("缺"+label+"接口代号");return new Contact[0];}
            PinGroup matches;
            string path=Path(Text(dt));
            if(!index.TryGetValue(path,out matches)){
                result.Problems.Add(label+"设备未找到");return new Contact[0];
            }
            if(Short(dt))result.Unknown.Add(label+"仅有短代号，需核对路径");
            if(plug!=""){
                matches=matches.Plug(Text(plug));
                if(matches==null){result.Problems.Add(label+"插头未找到");return new Contact[0];}
            }
            if(matches.Ambiguous)result.Unknown.Add(label+"设备路径不唯一");
            var set=pin==""?matches.Items.ToArray():matches.Pins(Text(pin));
            if(set.Length==0){result.Problems.Add(label+"针脚未找到");return set;}
            if(pin=="")result.Unknown.Add(label+"缺针脚，已列出候选");
            else if(set.Length>1 && set.Select(x=>Text(x.Plug)).Distinct().Skip(1).Any())result.Unknown.Add(label+"插头不唯一");
            if(set.Any(x=>x.Duplicate))result.Problems.Add(label+"同名针脚待复核");
            if(set.Any(x=>x.Partial))result.Unknown.Add(label+"针脚数据不全");
            if(set.Any(x=>x.Over))result.Problems.Add(label+"超过接线数");
            return set;
        }
        // Walk through contacts of terminals and connectors only. A signal
        // several components away does not validate a direct peer connection.
        bool Reached(Contact[] starts,Contact[] ends){
            var targets=new HashSet<Contact>(ends);
            var queue=new Queue<Contact>(starts);
            var seen=new HashSet<Contact>(starts);
            while(queue.Count>0){
                var p=queue.Dequeue();
                foreach(var wire in p.Wires){
                    var peer=wire.Other(p);
                    if(peer==null)continue;
                    if(targets.Contains(peer))return true;
                    if(!peer.Terminal && !peer.Connector)continue;
                    foreach(string key in peer.Forward){
                        Contact next;
                        if(!book.Pins.TryGetValue(key,out next))continue;
                        if(targets.Contains(next))return true;
                        if(seen.Add(next))queue.Enqueue(next);
                    }
                }
            }
            return false;
        }
        static void CompareField(InterfaceMatch match,string name,string value,IEnumerable<string> values){
            if(value=="")return;
            var found=values.Select(Text).Where(x=>x!="").Distinct().ToArray();
            if(found.Length==0)match.Unknown.Add("图纸未提供"+name);
            else if(!found.Contains(Text(value)))match.Problems.Add(name+"不一致");
            else if(found.Length>1)match.Unknown.Add("同针脚有多个"+name);
        }
        internal InterfaceMatch Check(InterfaceRow row){
            var result=new InterfaceMatch{Row=row};
            if(row.Duplicate)result.Problems.Add("表内重复针脚");
            if(row.Range!="")result.Unknown.Add("范围 "+row.Range+" 需逐针核对");
            var set=result.Pins=Candidates(row.Device,row.Plug,row.Pin,result,false);
            if(set.Length==0)return result;
            var wires=set.SelectMany(p=>p.Wires).Distinct().ToArray();
            bool spare=row.Spare;
            if(spare && wires.Length>0)result.Problems.Add("表内预留已有接线");
            if(!spare && wires.Length==0)result.Problems.Add("尚未接线");
            if(wires.Any(w=>w.Issue!=""))result.Unknown.Add("连接读取不完整");
            if(!spare || wires.Length!=0){
                CompareField(result,"信号",row.Signal,wires.Select(w=>w.Signal));
                CompareField(result,"电位",row.Potential,wires.Select(w=>w.Potential));
            }
            if(row.Direction!=""){
                var directions=set.Select(c=>c.Direction).Where(x=>x!="").Distinct().ToArray();
                if(row.Direction!="IN" && row.Direction!="OUT")result.Unknown.Add("表内方向无法识别");
                else if(directions.Length!=1)result.Unknown.Add("图纸方向不明确");
                else if(row.Direction!=directions[0])result.Problems.Add("输入输出方向不一致");
            }
            if(row.Peer!="" || row.PeerPin!="" || row.PeerPlug!=""){
                var target=Candidates(row.Peer,row.PeerPlug,row.PeerPin,result,true);
                if(target.Length>0 && !Reached(set,target))result.Problems.Add("未找到对应接线");
            }
            if(set.All(p=>p.Number==""))result.Unknown.Add("图纸针脚未编号");
            if(book.Notes.Count>0)result.Unknown.Add("原理图读取受限");
            return result;
        }
    }
}
