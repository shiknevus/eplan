using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.HEServices;
using ZBPlugins.Electrical;
using ZBPlugins.Wiring;
using RoutingType=Eplan.EplApi.DataModel.E3D.Connection3D.Enums.RoutingType;

namespace ZBPlugins {
    // Native objects live on the P8 command thread. The preview, filtering
    // and geometric checks only receive detached millimetre snapshots.
    internal sealed class WireNative {
        readonly Project project;
        readonly InstallationSpace space;
        readonly StorableObject[] selection;
        readonly HashSet<long> components=new HashSet<long>(),functions=new HashSet<long>(),ids=new HashSet<long>();
        readonly HashSet<long> drawings=new HashSet<long>();
        readonly bool scoped;
        internal WireNative(Project p,InstallationSpace s,StorableObject[] picked,long[] restrict=null) {
            ToolUi.Require(p!=null && p.IsValid && s!=null && s.IsValid && p.Equals(s.Project),"请先选择当前工程的布局空间。");
            project=p;space=s;selection=picked??new StorableObject[0];
            if(restrict!=null){
                scoped=true;ids.UnionWith(restrict);return;
            }
            foreach(var obj in selection) {
                ToolUi.Require(obj!=null && obj.IsValid && (p.Equals(obj) || p.Equals(obj.Project)),"所选对象不属于当前工程，请重新选择。");
                if(obj is Project || obj is InstallationSpace)continue;
                scoped=true;
                var group=obj as Group3D;
                var part=Mounting.RailNative.AsPart(obj);
                if(group!=null)foreach(var child in group.SubPlacement3Ds)Watch(child);
                else if(part!=null)Watch(part);
                else if(obj is Connection3D)ids.Add(obj.ObjectIdentifier);
                else if(obj is Connection)drawings.Add(obj.ObjectIdentifier);
                else if(obj is ConnectionDefinitionPoint){
                    foreach(var c in ((ConnectionDefinitionPoint)obj).Connections)drawings.Add(c.ObjectIdentifier);
                }else if(obj is Function)functions.Add(obj.ObjectIdentifier);
                else throw new InvalidOperationException("请选择连接、连接定义点、原理图设备、三维设备、导轨、线槽或路径。清空选择后可查看整个布局空间。");
            }
        }
        void Watch(Placement3D part){
            ToolUi.Require(part!=null && part.IsValid && space.Equals(part.InstallationSpace),"请仅选择同一布局空间中的对象。");
            while(part is Component && part.Parent is Component && DuctlessRoutes.IsMacroSolid((Component)part,(Component)part.Parent))
                part=part.Parent;
            components.Add(part.ObjectIdentifier);
            foreach(var child in ToolUi.Children(part))components.Add(child.ObjectIdentifier);
        }
        static string S(Func<object> read){return ToolUi.Value(read).Trim();}
        static XYZ World(PointD3D p){return new XYZ(p.X,p.Y,p.Z);}
        static double Area(string value) {
            double n;
            return Double.TryParse((value??"").Replace("mm²","").Replace("mm2","").Replace(',','.').Trim(),
                NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n) && n>0?n:0;
        }
        static WireNode ReadNode(Placement3D element){
            var segment=element as RoutingSegment;
            var parent=element;
            while(parent!=null && !(parent is Duct) && !(parent is InstallationSpace))parent=parent.Parent;
            var duct=parent as Duct;
            var part=element as Function3D;
            var node=new WireNode{Id=element.ObjectIdentifier,Name=duct!=null?duct.Name:part==null?"":part.Name,
                Parent=duct==null?0:duct.ObjectIdentifier,Duct=duct!=null,Curved=element is RoutingSpline};
            if(node.Name==null || node.Name.EndsWith("+"))node.Name="";
            node.Target=Navigation.Point(duct??element,duct==null?"路径":"线槽",node.Label);
            node.Filter=S(()=>element.Properties.FUNCTION3D_ROUTING_CONNECTIONFILTER);
            if(node.Filter=="" && duct!=null)node.Filter=S(()=>duct.Properties.FUNCTION3D_ROUTING_CONNECTIONFILTER);
            if(duct!=null){
                // Slot and finger widths belong to the duct article. The
                // visible envelope alone contains no reliable slot pitch.
                try{
                    var parts=duct.ArticleReferences.Select(a=>a.Article).Where(a=>a!=null && a.IsValid)
                        .Select(a=>new{Slot=WireGeometry.Millimetres(S(()=>a.Properties.ARTICLE_SLOT_GAP)),
                            Finger=WireGeometry.Millimetres(S(()=>a.Properties.ARTICLE_TAB_WIDTH))})
                        .Where(q=>q.Slot>0).Distinct().ToArray();
                    if(parts.Length==1){node.Slot=parts[0].Slot;node.Finger=parts[0].Finger;}
                }catch(BaseException){/* Unavailable article is shown as unknown. */}
            }
            if(segment!=null){
                node.A=DuctlessRoutes.Absolute(segment,true);node.B=DuctlessRoutes.Absolute(segment,false);
                node.Manual=duct==null && S(()=>segment.Properties.FUNCTION3D_ROUTING_SEGMENT_CREATED_AUTOMATICALLY.ToBool())!="True";
                node.Area=Area(S(()=>segment.Properties.FUNCTION3D_ROUTING_SEGMENT_CROSSSECTION));
                var fill=segment.FillingDegree;
                if(!Double.IsNaN(fill) && !Double.IsInfinity(fill) && fill>=0)node.Fill=fill;
            }
            return node;
        }
        static string PinKey(Function3D part,ConnectionPointPosition pos,Dictionary<string,Port> pins,out Port port,out string label) {
            port=null;
            label=part==null?"无设备":part.Name;
            if(part==null || pos==null){label+=" / 缺连接点";return "";}
            string key=part.ObjectIdentifier+"/"+pos.Index;
            pins.TryGetValue(key,out port);
            label=port==null?label+" / "+S(()=>pos.DeviceTag)+":"+pos.Name:port.Label;
            return key+"|"+pos.Name+"|"+S(()=>pos.DeviceTag)+"|"+(port==null?"":port.Point+"|"+port.Original);
        }
        static void Values(Connection c,WireRun w){
            var q=c.Properties;
            w.Number=S(()=>q.CONNECTION_DESIGNATION);
            w.Length=S(()=>q.CONNECTION_WIRELENGTH_FULL);
            w.Spec=S(()=>q.CONNECTION_WIRETYPE);w.Color=S(()=>q.CONNECTION_WIRENUMBER);
            w.Size=S(()=>q.CONNECTION_WIRECROSSSECTION_WITH_UNIT);
            w.Potential=S(()=>q.POTENTIAL_NAME);w.Signal=S(()=>q.POTENTIAL_SIGNAL);
            w.Note=S(()=>q.CONNECTION_DESCRIPTION);
            w.Preset=S(()=>q.CONNECTION_WIRING_PATH_PRESETTING);
            if(c.IsReadOnly || c.WriteProtected || S(()=>q.CONNECTION_PROTECTED_ROUTING.ToBool())=="True")
                w.Locked="只读或已保护布线";
            var cable=c.CableDefinitionLine;
            w.Cable=cable==null?"":cable.Name??"";
            var material=c.ArticleReferences??new ArticleReference[0];
            w.Material=String.Join(", ",material.Select(a=>a.PartNr+"/"+a.VariantNr));
            // Never treat the conductor area or the diameter of a core as
            // the OD of a cable. Use the sheath part for common-cable checks.
            if(cable!=null)material=cable.ArticleReferences??new ArticleReference[0];
            var articles=material.Select(a=>a.Article).Where(a=>a!=null && a.IsValid).ToArray();
            var diameters=articles.Select(a=>WireGeometry.Millimetres(S(()=>a.Properties.ARTICLE_OUTERDIAMETER))).Where(x=>x>0).Distinct().ToArray();
            var radii=articles.Select(a=>WireGeometry.Millimetres(S(()=>a.Properties.ARTICLE_BENDINGRADIUS))).Where(x=>x>0).Distinct().ToArray();
            if(diameters.Length==1){w.Diameter=diameters[0];w.GaugeOrigin=cable==null?"部件外径":"护套部件";}
            if(radii.Length==1){w.Radius=radii[0];w.RadiusOrigin=cable==null?"部件半径":"护套部件";}
            w.Group=WireGeometry.Guess(w.Potential+" "+w.Signal+" "+w.Spec+" "+w.Note);
            if(w.Group=="")w.Group=WireGeometry.Guess(w.Potential);
        }
        WireRun ReadWire(Connection3D c,WireBook book,Dictionary<string,Port> pins,bool strict) {
            var w=new WireRun{Id=c.ObjectIdentifier};
            try {
                Values(c,w);
                var a=c.StartObject;var b=c.EndObject;
                w.Source=a==null?0:a.ObjectIdentifier;w.Destination=b==null?0:b.ObjectIdentifier;
                w.AKey=PinKey(a,c.StartConnectionPointPosition,pins,out w.A,out w.Start);
                w.BKey=PinKey(b,c.EndConnectionPointPosition,pins,out w.B,out w.End);
                w.Routed=c.IsRouted;w.Routing=c.RoutingType.ToString();
                w.Places.AddRange(Navigation.ConnectionPoints(c,w.Code));
                if(w.Routed){
                    w.Points=(c.RoutePoints??new PointD3D[0]).Select(World).ToArray();
                    var route=c.RouteNodes??new Placement3D[0];
                    w.RouteIds=route.Select(n=>n==null?0:n.ObjectIdentifier).ToArray();
                    foreach(var el in route.Where(x=>x!=null)){
                        WireNode node;
                        if(!book.Nodes.TryGetValue(el.ObjectIdentifier,out node))
                            book.Nodes.Add(el.ObjectIdentifier,node=ReadNode(el));
                        if(w.Nodes.LastOrDefault()!=node)w.Nodes.Add(node);
                    }
                    if(w.Nodes.Any(n=>n.Duct)){
                        try{
                            var refs=c.RoutePointsAndNode;
                            if(refs!=null && refs.Length>0){
                                foreach(int k in new[]{0,refs.Length-1}){
                                    var el=refs[k].Value;WireNode node;
                                    if(el!=null && book.Nodes.TryGetValue(el.ObjectIdentifier,out node) && node.Duct)
                                        WireGeometry.AddSlot(w,node,World(refs[k].Key),w.Slots.Count==0 && k==0);
                                }
                            }
                        }catch(BaseException){/* No actual entry/exit available. */}
                    }
                }
                w.Complete=true;
            }catch(Exception ex){
                if(strict || !(ex is BaseException || ex is InvalidOperationException || ex is ArgumentException))throw;
                w.Locked="连接数据不完整";
                w.Flag(WireMode.Check,"连接读取异常",ex.Message,true);
            }
            if(w.A!=null && w.B!=null && w.A!=w.B){
                w.Link=new RouteLink{Key=w.Id.ToString(),From=w.A,To=w.B,Number=w.Code,Routed=w.Routed,Trace=w.Points};
                book.Scene.Links.Add(w.Link);
            }
            w.Selected=!scoped || ids.Contains(w.Id) || components.Contains(w.Source) || components.Contains(w.Destination) ||
                w.Nodes.Any(n=>components.Contains(n.Id) || components.Contains(n.Parent));
            return w;
        }
        // Geometry can be used for searching and rotating as soon as the
        // installation space has been read. A drawing selection must wait
        // for the exact 2D to 3D mapping before displaying any rows.
        internal WireBook Begin(JobStatus job,out Func<WireBook> finish) {
            finish=null;
            if(drawings.Count!=0 || functions.Count!=0)return Capture(job);
            var data=Geometry(job,false,25);
            if(!data.Visible.Any())return Complete(data,job,true,null,25);
            var preview=data.Preview();
            finish=()=>Complete(data,job,true,null,0);
            job.Check();job.Report("准备三维预览",100);
            return preview;
        }
        internal WireBook Capture(JobStatus job,bool schematic=true,bool strict=false,WireBook last=null) {
            int until=schematic?25:87;
            return Complete(Geometry(job,strict,until),job,schematic,last,until);
        }
        WireBook Geometry(JobStatus job,bool strict,int until) {
            ToolUi.Require(space.IsValid && project.IsValid && project.Equals(space.Project),"布局空间已变化，请重新打开。");
            var book=new WireBook{Project=project.ProjectName,Path=project.ProjectLinkFilePath,Space=space.VisibleName,
                SpaceId=space.ObjectIdentifier,ReadOnly=project.IsReadOnly||space.IsReadOnly,Scoped=scoped,
                Scope=scoped?"当前选区":"整个布局空间"};
            book.SelectedNodes.UnionWith(components);
            job.Check();job.Report("读取三维设备和接线口",1);
            var scope=new DuctlessRoutes(project,space,new StorableObject[0]);
            book.Scene=scope.Scan(job,book.Notes);
            var pins=book.Scene.Ports.ToDictionary(x=>x.Key);
            var signature=new StringBuilder();
            foreach(var part in book.Scene.Parts.OrderBy(p=>p.Key))
                signature.Append(part.Key).Append('=').Append(part.Value.World.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(part.Value.Solid.Lo).Append(':').Append(part.Value.Solid.Hi).Append('|');
            foreach(var el in ToolUi.Children(space).OfType<RoutingSegment>()){
                job.Check();
                try{
                    var node=ReadNode(el);book.Nodes.Add(node.Id,node);
                }catch(BaseException e){if(strict)throw;book.Notes.Add("路径 #"+el.ObjectIdentifier+"  "+e.Message);}
            }
            foreach(var n in book.Nodes.Values.OrderBy(x=>x.Id))
                signature.Append(n.Id).Append(':').Append(n.A).Append(':').Append(n.B).Append(':').Append(n.Filter).Append('|');
            book.NetworkStamp=signature.ToString();
            var wires=space.Connection3Ds;
            for(int i=0;i<wires.Length;i++){
                job.Check();
                if(i%20==0)job.Report("读取三维走向  "+(i+1)+" / "+wires.Length,until/2+i*(until/2)/wires.Length);
                book.Rows.Add(ReadWire(wires[i],book,pins,strict));
            }
            job.Phase("三维设备与走向");
            return book;
        }
        WireBook Complete(WireBook book,JobStatus job,bool schematic,WireBook last,int start) {
            job.Check();
            if(schematic){
                ToolUi.Require(space.IsValid && project.IsValid && project.Equals(space.Project) &&
                    space.ObjectIdentifier==book.SpaceId,"布局空间已变化，请重新打开。");
                var spaceConnections=new HashSet<long>(book.Rows.Select(w=>w.Id));
                var diagram=new CircuitNative(project,selection,job,false).Capture(project,start,88,spaceConnections:spaceConnections);
                job.Check();job.Report("匹配原理图和三维连接",89);
                Relate(book,diagram);
                foreach(var item in book.Rows.SelectMany(w=>w.Findings))item.Schematic=true;
            }
            job.Report("检查端点和通道",90);
            WirePreflight.Run(book);
            if(last!=null)book.KeepParameters(last);
            if(schematic)book.Analyse(job.Check);
            job.Phase("端点与通道检查");
            job.Check();return book;
        }
        bool Selected(CircuitWire wire) {
            return drawings.Contains(wire.Id) || (wire.A!=null && functions.Contains(wire.A.Function)) ||
                (wire.B!=null && functions.Contains(wire.B.Function));
        }
        internal WireBook Reroute(WireBook reviewed,long[] chosen,JobStatus job){
            ToolUi.Writable(project);
            ToolUi.Require(space.IsValid && !space.IsReadOnly && project.Equals(space.Project),"布局空间已变更或为只读。");
            // An exclusive project also reports its own layout spaces as locked.
            ToolUi.Require(!space.IsLocked || project.IsLocked,"布局空间已锁定。请结束对该空间的编辑，再重新核对。");
            WireBook result=null;
            ToolUi.Commit(project,"局部重布线",()=>{
                job.Check();
                var baseline=Capture(job,false,true);
                var plan=WireGuard.Verify(reviewed,baseline,chosen);
                var requested=new HashSet<long>(chosen);
                job.Report("按原有布线方式重布已勾选连接",40);
                using(var service=new ConnectionService3D()){
                    foreach(var batch in plan.GroupBy(w=>w.Routing)){
                        job.Check();
                        var live=space.Connection3Ds.ToDictionary(c=>c.ObjectIdentifier);
                        var wires=batch.Select(w=>live[w.Id]).ToList();
                        var type=batch.Key=="RoutingWithNetwork"?RoutingType.RoutingWithNetwork:RoutingType.RoutingWithoutNetwork;
                        ToolUi.Require(wires.All(c=>c.IsValid && !c.IsReadOnly && !c.WriteProtected && c.RoutingType==type),
                            "连接已失效、类型已变更或受保护。");
                        new NativeProgress("局部重布线",job,v=>job.Report("原生布线  "+wires.Count+" 条",40+v/3))
                            .Run(()=>service.RouteConnections(wires,type));
                    }
                }
                job.Check();job.Report("核对端点、原生轨迹、线长和未勾选连接",78);
                result=Capture(job,false,true);
                WireGuard.CheckResult(baseline.Rows.Where(w=>w.Id>0).ToArray(),result.Rows.Where(w=>w.Id>0).ToArray(),requested);
                // Preserve the user's exact review scope, even if after rerouting
                // a selected wire no longer passes through the original duct.
                var byId=reviewed.Rows.Where(w=>w.Id>0).ToDictionary(w=>w.Id);
                foreach(var w in result.Rows.Where(w=>w.Id>0)){
                    WireRun old;
                    if(!byId.TryGetValue(w.Id,out old)){w.Selected=false;continue;}
                    w.Selected=old.Selected;w.Circuit=old.Circuit;
                    w.Findings.AddRange(old.Findings.Where(f=>f.Schematic));
                    w.Places.AddRange(old.Places.Where(t=>t!=null && w.Places.All(x=>x==null || x.Key!=t.Key)).ToArray());
                    if(requested.Contains(w.Id))result.Before.Add(w.Id,old);
                }
                result.Rows.AddRange(reviewed.Rows.Where(x=>x.Id==0 && x.Circuit!=null));
                result.Scope=reviewed.Scope;
                result.KeepParameters(reviewed);
                result.Notes.AddRange(reviewed.Notes.Except(result.Notes));
                result.Analyse(job.Check);
                job.Report("准备提交重布结果",99);job.Check();
            });
            Module.Log("局部重布线 "+reviewed.Space+" 已提交 "+String.Join(",",chosen));
            return result;
        }
        void Relate(WireBook book,CircuitBook diagram){
            var lookup=diagram.Wires.Where(x=>x.ModelId>0).ToLookup(x=>x.ModelId);
            foreach(var w in book.Rows) {
                var match=lookup[w.Id].ToArray();
                if(match.Length==0){w.Flag(WireMode.Check,"未关联多线连接","请复核原理图或独立三维接线",true);continue;}
                w.Selected|=match.Any(Selected);
                foreach(var c in match)w.Places.AddRange(c.Places);
                if(match.Length>1)w.Flag(WireMode.Check,"多线关联不唯一","请核对多种表达和线芯",true);
                else {
                    w.Circuit=match[0];
                    WirePreflight.DrawingPin(w,w.A,w.Circuit.A,true);WirePreflight.DrawingPin(w,w.B,w.Circuit.B,false);
                    if(w.Circuit.Number!=w.Number && w.Circuit.Number!="")
                        w.Flag(WireMode.Check,"线号不一致","多线 "+w.Circuit.Number+"，三维 "+w.Code);
                }
            }
            var modelNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var related=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var f in ToolUi.Children(space).OfType<Function3D>()){
                string name=f.Name;
                if(!String.IsNullOrEmpty(name))modelNames.Add(name);
                if(components.Contains(f.ObjectIdentifier))related.Add(name);
            }
            bool single=project.InstallationSpaces.Length==1;
            string zone=space.Name??"";
            Func<Contact,bool> here=pin=>pin!=null && (WirePreflight.Installed(modelNames,pin) ||
                (zone!="" && zone.Contains("+") && pin.Device.IndexOf(zone+"-",StringComparison.OrdinalIgnoreCase)>=0));
            foreach(var c in diagram.Wires.Where(x=>x.ModelId==0)){
                bool picked=Selected(c) || WirePreflight.Installed(related,c.A) || WirePreflight.Installed(related,c.B);
                if(scoped && !picked || !single && !picked && !here(c.A) && !here(c.B))continue;
                var w=new WireRun{Circuit=c,Number=c.Number,Selected=true,Cable=c.Cable,Signal=c.Signal,Potential=c.Potential,
                    Spec=c.Spec,Color=c.Core,Note=c.Text,Start=c.A==null?c.Source:c.A.Label,End=c.B==null?c.Destination:c.B.Label};
                w.Places.AddRange(c.Places);
                string cause=c.A==null || c.B==null?"原理图端点不完整":
                    !WirePreflight.Installed(modelNames,c.A) && !WirePreflight.Installed(modelNames,c.B)?"两端未匹配本空间安装件":
                    !WirePreflight.Installed(modelNames,c.A)?"源端未匹配本空间安装件":
                    !WirePreflight.Installed(modelNames,c.B)?"目标未匹配本空间安装件":"尚未生成关联三维连接";
                w.Flag(WireMode.Check,cause,c.Issue==""?"请先确认是否属于柜间、外接或免布线连接，再核对安装和连接点":c.Issue,true);
                book.Rows.Add(w);
            }
            if(diagram.Notes.Count>0)book.Notes.Add("原理图读取受限 "+diagram.Notes.Count+" 项，首项 "+diagram.Notes[0]);
        }
    }
}
