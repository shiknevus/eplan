using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ZBPlugins.Electrical {
    internal sealed class InterfaceRow {
        internal string Source="",Group="",Description="",Spec="",Device="",Plug="",Pin="",Signal="",Potential="",Direction="",Peer="",
            PeerPlug="",PeerPin="",Note="",Range="";
        internal bool Duplicate;
        internal string Address {get{return Device+(Plug==""?"":"/"+Plug)+(Pin==""?"":":"+Pin);}}
        internal string Target {get{return Peer+(PeerPlug==""?"":"/"+PeerPlug)+(PeerPin==""?"":":"+PeerPin);}}
        internal bool Spare {get{return Regex.IsMatch(Description+" "+Note+" "+Signal,@"备用|预留|\breserved\b|\bspare\b",RegexOptions.IgnoreCase);}}
        static string Split(ref string device,ref string pin){
            device=device.Replace('：',':').Trim();
            string range=Regex.Match(device,@"[（(][^()（）]*?[-~～][^()（）]*?[）)]$").Value;
            if(range!="")device=device.Substring(0,device.Length-range.Length).TrimEnd();
            int colon=device.LastIndexOf(':');
            if(colon>0 && pin==""){
                pin=device.Substring(colon+1).Trim();device=device.Substring(0,colon).Trim();
            }
            return range;
        }
        internal void Parse(){
            if(Peer==""){
                var path=Regex.Match(Note,@"^(?:去往|前往|来自|接至|至|到|从|接)?\s*([A-Za-z0-9=+.-]+(?:[/-][A-Za-z0-9_.]+)+(?::[A-Za-z0-9_.]+)?)\s*$");
                if(path.Success)Peer=path.Groups[1].Value;
            }
            if(Direction=="")Direction=Regex.Match(Spec,@"(?:^|[/\s])(IN|OUT)$",RegexOptions.IgnoreCase).Groups[1].Value;
            if(Direction==""){
                if(Regex.IsMatch(Note,"^(去往|前往|至|到)"))Direction="OUT";
                if(Regex.IsMatch(Note,"^(来自|从)"))Direction="IN";
            }
            Direction=Direction.ToUpperInvariant();
            if(new[]{"输入","接收","入","I","INPUT"}.Contains(Direction))Direction="IN";
            if(new[]{"输出","发送","出","O","OUTPUT"}.Contains(Direction))Direction="OUT";
            Range=Split(ref Device,ref Pin);
            Range+=Split(ref Peer,ref PeerPin);
        }
    }

    internal sealed class InterfaceTable {
        internal string File="";
        internal readonly List<string> Notes=new List<string>();
        internal readonly List<InterfaceRow> Rows=new List<InterfaceRow>();
        sealed class Block {
            internal int Id;
            internal string Group="";
            internal readonly Dictionary<string,int> Columns=new Dictionary<string,int>();
        }
        static string Field(string raw){
            string v=Regex.Replace(raw.Trim().ToUpperInvariant(),@"[\s_\-：:]","");
            switch(v){
                case "接口代号":case "接口编号":case "设备标识符":case "设备位号":case "设备代号":case "完整设备标识符":
                case "元件代号":case "设备":case "DT":case "DEVICE":case "INTERFACE":case "CONNECTORID":case "端子排":return "id";
                case "插头":case "插头代号":case "插头编号":case "连接器":case "连接器代号":case "PLUG":case "CONNECTOR":return "plug";
                case "针脚":case "针脚号":case "针号":case "管脚":case "引脚":case "引脚号":case "脚号":case "端子":case "端子号":
                case "连接点":case "连接点代号":case "PIN":case "PINNO":case "PINNUMBER":return "pin";
                case "信号名":case "信号":case "信号名称":case "信号代号":case "SIGNAL":case "SIGNALNAME":return "signal";
                case "电位":case "电位名":case "电位名称":case "POTENTIAL":case "POTENTIALNAME":return "potential";
                case "输入输出":case "方向":case "信号方向":case "I/O":case "IO":case "DIRECTION":return "dir";
                case "对端":case "对端接口":case "对端设备":case "目标设备":case "对端接口代号":case "目标接口":case "PEER":case "TARGET":return "peer";
                case "对端插头":case "对端连接器":case "目标插头":case "目标连接器":case "PEERPLUG":case "TARGETPLUG":return "peerplug";
                case "对端针脚":case "目标针脚":case "目标连接点":case "对端引脚":case "PEERPIN":case "TARGETPIN":return "peerpin";
                case "规格":case "型号":case "接口类型":case "SPEC":return "spec";
                case "备注":case "说明":case "NOTE":case "NOTES":return "note";
                case "用途":case "接口名称":case "名称":case "功能":case "DESCRIPTION":return "name";
                default:return v.EndsWith("接口")?"name":"";
            }
        }
        static List<Block> Header(Dictionary<int,string> line){
            var fields=line.ToDictionary(c=>c.Key,c=>Field(c.Value));
            var ids=fields.Where(x=>x.Value=="id").Select(x=>x.Key).OrderBy(x=>x).ToArray();
            if(ids.Length==0 && fields.ContainsValue("pin")){
                ids=fields.Where(x=>x.Value=="plug").Select(x=>x.Key).OrderBy(x=>x).ToArray();
                foreach(int i in ids)fields[i]="id";
            }
            var groups=new List<Block>();
            if(ids.Length==0 || fields.Values.Count(s=>s!="")<2)return groups;
            int start=0;
            for(int i=0;i<ids.Length;i++){
                int end=Int32.MaxValue;
                if(i+1<ids.Length){
                    end=ids[i+1];
                    // In a horizontal schedule each section can start with
                    // a cabinet label and specification BEFORE the address.
                    var name=fields.Where(f=>f.Key>ids[i] && f.Key<end && f.Value=="name").OrderBy(x=>x.Key).LastOrDefault();
                    if(name.Value!=null && line[name.Key].EndsWith("接口"))end=name.Key;
                }
                var g=new Block{Id=ids[i],Group=InputSheet.Column(ids[i])+" 列"};
                foreach(var field in fields.Where(x=>x.Key>=start && x.Key<end && x.Value!="")){
                    if(g.Columns.ContainsKey(field.Value))throw new InvalidDataException("同一接口组包含重复列「"+line[field.Key]+"」，请区分本端和对端。");
                    g.Columns.Add(field.Value,field.Key);
                    if(field.Value=="name")g.Group=line[field.Key];
                }
                groups.Add(g);start=end;
            }
            return groups;
        }
        internal void Append(InputSheet table,Action check=null){
            Notes.AddRange(table.Notes.Select(s=>table.Name+" "+s));
            var blocks=new List<Block>();
            foreach(var pair in table.Rows){
                if(check!=null)check();
                int row=pair.Key;
                if(pair.Value.Values.Any(v=>Field(v)=="id" || Field(v)=="plug")){
                    var header=Header(pair.Value);
                    if(header.Count>0){blocks=header;continue;}
                }
                foreach(var block in blocks){
                    Func<string,string> v=field=>block.Columns.ContainsKey(field)?table.Get(row,block.Columns[field]):"";
                    if(!block.Columns.Values.Any(c=>table.Get(row,c)!=""))continue;
                    var r=new InterfaceRow{Source=table.Name+"!"+InputSheet.Column(block.Id)+row,Group=block.Group,
                        Device=v("id"),Plug=v("plug"),Pin=v("pin"),Description=v("name"),Spec=v("spec"),Note=v("note"),
                        Direction=v("dir"),Peer=v("peer"),PeerPlug=v("peerplug"),PeerPin=v("peerpin"),Signal=v("signal"),Potential=v("potential")};
                    r.Parse();Rows.Add(r);
                    if(Rows.Count>50000)throw new InvalidDataException("接口表超过 50000 条，请分批核对。");
                }
            }
            if(blocks.Count==0)Notes.Add(table.Name+" 未识别到接口代号或设备位号列，已略过。");
        }
        internal static InterfaceTable Load(string source,Action check=null){
            var data=new InterfaceTable{File=source};
            foreach(var sheet in ScheduleReader.Read(source,check)){if(check!=null)check();data.Append(sheet,check);}
            if(data.Rows.Count==0)throw new InvalidDataException("未识别到接口数据。表头请至少包含「接口代号」和「针脚」「信号」「规格」中的一项。");
            foreach(var g in data.Rows.Where(x=>x.Device!="" && x.Pin!="").GroupBy(r=>r.Address,StringComparer.OrdinalIgnoreCase))
                if(g.Count()>1)foreach(var row in g)row.Duplicate=true;
            return data;
        }
    }
}
