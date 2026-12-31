using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using DT=Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace ZBPlugins.Electrical {
    internal sealed class CircuitNative {
        readonly CircuitBook book=new CircuitBook();
        readonly HashSet<long> selected=new HashSet<long>();
        readonly Dictionary<long,Contact[]> contacts=new Dictionary<long,Contact[]>();
        readonly JobStatus job;
        readonly bool full;

        internal CircuitNative(Project p,IEnumerable<StorableObject> selection,JobStatus state,bool inventory) {
            full=inventory;job=state;
            book.Project=p.ProjectName;book.Path=p.ProjectLinkFilePath;
            foreach(var obj in selection)if(obj!=null && obj.IsValid && p.Equals(obj.Project)) {
                selected.Add(obj.ObjectIdentifier);
                var def=obj as ConnectionDefinitionPoint;
                if(def!=null)foreach(var c in def.Connections)selected.Add(c.ObjectIdentifier);
            }
        }
        static string Read(Func<object> get) {return ToolUi.Value(get).Trim();}
        static string Direction(string type){
            switch(type){
                case "AnalogInput":case "DigitalInput":case "BusIn":return "IN";
                case "AnalogOutput":case "DigitalOutput":case "BusOut":return "OUT";
                default:return "";
            }
        }
        static string Clean(string value) {
            var entries=value.Split(';');
            string s=entries.FirstOrDefault(v=>v.StartsWith("zh_CN@",StringComparison.OrdinalIgnoreCase))??entries[0];
            return s.Length>5 && s[5]=='@'?s.Substring(6).Trim():s.Trim();
        }
        Contact[] Register(Function f) {
            if(f==null || !f.IsValid)return new Contact[0];
            long id=f.ObjectIdentifier;Contact[] cached;
            if(contacts.TryGetValue(id,out cached))return cached;
            var result=new List<Contact>();
            string name=f.Name??"",category=f.FunctionCategory.ToString();
            bool terminal=category=="Terminal" || category=="IsolatingTerminal";
            bool plug=category=="Plug" || category=="Socket" || category=="DeviceEndTerminal" || category=="PLCTerminal";
            var page=f.Page;
            string text=full?Clean(Read(()=>f.Properties.FUNC_TEXT)):"";
            var target=Navigation.Point(f,terminal?"端子":plug?"连接器":"原理图元件",name);
            foreach(var pin in f.Pins??new Pin[0]) {
                var c=new Contact{Function=id,Index=pin.Index,Device=name,Page=page==null?"":page.Name,
                    Caption=text,Kind=category,Terminal=terminal,Connector=plug,Picked=selected.Contains(id),
                    Target=target,Placed=page!=null};
                try{
                    c.Pin=Read(()=>pin.Designation);
                    if(String.IsNullOrWhiteSpace(c.Pin) && !terminal)c.Pin=Read(()=>pin.Name);
                    if(full){
                        c.Limit=pin.MaxConnectionCount;
                        c.AllowRepeat=pin.AreSameConnectionPointDesignationsAllowed;
                        c.DirectionRaw=pin.Signal.ToString();
                        c.Direction=Direction(c.DirectionRaw);
                        foreach(var end in pin.OppositePin??new Pin[0]){
                            var parent=end.ParentFunction;
                            if(parent!=null && parent.IsValid)c.Forward.Add(Contact.KeyOf(parent.ObjectIdentifier,end.Index));
                        }
                    }
                }catch(BaseException){c.Partial=true;}
                if(book.Pins.ContainsKey(c.Key)){book.Pins[c.Key].Partial=true;continue;}
                book.Pins.Add(c.Key,c);result.Add(c);
            }
            return contacts[id]=result.ToArray();
        }
        Contact End(Connection c,bool start) {
            var f=(start?c.StartSymbolReference:c.EndSymbolReference) as Function;
            if(f==null || !f.IsValid)return null;
            var set=Register(f);
            var pin=start?c.StartPin:c.EndPin;
            int index=pin==null?(start?c.StartIndex:c.EndIndex):pin.Index;
            return set.FirstOrDefault(x=>x.Index==index);
        }
        void Add(Connection c) {
            var w=new CircuitWire{Id=c.ObjectIdentifier,Picked=selected.Contains(c.ObjectIdentifier),Template=c.IsTemplate};
            try {
                var props=c.Properties;
                w.Number=Read(()=>props.CONNECTION_DESIGNATION);
                w.Source=Read(()=>props.CONNECTION_SOURCE);
                w.Destination=Read(()=>props.CONNECTION_DESTINATION);
                var native=c.Connection3D;
                if(native!=null && native.IsValid){
                    w.ModelId=native.ObjectIdentifier;w.Picked|=selected.Contains(w.ModelId);
                }
                // Cable core templates without a 3D counterpart have no
                // independent route. Do not count them twice as physical wires.
                if(w.Template && w.ModelId==0 && !w.Picked)return;
                w.A=End(c,true);w.B=End(c,false);
                w.Places=Navigation.ConnectionPoints(c,w.Code);
                if(full || w.ModelId!=0){
                    var cable=c.CableDefinitionLine;
                    w.Cable=cable==null?"":cable.Name;
                    w.Signal=Read(()=>props.POTENTIAL_SIGNAL);w.Potential=Read(()=>props.POTENTIAL_NAME);
                    w.Text=Clean(Read(()=>props.CONNECTION_DESCRIPTION));
                    w.Spec=Read(()=>props.CONNECTION_WIRETYPE);
                }
            }catch(BaseException ex) {
                w.Issue="连接读取不全 "+ex.Message;
                book.Notes.Add(w.Code+" "+w.Issue);
            }
            if(w.Picked) {
                if(w.A!=null)w.A.Picked=true;
                if(w.B!=null)w.B.Picked=true;
            }
            book.Add(w);
        }
        internal CircuitBook Capture(Project project) {
            var objects=new DMObjectsFinder(project);
            job.Report("正在读取多线原理图",3);
            var wires=objects.GetConnections(null).Where(c=>!(c is Connection3D) && c.RepresentationType==DT.Circuit).ToArray();
            for(int i=0;i<wires.Length;i++){
                job.Check();if(i%40==0)job.Report("读取多线连接  "+(i+1)+" / "+wires.Length,5+i*48/wires.Length);
                Add(wires[i]);
            }
            if(full){
                job.Report("核对未接针脚和电位传递",57);
                foreach(var f in objects.GetFunctions(null,false)) {
                    job.Check();
                    if(!f.IsValid || f.IsTemplate || !f.IsPlaced || contacts.ContainsKey(f.ObjectIdentifier))continue;
                    try{
                        if(f.Page!=null && f.Page.PageType==DT.Circuit)Register(f);
                    }catch(BaseException ex){book.Notes.Add("元件 #"+f.ObjectIdentifier+" "+ex.Message);}
                }
                // Forwarding can be declared on only one side of a through contact.
                foreach(var c in book.Pins.Values)foreach(string key in c.Forward.ToArray()){
                    Contact other;
                    if(book.Pins.TryGetValue(key,out other) && !other.Forward.Contains(c.Key))other.Forward.Add(c.Key);
                }
                book.Complete();
            }
            job.Check();return book;
        }
    }
}
