using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins.Mounting {
    internal sealed class WireEnd {
        internal long Device;
        internal string Pin,Label,Position;
        internal bool SamePin(WireEnd p){return Device!=0 && Device==p.Device && Pin!="" && Pin==p.Pin;}
        internal bool Same(WireEnd p){return Device==p.Device && Pin==p.Pin && Label==p.Label && Position==p.Position;}
        internal XElement Xml(string tag) {
            return new XElement(tag,new XAttribute("device",Device),new XAttribute("pin",Pin),
                new XAttribute("label",Label),new XAttribute("position",Position));
        }
        internal static WireEnd Read(XElement e){
            return new WireEnd{Device=(long)e.Attribute("device"),Pin=(string)e.Attribute("pin"),
                Label=(string)e.Attribute("label"),Position=(string)e.Attribute("position")};
        }
    }
    internal sealed class RailWire {
        internal long Id;
        internal WireEnd A,B;
        internal string Number,Length,Route;
        internal bool Routed;
        internal bool Touches(HashSet<long> ids){return ids.Contains(A.Device) || ids.Contains(B.Device);}
        internal string Status {get{return Routed?"已布线":"未布线";}}
        internal string Code {get{return String.IsNullOrWhiteSpace(Number)?"未编号 ["+Id+"]":Number;}}
        internal string WireLength {get{return String.IsNullOrWhiteSpace(Length)?"未记录":Length;}}
        internal bool Same(RailWire x) {
            return Id==x.Id && Number==x.Number && Length==x.Length && Routed==x.Routed && Route==x.Route &&
                A.Same(x.A) && B.Same(x.B);
        }
        internal bool SameEnds(RailWire w) {
            return (A.SamePin(w.A) && B.SamePin(w.B)) || (A.SamePin(w.B) && B.SamePin(w.A));
        }
        internal XElement Xml(){
            return new XElement("wire",new XAttribute("id",Id),new XAttribute("number",Number),
                new XAttribute("length",Length),new XAttribute("routed",Routed),new XAttribute("path",Route),
                A.Xml("from"),B.Xml("to"));
        }
        internal static RailWire Read(XElement e){
            return new RailWire{Id=(long)e.Attribute("id"),Number=(string)e.Attribute("number"),
                Length=(string)e.Attribute("length"),Routed=(bool)e.Attribute("routed"),Route=(string)e.Attribute("path"),
                A=WireEnd.Read(e.Element("from")),B=WireEnd.Read(e.Element("to"))};
        }
    }
    internal sealed class WireChange {
        internal RailWire Before,After;
        internal string Reason;
        internal bool Review;
        internal RailWire Wire {get{return After??Before;}}
        internal static string Changed(string before,string after){
            return before==after?before:before+" → "+after;
        }
        internal string[] Cells() {
            return new[]{Reason,Before==null || After==null?Wire.Code:Changed(Before.Code,After.Code),
                Before==null || After==null?Wire.A.Label:Changed(Before.A.Label,After.A.Label),
                Before==null || After==null?Wire.B.Label:Changed(Before.B.Label,After.B.Label),
                Before==null?"—":Before.WireLength,After==null?"—":After.WireLength,
                Before==null || After==null?Wire.Status:Changed(Before.Status,After.Status)};
        }
        internal static WireChange Compare(RailWire old,RailWire now) {
            var row=new WireChange{Before=old,After=now,Review=true};
            if(now==null){row.Reason="原连接已不在移位范围";return row;}
            if(old==null){row.Reason="新增关联连接";return row;}
            var reasons=new List<string>();
            if(old.Id!=now.Id)reasons.Add("连接已重建");
            if(old.Number!=now.Number)reasons.Add("线号改变");
            bool ends=old.A.SamePin(now.A) && old.B.SamePin(now.B);
            if(!ends || old.A.Label!=now.A.Label || old.B.Label!=now.B.Label)
                reasons.Add(old.A.Pin=="" || old.B.Pin=="" || now.A.Pin=="" || now.B.Pin==""?"端点信息不全":"端点改变");
            bool moved=old.A.Position!=now.A.Position || old.B.Position!=now.B.Position;
            if(old.Length!=now.Length)reasons.Add("线长改变");
            if(!now.Routed)reasons.Add(old.Routed?"已失去布线":"未布线");
            else if(old.Route!=now.Route || !old.Routed)reasons.Add("路径改变");
            else if(moved)reasons.Add("端点移动，路径未变");
            if(String.IsNullOrWhiteSpace(now.Length))reasons.Add("缺少线长");
            else if(moved && old.Length==now.Length)reasons.Add("线长未变");
            if(now.A.Position=="" || now.B.Position=="")reasons.Add("坐标待核实");
            row.Review=reasons.Count!=0;
            row.Reason=row.Review?String.Join("，",reasons):"记录未变";
            return row;
        }
    }
    internal sealed class RailWatch {
        internal long Id;
        internal string Name,Position;
        internal long[] Members;
    }
    internal sealed class RailResult {
        internal readonly List<WireChange> Rows=new List<WireChange>();
        internal readonly List<RailWatch> Moved=new List<RailWatch>();
        internal readonly List<string> Missing=new List<string>();
    }
    internal sealed class RailRecord {
        internal string ProjectPath,Guid,Space;
        internal long SpaceId;
        internal DateTime At;
        internal readonly List<RailWatch> Devices=new List<RailWatch>();
        internal readonly List<RailWire> Wires=new List<RailWire>();
        internal static RailRecord Capture(RailBook book,IEnumerable<RailPart> parts) {
            var r=new RailRecord {ProjectPath=book.Path,Guid=book.Guid,Space=book.Space,SpaceId=book.SpaceId,At=DateTime.Now};
            foreach(var p in parts.Where(x=>!x.Pending))r.Devices.Add(new RailWatch{Id=p.ObjectId,Name=p.Name,Position=p.Shape,Members=p.Members});
            var members=new HashSet<long>(r.Devices.SelectMany(x=>x.Members));
            r.Wires.AddRange(book.Wires.Where(x=>x.Touches(members)));
            return r;
        }
        internal bool Matches(RailBook book){
            return SpaceId==book.SpaceId && String.Equals(ProjectPath,book.Path,StringComparison.OrdinalIgnoreCase) &&
                Space==book.Space && Guid==book.Guid;
        }
        // The reader supplies all member IDs for the original and current
        // placement trees. Unrelated connections never enter the comparison.
        internal static WireChange[] Compare(IEnumerable<RailWire> previous,IEnumerable<RailWire> current) {
            var before=previous.OrderBy(w=>w.Id).ToList();
            var after=current.ToDictionary(x=>x.Id);
            var unmatched=new List<RailWire>();
            var rows=new List<WireChange>();
            foreach(var wire in before) {
                RailWire same;
                if(after.TryGetValue(wire.Id,out same)){
                    rows.Add(WireChange.Compare(wire,same));after.Remove(wire.Id);
                }else unmatched.Add(wire);
            }
            foreach(var wire in unmatched) {
                var matches=after.Values.Where(wire.SameEnds).Take(2).ToArray();
                // A repeated wire number is never an identity. If parallel
                // wires were rebuilt, keep ambiguous adds/removals separate.
                if(matches.Length==1 && unmatched.Count(matches[0].SameEnds)==1) {
                    rows.Add(WireChange.Compare(wire,matches[0]));after.Remove(matches[0].Id);
                }else rows.Add(WireChange.Compare(wire,null));
            }
            rows.AddRange(after.Values.Select(x=>WireChange.Compare(null,x)));
            return rows.OrderByDescending(r=>r.Review).ThenBy(r=>r.Wire.Number).ThenBy(r=>r.Wire.Id).ToArray();
        }
        internal static string Location(RailBook book) {
            string root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string key=book.Path.ToUpperInvariant()+"\n"+book.Guid+"\n"+book.SpaceId;
            using(var hash=System.Security.Cryptography.SHA256.Create()){
                string name=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","");
                return Path.Combine(root,"ZBPlugins","Wiring",name+".xml");
            }
        }
        internal void Save(string path) {
            var root=new XElement("before",new XAttribute("format",1),new XAttribute("project",ProjectPath),
                new XAttribute("guid",Guid),new XAttribute("space",Space),new XAttribute("id",SpaceId),
                new XAttribute("time",At),Devices.Select(d=>new XElement("device",new XAttribute("id",d.Id),
                    new XAttribute("name",d.Name),new XAttribute("position",d.Position),
                    d.Members.Select(x=>new XElement("member",x)))),Wires.Select(w=>w.Xml()));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp=path+"."+System.Guid.NewGuid().ToString("N")+".tmp";
            try {
                root.Save(tmp,SaveOptions.DisableFormatting);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        internal static RailRecord Load(string path,RailBook book) {
            if(!File.Exists(path))return null;
            using(var reader=XmlReader.Create(path,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null})){
                var e=XElement.Load(reader);
                if(e.Name!="before" || (int?)e.Attribute("format")!=1)throw new InvalidDataException("接线核对记录版本不匹配，请重新核对。");
                var r=new RailRecord{ProjectPath=(string)e.Attribute("project"),Space=(string)e.Attribute("space"),
                    Guid=(string)e.Attribute("guid"),SpaceId=(long)e.Attribute("id"),At=(DateTime)e.Attribute("time")};
                if(!r.Matches(book))return null;
                r.Devices.AddRange(e.Elements("device").Select(v=>new RailWatch{Id=(long)v.Attribute("id"),
                    Name=(string)v.Attribute("name"),Position=(string)v.Attribute("position"),
                    Members=v.Elements("member").Select(m=>(long)m).ToArray()}));
                r.Wires.AddRange(e.Elements("wire").Select(RailWire.Read));
                return r;
            }
        }
    }
}
