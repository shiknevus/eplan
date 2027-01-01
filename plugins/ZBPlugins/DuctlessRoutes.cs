using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Media.Media3D;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.HEServices;
using ZBPlugins.Wiring;
using ZBPlugins.Mounting;

namespace ZBPlugins {
    internal sealed class DuctlessRoutes {
        internal const string Id="ZBDuctlessRoutes",Title="无槽布线路径";
        internal readonly InstallationSpace Space;
        readonly HashSet<long> roots=new HashSet<long>();
        readonly HashSet<string> endpoints=new HashSet<string>();
        readonly List<Connection3D> wires=new List<Connection3D>();
        readonly Project project;
        JobStatus job=new JobStatus();
        internal bool Scoped {get{return roots.Count!=0 || endpoints.Count!=0;}}
        internal string Caption {get{return Space.VisibleName+"  ["+Space.ObjectIdentifier+"]";}}
        static string Key(long id,int index){return id+"/"+index;}
        static string[] WirePins(Connection3D wire) {
            ToolUi.Require(wire.IsValid,"选中的三维连接已失效，请重新选择。");
            var a=wire.StartObject as Placement3D;
            var b=wire.EndObject as Placement3D;
            var start=wire.StartConnectionPointPosition;
            var end=wire.EndConnectionPointPosition;
            ToolUi.Require(a!=null && b!=null && start!=null && end!=null,"所选三维连接缺少已放置的连接点。");
            return new[]{Key(a.ObjectIdentifier,start.Index),Key(b.ObjectIdentifier,end.Index)};
        }

        internal DuctlessRoutes(Project project,InstallationSpace active,StorableObject[] picked) {
            this.project=project;
            var spaces=new List<InstallationSpace>();
            foreach(var obj in picked) {
                if(obj is Project && obj.Equals(project))continue;
                ToolUi.Require(obj!=null && obj.IsValid && project.Equals(obj.Project),"请仅选择当前工程的三维对象。");
                var wire=obj as Connection3D;
                if(wire==null && obj is Connection)wire=((Connection)obj).Connection3D;
                if(wire!=null) {
                    wires.Add(wire);
                    endpoints.UnionWith(WirePins(wire));
                    spaces.Add(((Placement3D)wire.StartObject).InstallationSpace);
                    spaces.Add(((Placement3D)wire.EndObject).InstallationSpace);
                    continue;
                }
                var item=obj is ViewPart?((ViewPart)obj).Source:obj as Placement3D;
                ToolUi.Require(item!=null && item.IsValid && item.Project.Equals(project),
                    "请选择同一布局空间内的设备、导轨、视图部件、直线路径或三维连接。清空选择可手动选点。");
                var space=item as InstallationSpace;
                spaces.Add(space??item.InstallationSpace);
                if(space!=null)continue;
                // A picked solid in a multi-body macro often carries no pins.
                // Only climb within that component, never onto a rail or panel.
                while(item is Component && item.Parent is Component &&
                    IsMacroSolid((Component)item,(Component)item.Parent))item=item.Parent;
                roots.Add(item.ObjectIdentifier);
            }
            if(spaces.Count==0) {
                ToolUi.Require(active!=null && active.IsValid && project.Equals(active.Project),"请先打开目标布局空间。");
                spaces.Add(active);
            }
            Space=spaces[0];
            ToolUi.Require(Space!=null && Space.IsValid && project.Equals(Space.Project) && spaces.All(s=>Space.Equals(s)),
                "一次只能在同一个布局空间内生成路径。");
        }
        static bool Named(Function3D f) {
            string name=f.Name??"";
            int dash=name.LastIndexOf('-');
            return dash>=0?name.Substring(dash+1).Any(Char.IsLetterOrDigit):
                name.IndexOfAny(new[]{'=','+'})<0 && name.Any(Char.IsLetterOrDigit);
        }
        internal static bool IsMacroSolid(Component part,Component parent) {
            var refs=part.ArticleReferences;
            if((refs!=null && refs.Length!=0) || (part.ConnectionPointPositions??new ConnectionPointPosition[0]).Length!=0)
                return false;
            // Sub-solids may inherit the parent's DT, have an empty DT, or
            // be numbered by the CAD importer. Keep distinct named devices.
            string name=part.Name??"";
            return !Named(part) || name==parent.Name ||
                (Named(parent) && name.Substring(name.LastIndexOf('-')+1).All(Char.IsDigit));
        }
        static int Direction(Vector3D v) {
            if(v.Length<0.00001)return 0;
            v.Normalize();
            if(Math.Abs(v.X)>.99)return Math.Sign(v.X);
            if(Math.Abs(v.Y)>.99)return 2*Math.Sign(v.Y);
            if(Math.Abs(v.Z)>.99)return 3*Math.Sign(v.Z);
            return 0;
        }
        static Point3D Point(PointD3D p){return new Point3D(p.X,p.Y,p.Z);}
        static XYZ World(Point3D p){return new XYZ(p.X,p.Y,p.Z);}
        static PointD3D Vertex(XYZ p){return new PointD3D(p.X,p.Y,p.Z);}
        internal static XYZ Absolute(RoutingSegment segment,bool start) {
            // Segment vertices are relative to their parent, not to the
            // segment's own transform (which also contains the start offset).
            var pt=Point(start?segment.StartVertex:segment.EndVertex);
            var parent=segment.Parent;
            return World(parent is InstallationSpace?pt:parent.AbsoluteTransformation.Transform(pt));
        }
        static void ReadSegment(RouteScene scene,RoutingSegment segment,bool include) {
            if(segment is RoutingSpline)return;
            XYZ a=Absolute(segment,true),b=Absolute(segment,false);
            int axes=(a.X!=b.X?1:0)+(a.Y!=b.Y?1:0)+(a.Z!=b.Z?1:0);
            if(axes==1)scene.Existing.Add(new Run3D(a,b,true));
            if(!include || axes==0)return;
            long id=segment.ObjectIdentifier;
            scene.Ports.Add(new Port{Key="S"+id+"/0",Name="路径 "+id,Pin="起点",Point=a});
            scene.Ports.Add(new Port{Key="S"+id+"/1",Name="路径 "+id,Pin="终点",Point=b});
        }
        static int RoutingPreference(ConnectionPointPosition pin,Matrix3D matrix) {
            var v=new Vector3D();
            switch(pin.RoutingDirection) {
                case RoutingDirections.MoveUp:v.Y=1;break;
                case RoutingDirections.MoveDown:v.Y=-1;break;
                case RoutingDirections.ToTheLeft:v.X=-1;break;
                case RoutingDirections.ToTheRight:v.X=1;break;
            }
            return Direction(matrix.Transform(v));
        }
        // A single function may be a set of physically separate contacts.
        // Split only where no face spans the gap. Never infer a hole from
        // incomplete meshes, nor turn every surface into its own obstacle.
        static IEnumerable<Body> Shells(Component item,Body bounds) {
            var mesh=item.Mesh;
            if(mesh==null || mesh.FaceCount<2 || mesh.FaceCount>8000)return new[]{bounds};
            var pieces=new List<Body>();
            var matrix=item.AbsoluteTransformation;
            var full=Rect3D.Empty;
            uint count=mesh.FaceCount;
            for(uint i=0;i<count;i++) {
                var rect=Rect3D.Empty;
                foreach(var pt in mesh.get_FacePoints(i))rect.Union(matrix.Transform(Point(pt)));
                if(rect.IsEmpty)continue;
                full.Union(rect);
                pieces.Add(new Body(bounds.Id,bounds.Label,World(rect.Location),
                    new XYZ(rect.X+rect.SizeX,rect.Y+rect.SizeY,rect.Z+rect.SizeZ)));
            }
            if(full.IsEmpty || World(full.Location).Distance(bounds.Lo)>.01 ||
                new XYZ(full.X+full.SizeX,full.Y+full.SizeY,full.Z+full.SizeZ).Distance(bounds.Hi)>.01)return new[]{bounds};
            var split=Separate(pieces).ToArray();
            if(split.Length<=1 || split.Length>64 ||
               split.Any(b=>b.Lo.X>=b.Hi.X || b.Lo.Y>=b.Hi.Y || b.Lo.Z>=b.Hi.Z))return new[]{bounds};
            return split;
        }
        static IEnumerable<Body> Separate(List<Body> faces) {
            var sets=new List<List<Body>>{faces};
            for(int k=0;k<3;k++) {
                var next=new List<List<Body>>();
                foreach(var set in sets) {
                    List<Body> group=null;double edge=Double.NegativeInfinity;
                    foreach(var piece in set.OrderBy(b=>b.Lo[k])) {
                        if(piece.Lo[k]>edge+.05){group=new List<Body>();next.Add(group);}
                        group.Add(piece);edge=Math.Max(edge,piece.Hi[k]);
                    }
                }
                sets=next;
            }
            foreach(var set in sets) {
                var b=set[0];
                foreach(var piece in set.Skip(1))b.Include(piece.Lo,piece.Hi);
                yield return b;
            }
        }
        Body ReadPart(RouteScene scene,Function3D part,bool include,Body assembly) {
            long id=part.ObjectIdentifier;
            var bounds=part.GetBoundingBox(false);
            if(bounds.IsEmpty || bounds.SizeX<=0 || bounds.SizeY<=0 || bounds.SizeZ<=0)return null;
            XYZ min=World(bounds.Location),max=new XYZ(bounds.X+bounds.SizeX,bounds.Y+bounds.SizeY,bounds.Z+bounds.SizeZ);
            if(assembly!=null) {
                scene.Parts[id]=new ModelPart{Owner=assembly.Id,World=part.AbsoluteTransformation,
                    Solid=new Body(assembly.Id,assembly.Label,min,max)};
                assembly.Include(min,max);
                return assembly;
            }
            string name=Named(part)?part.Name:(part is Component?"部件":part is MountingRail?"安装导轨":
                part is Duct?"线槽":part is MountingPanel?"安装板":part.GetType().Name)+" "+id;
            var box=new Body(id,name,min,max);
            scene.Parts[id]=new ModelPart{Owner=id,World=part.AbsoluteTransformation,Solid=new Body(id,name,min,max)};
            scene.Bodies.Add(box);
            var pins=part.ConnectionPointPositions??new ConnectionPointPosition[0];
            Body[] pieces=null;
            if(pins.Length>1 && part is Component && part.Children.Length==0) {
                try {pieces=Shells((Component)part,box).ToArray();}
                catch(BaseException){pieces=null;}
                if(pieces!=null && pieces.Length>1) {
                    scene.Bodies.Remove(box);scene.Bodies.AddRange(pieces);
                }
            }
            if(pins.Length==0 && (!include || (!(part is Component) && !(part is MountingRail) && !roots.Contains(id))))return box;
            var matrix=part.AbsoluteTransformationOfMacro;
            int normal=Math.Abs(Direction(matrix.Transform(new Vector3D(0,0,1))))-1;
            if(pins.Length==0) {
                // Optional, explicit face reference for unpinned equipment.
                // Never present a made-up electrical connector to EPLAN.
                scene.Ports.Add(new Port{Key="F"+id,Name=name,Pin="外框",Owner=box,Normal=normal});
                return box;
            }
            // Pins are measured from the minimum corner in the macro's
            // original frame. The CAD insertion point can be anywhere.
            var inv=matrix;inv.Invert();
            var lo=inv.Transform(Point(part.Corners.LowerLeftBackAbsolute));
            var hi=inv.Transform(Point(part.Corners.UpperRightFrontAbsolute));
            var origin=new Point3D(Math.Min(lo.X,hi.X),Math.Min(lo.Y,hi.Y),Math.Min(lo.Z,hi.Z));
            foreach(var pin in pins) {
                string key=Key(id,pin.Index);
                var world=matrix.Transform(origin+new Vector3D(pin.XPosition,pin.YPosition,pin.ZPosition));
                var d=pin.DirectionOfConnectionPoint;
                var vec=matrix.Transform(new Vector3D(d.X,d.Y,d.Z));
                var axis=new Direction3(vec.X,vec.Y,vec.Z);
                var pos=World(world);
                var owner=pieces!=null && pieces.Length>1?pieces.OrderBy(b=>b.Distance(pos)).First():box;
                scene.Ports.Add(new Port{Key=key,Name=name,Owner=owner,Point=pos,Normal=normal,
                    Partner=!include && !endpoints.Contains(key),Direction=axis.Axis,Vector=axis,
                    Connector=ToolUi.Value(()=>pin.DeviceTag).Trim(),
                    Preferred=RoutingPreference(pin,matrix),Pin=String.IsNullOrEmpty(pin.Name)?"#"+(pin.Index+1):pin.Name});
            }
            return box;
        }
        void Walk(RouteScene scene,Placement3D parent,bool include,HashSet<long> found,Body parentBody=null,List<string> skipped=null) {
            foreach(var item in parent.Children) {
                job.Check();
                bool selected=roots.Contains(item.ObjectIdentifier);
                if(selected)found.Add(item.ObjectIdentifier);
                bool take=selected || include;
                var segment=item as RoutingSegment;
                var part=item as Function3D;
                Body body=null;
                try{
                    if(segment!=null)ReadSegment(scene,segment,take);
                    else if(part!=null && !(part is Cabinet) && !(part is Area) && !(part is RoutingHose)) {
                        bool solid=parentBody!=null && parent is Component && item is Component &&
                            IsMacroSolid((Component)item,(Component)parent);
                        body=ReadPart(scene,part,take,solid?parentBody:null);
                    }
                }catch(Exception e){
                    if(skipped==null || !(e is BaseException || e is ArgumentException || e is InvalidOperationException))throw;
                    skipped.Add("三维对象 #"+item.ObjectIdentifier+" 未完整读取。"+e.Message);
                }
                Walk(scene,item,take,found,body,skipped);
            }
        }
        static void SplitHousings(RouteScene scene) {
            // Some STEP enclosures are imported as one ordinary Component.
            // Retain the walls, rails and door solids as separate obstacles
            // instead of blocking the entire space inside the enclosure.
            var devices=new HashSet<long>(scene.Ports.Where(p=>p.Owner!=null && !p.Key.StartsWith("F",StringComparison.Ordinal))
                .Select(p=>p.Owner.Id));
            var frames=scene.Bodies.Where(b=>!devices.Contains(b.Id)).ToDictionary(b=>b.Id);
            var interior=scene.Bodies.Where(b=>devices.Contains(b.Id)).ToArray();
            foreach(var group in scene.Parts.Values.GroupBy(o=>o.Owner)) {
                Body frame;
                if(!frames.TryGetValue(group.Key,out frame) || group.Count()<2)continue;
                if(interior.Length>0 && interior.Count(b=>frame.Distance(b.Lo)==0 && frame.Distance(b.Hi)==0)*2>=interior.Length)
                    scene.Enclosures.Add(group.Key);
                scene.Bodies.Remove(frame);
                scene.Bodies.AddRange(group.Select(o=>o.Solid));
            }
        }
        RouteModel Model(RouteScene scene,Action<string,int> progress) {
            ToolUi.Require(Space.IsValid && project.Equals(Space.Project),"布局空间已变化，请重新打开预览。");
            string path=Path.Combine(Path.GetTempPath(),"ZB-Route-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try {
                using(var export=new Export3D())
                    new NativeProgress("正在导出原模型",job,p=>progress("正在导出原模型",p*80/100))
                        .Run(()=>export.InstallationSpacesToVrml(new[]{Space},path));
                return ModelReader.Load(path,scene.Parts,p=>{job.Check();progress("正在读取模型几何",80+p*15/100);});
            } finally {
                // Delete only files from this single-space, private export.
                try {
                    foreach(string file in Directory.GetFiles(path))
                        if(new[]{".wrl",".wri"}.Contains(Path.GetExtension(file),StringComparer.OrdinalIgnoreCase))
                            File.Delete(file);
                    Directory.Delete(path);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        void ReadLinks(RouteScene scene) {
            var pins=scene.Ports.ToDictionary(p=>p.Key);
            var requested=new HashSet<long>(wires.Select(w=>w.ObjectIdentifier));
            var related=new HashSet<Port>();
            foreach(var wire in Space.Connection3Ds) {
                job.Check();
                if(!wire.IsValid)continue;
                bool picked=requested.Contains(wire.ObjectIdentifier);
                if(requested.Count!=0 && roots.Count==0 && !picked)continue;
                try {
                    var a=wire.StartObject;var b=wire.EndObject;
                    var start=wire.StartConnectionPointPosition;var end=wire.EndConnectionPointPosition;
                    Port from,to;
                    if(a==null || b==null || start==null || end==null ||
                        !pins.TryGetValue(Key(a.ObjectIdentifier,start.Index),out from) ||
                        !pins.TryGetValue(Key(b.ObjectIdentifier,end.Index),out to) || from==to)continue;
                    if(from.Partner && to.Partner)continue;
                    var name=ToolUi.Value(()=>wire.Properties.CONNECTION_DESIGNATION);
                    var link=new RouteLink{Key=wire.ObjectIdentifier.ToString(),From=from,To=to,Picked=picked,
                        Number=String.IsNullOrWhiteSpace(name)?"#"+wire.ObjectIdentifier:name,Routed=wire.IsRouted};
                    if(link.Routed)link.Trace=(wire.RoutePoints??new PointD3D[0]).Select(pt=>World(Point(pt))).ToArray();
                    scene.Links.Add(link);
                    related.Add(from);related.Add(to);
                }catch(BaseException){if(picked)throw;}
            }
            scene.Ports.RemoveAll(p=>p.Partner && !related.Contains(p));
            ToolUi.Require(scene.Links.Count(l=>l.Picked)==requested.Count,"所选连接缺少可用的三维连接点，请检查两端的部件放置和连接点图样。");
        }
        internal RouteScene Scan(JobStatus state=null,List<string> inspection=null) {
            if(state!=null)job=state;
            ToolUi.Require(Space.IsValid && project.Equals(Space.Project),"布局空间已变化，请重新预览。");
            ToolUi.Require(endpoints.SetEquals(wires.SelectMany(WirePins)),"所选连接的端点已变化，请重新预览。");
            var found=new HashSet<long>();
            var scene=new RouteScene();
            Walk(scene,Space,!Scoped,found,null,inspection);
            SplitHousings(scene);
            foreach(var port in scene.Ports.Where(p=>p.Key.StartsWith("F",StringComparison.Ordinal)))
                port.Point=port.Owner.Center;
            ToolUi.Require(found.SetEquals(roots) && endpoints.IsSubsetOf(scene.Ports.Select(p=>p.Key)),
                "选中的对象已变化或缺少三维接线点，未扩大选择范围。");
            if(inspection==null) {
                ToolUi.Require(scene.Ports.Select(p=>p.Key).Distinct().Count()==scene.Ports.Count,
                    "三维连接点索引有重复，请先检查部件。");
                ReadLinks(scene);
            }else{
                var duplicates=new HashSet<string>(scene.Ports.GroupBy(p=>p.Key).Where(g=>g.Count()>1).Select(g=>g.Key));
                foreach(var key in duplicates)inspection.Add("连接点索引重复 "+key);
                scene.Ports.RemoveAll(p=>duplicates.Contains(p.Key));
            }
            if(scene.Parts.Count!=0)scene.LoadModel=progress=>Model(scene,progress);
            return scene;
        }
        internal void Create(IList<Port> chosen,RouteOptions options,RoutePlan reviewed,Action<string,int> progress) {
            ToolUi.Writable(project);
            ToolUi.Require(reviewed.CanCreate && Space.IsValid && !Space.IsReadOnly,
                "请检查路径预览及布局空间的写权限。");
            // IsLocked also reports the editor's own lock. EPLAN acquires
            // its write locks automatically under the SafetyPoint. Explicit
            // LockObject calls are not allowed inside this scope.
            System.Action write=()=>{
                job.Check();
                var scene=Scan();
                progress("正在复核连接点",25);
                var pins=scene.Ports.ToDictionary(p=>p.Key);
                var current=new List<Port>();
                foreach(var port in chosen) {
                    if(port.Key.StartsWith("M/",StringComparison.Ordinal)){current.Add(port);continue;}
                    Port now;
                    ToolUi.Require(pins.TryGetValue(port.Key,out now) && port.SamePin(now),
                        "连接点已变化，请重新预览 "+port.Label);
                    current.Add(now);
                }
                progress("正在复核布线路径",30);
                var plan=RoutePlanner.Build(scene,current,options,(done,total)=>{job.Check();progress("正在复核布线路径",30+done*25/total);});
                ToolUi.Require(reviewed.Matches(plan),"预览后路径或障碍物已变化，请重新计算。");
                int count=plan.Additions.Count(),created=0;
                progress("正在生成布线路径",55);
                foreach(var line in plan.Additions) {
                    job.Check();
                    var segment=new RoutingSegment();
                    segment.Create(Space);
                    segment.StartVertex=Vertex(line.A);segment.EndVertex=Vertex(line.B);
                    ToolUi.Require(segment.IsValid && Space.Equals(segment.Parent) && Absolute(segment,true).Equals(line.A) &&
                        Absolute(segment,false).Equals(line.B) && Math.Abs(segment.GeometricalLength-line.Length)<.001,
                        "原生路径回读不一致，已中止本次操作。");
                    created++;
                    progress("正在生成布线路径",55+created*43/count);
                }
                progress("正在提交布线路径",99);
                job.Check();
            };
            try {ToolUi.Commit(project,Title,write);}
            catch(LockingException e) {
                throw new InvalidOperationException("布局空间正被占用，未写入路径。请在释放占用后重试。",e);
            }
        }
        static bool Supported(StorableObject item) {
            if(item is Placement3D || item is Connection3D)return true;
            try {
                if(item is ViewPart)return ((ViewPart)item).Source!=null;
                if(item is Connection)return ((Connection)item).Connection3D!=null;
            }catch(BaseException){return false;}
            return false;
        }
        static string Run(Project p,SelectionSet ss,out Func<bool> next,bool bundle) {
            next=null;
            var selection=ss.Selection??new StorableObject[0];
            var picked=selection.Where(x=>x!=null && x.IsValid && Supported(x)).ToArray();
            bool unrelated=picked.Length==0 && selection.Any(x=>!(x is Project));
            var edited=ss.CurrentlyEdited as Placement3D;
            var active=(edited as InstallationSpace)??(edited==null?null:edited.InstallationSpace);
            if(active!=null && !p.Equals(active.Project))active=null;
            if(active==null && picked.Length==0) {
                var opened=(ss.OpenedInstallationSpaces??new InstallationSpace[0]).Where(x=>x.IsValid && p.Equals(x.Project)).ToArray();
                if(opened.Length==1)active=opened[0];
            }
            if(picked.Length==0 && (active==null || unrelated)) {
                var list=p.InstallationSpaces;
                ToolUi.Require(list.Length>0,"工程中还没有布局空间，请先创建或打开布局空间。");
                var names=list.Select(s=>s.VisibleName+"  ["+s.ObjectIdentifier+"]").ToArray();
                int index=active==null?0:Array.FindIndex(list,s=>s.Equals(active));
                var answer=ToolUi.Options(ToolUi.Caption(p.ProjectName,Title),
                    (unrelated?"当前选择没有可用的三维连接或部件。\r\n":"")+"请选择布局空间，再按连接预览或自由选点。",
                    new ToolUi.Input("布局空间",names[Math.Max(index,0)],choices:names));
                if(answer==null)return null;
                active=list[Array.IndexOf(names,answer[0])];
            }
            var scope=new DuctlessRoutes(p,active,picked);
            var scene=CommandHost.Run(Title,job=>{
                scope.job=job;
                job.Report("正在读取布局空间和连接点");
                var snapshot=scope.Scan();job.Check();return snapshot;
            });
            bool readOnly=p.IsReadOnly || scope.Space.IsReadOnly;
            string projectName=p.ProjectName,link=p.ProjectLinkFilePath,caption=scope.Caption;
            bool scoped=scope.Scoped;
            bool mounting=false;
            RailMode? mode=null;
            var message=CommandHost.Show(host=>{
                using(var dlg=new RouteDialog(projectName,caption,scene,scoped,readOnly,
                    (headers,rows)=>ToolUi.SaveSheet(link,projectName,Title,headers,rows),scope.Create,host,scope.job,bundle)) {
                    var result=dlg.ShowDialog();
                    if(dlg.GenerationError!=null)dlg.GenerationError.Throw();
                    if(result==DialogResult.Retry){mounting=true;mode=dlg.MountingMode;return null;}
                    if(result!=DialogResult.OK)return null;
                    return "已在 "+caption+" 新增 "+dlg.Plan.Additions.Count()+" 段布线路径。已有路径、导线和线长保持原状。\r\n"+
                        "请在该布局空间执行「生成布线路径网络」，再选择需要布线的连接。";
                }
            });
            // The preview STA and GPU are gone. Keep the space explicitly
            // chosen in this command, even if several editors are open.
            if(mounting)next=()=>RailTools.FromPreview(mode,scope.Space,selection);
            return message;
        }
        internal static bool Execute(bool bundle=false){
            Func<bool> next=null;
            bool ok=ToolUi.Execute(bundle?"智能线束规划":Title,(p,ss)=>Run(p,ss,out next,bundle));
            return ok && (next==null || next());
        }
    }
    public sealed class DuctlessRouteAction:IEplAction {
        public bool OnRegister(ref string name,ref int n){name=DuctlessRoutes.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){
            string id="";
            if(ctx!=null)ctx.GetParameter(RailTools.Parameter,ref id);
            if(!String.IsNullOrEmpty(id))return RailTools.Dispatch(id,RailTools.Execute);
            if(ctx!=null)ctx.GetParameter(DesignTools.Parameter,ref id);
            return String.IsNullOrEmpty(id)?DuctlessRoutes.Execute():DesignTools.Dispatch(id);
        }
        public void GetActionProperties(ref ActionProperties p){}
    }
}
