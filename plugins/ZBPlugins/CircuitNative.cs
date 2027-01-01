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
        readonly bool modelSelected;

        internal CircuitNative(Project p,IEnumerable<StorableObject> selection,JobStatus state,bool inventory) {
            full=inventory;job=state;
            book.Project=p.ProjectName;book.Path=p.ProjectLinkFilePath;
            foreach(var obj in selection)if(obj!=null && obj.IsValid && p.Equals(obj.Project)) {
                selected.Add(obj.ObjectIdentifier);
                if(obj is Connection3D)modelSelected=true;
                var def=obj as ConnectionDefinitionPoint;
                if(def!=null)foreach(var c in def.Connections){
                    selected.Add(c.ObjectIdentifier);
                    if(c is Connection3D)modelSelected=true;
                }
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
        Contact[] Register(Function f,Pin[] pins=null) {
            if(f==null || !f.IsValid)return new Contact[0];
            long id=f.ObjectIdentifier;Contact[] cached;
            if(contacts.TryGetValue(id,out cached))return cached;
            pins=pins??f.Pins;
            if(pins==null || pins.Length==0)return contacts[id]=new Contact[0];
            var result=new List<Contact>(pins.Length);
            string name=f.Name??"",category=f.FunctionCategory.ToString();
            bool terminal=category=="Terminal" || category=="IsolatingTerminal";
            bool plug=category=="Plug" || category=="Socket" || category=="DeviceEndTerminal" || category=="PLCTerminal";
            var page=f.Page;
            string pageName=page==null?"":page.Name;
            string text=full?Clean(Read(()=>f.Properties.FUNC_TEXT)):"";
            var target=Navigation.Point(f,terminal?"端子":plug?"连接器":"原理图元件",name);
            foreach(var pin in pins) {
                job.Check();
                var c=new Contact{Function=id,Index=pin.Index,Device=name,Page=pageName,
                    Caption=text,Kind=category,Terminal=terminal,Connector=plug,Picked=selected.Contains(id),
                    Target=target,Placed=page!=null};
                try{
                    // Pin.Designation is an internal identifier (often "1"
                    // for every point of a PLC), Name is the drawn designation.
                    c.Pin=Read(()=>pin.Name);
                    if(category=="PLCTerminal")c.Plug=Read(()=>f.Properties.FUNC_PLCPLUG_DESIGNATION_AUTOMATIC);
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
        static bool SamePin(Connection line,Contact pin,bool start){
            if(pin==null)return true;
            var f=start?line.StartSymbolReference:line.EndSymbolReference;
            if(f==null || !f.IsValid || pin.Function!=f.ObjectIdentifier)return false;
            var end=start?line.StartPin:line.EndPin;
            return pin.Index==(end==null?(start?line.StartIndex:line.EndIndex):end.Index);
        }
        internal static JumpTarget[] ModelPoints(Project project,CircuitWire wire){
            const string stale="多线连接已变化，请重新打开后定位。";
            var c=StorableObject.FromStringIdentifier(wire.LocationKey) as Connection;
            ToolUi.Require(c!=null && c.IsValid && !(c is Connection3D) && c.ObjectIdentifier==wire.Id && project.Equals(c.Project) &&
                c.RepresentationType==DT.Circuit && Read(()=>c.Properties.CONNECTION_DESIGNATION)==wire.Number &&
                SamePin(c,wire.A,true) && SamePin(c,wire.B,false),stale);
            var model=c.Connection3D;
            return model==null || !model.IsValid?new JumpTarget[0]:Navigation.ConnectionPoints(model,wire.Code);
        }
        void Add(Connection c,bool deferLocations,ISet<long> spaceConnections) {
            var w=new CircuitWire{Id=c.ObjectIdentifier,Picked=selected.Contains(c.ObjectIdentifier)};
            try {
                // Only electrical navigation can defer a 3D lookup. Templates,
                // 3D selections and preflight need the association to decide
                // which rows are in scope before the window is shown.
                if(deferLocations)w.Template=c.IsTemplate;
                if(deferLocations && !w.Template){
                    try{w.LocationKey=c.ToStringIdentifier();}
                    catch(BaseException){w.LocationKey="";}
                }
                var native=String.IsNullOrEmpty(w.LocationKey)?c.Connection3D:null;
                if(native!=null && native.IsValid){
                    w.ModelId=native.ObjectIdentifier;w.Picked|=selected.Contains(w.ModelId);
                    // Relate ignores confirmed matches in other spaces. Keep
                    // every unresolved connection for the missing-wire check.
                    if(spaceConnections!=null && !spaceConnections.Contains(w.ModelId))return;
                }
                if(!deferLocations)w.Template=c.IsTemplate;
                // Cable core templates without a 3D counterpart have no
                // independent route. Do not count them twice as physical wires.
                if(w.Template && w.ModelId==0 && !w.Picked)return;
                var props=c.Properties;
                w.Number=Read(()=>props.CONNECTION_DESIGNATION);
                w.Source=Read(()=>props.CONNECTION_SOURCE);
                w.Destination=Read(()=>props.CONNECTION_DESTINATION);
                w.A=End(c,true);w.B=End(c,false);
                w.Places=Navigation.ConnectionPoints(c,w.Code);
                if(full && w.ModelId!=0)w.Places=JumpTarget.Unique(w.Places.Concat(Navigation.ConnectionPoints(native,w.Code)));
                // Preflight also needs searchable schematic data for the
                // connections that do not have a 3D counterpart yet.
                var cable=c.CableDefinitionLine;
                w.Cable=cable==null?"":cable.Name??"";
                if(cable!=null)w.Core=Read(()=>props.CONNECTION_WIRENUMBER);
                w.Signal=Read(()=>props.POTENTIAL_SIGNAL);w.Potential=Read(()=>props.POTENTIAL_NAME);
                w.Text=Clean(Read(()=>props.CONNECTION_DESCRIPTION));
                w.Spec=Read(()=>props.CONNECTION_WIRETYPE);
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
        void ReadFreePins(DMObjectsFinder objects,Action<string,int> progress) {
            progress("筛选多线图中尚未核对的元件",56);
            var all=objects.GetFunctions(null,false);
            var remaining=new List<Function>();
            // IsTemplate resolves device data in EPLAN. Never ask that question
            // for known endpoints, unplaced items or other representations.
            for(int i=0;i<all.Length;i++){
                job.Check();
                if(i%256==0)progress("筛选多线图元件  "+(i+1)+" / "+all.Length,56+i*5/all.Length);
                var f=all[i];
                if(!f.IsValid || contacts.ContainsKey(f.ObjectIdentifier) || !f.IsPlaced)continue;
                try{
                    var page=f.Page;
                    if(page!=null && page.PageType==DT.Circuit &&
                        !f.FunctionCategory.ToString().EndsWith("Fluid",StringComparison.Ordinal))remaining.Add(f);
                }catch(BaseException ex){book.Notes.Add("元件 #"+f.ObjectIdentifier+" "+ex.Message);}
            }
            for(int i=0;i<remaining.Count;i++){
                job.Check();
                if(i%8==0 || i+1==remaining.Count)
                    progress("核对未接针脚  "+(i+1)+" / "+remaining.Count+" 个元件",61+i*33/remaining.Count);
                var f=remaining[i];
                try{
                    var pins=f.Pins;
                    if(pins!=null && pins.Length!=0 && !f.IsTemplate)Register(f,pins);
                }catch(BaseException ex){book.Notes.Add("元件 #"+f.ObjectIdentifier+" "+ex.Message);}
            }
        }
        internal CircuitBook Capture(Project project,int start=0,int finish=100,bool deferLocations=false,ISet<long> spaceConnections=null) {
            var objects=new DMObjectsFinder(project);
            int limit=full?100:54;
            Action<string,int> progress=(text,percent)=>job.Report(text,start+(finish-start)*percent/limit);
            job.Check();progress("正在读取多线原理图",2);
            var wires=objects.GetConnections(null).Where(c=>!(c is Connection3D) && c.RepresentationType==DT.Circuit).ToArray();
            for(int i=0;i<wires.Length;i++){
                job.Check();if(i%24==0 || i+1==wires.Length)progress("读取多线连接  "+(i+1)+" / "+wires.Length,4+i*50/wires.Length);
                Add(wires[i],deferLocations && full && !modelSelected,full?null:spaceConnections);
            }
            job.Phase("多线连接");
            if(full){
                ReadFreePins(objects,progress);
                job.Phase("未接针脚");
                progress("核对电位传递  "+book.Pins.Count+" 个连接点",95);
                // Forwarding can be declared on only one side of a through contact.
                foreach(var c in book.Pins.Values){
                    job.Check();
                    foreach(string key in c.Forward){
                        Contact other;
                        if(book.Pins.TryGetValue(key,out other) && !other.Forward.Contains(c.Key))other.Forward.Add(c.Key);
                    }
                }
                progress("汇总接线与针脚状态",98);
                book.Complete();
                job.Phase("电位与状态");
                progress("已核对 "+book.Pins.Count+" 个连接点",100);
            }
            job.Check();return book;
        }
    }
}
