using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media.Media3D;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.HEServices;

namespace ZBPlugins.Mounting {
    // This object, including all P8 handles, belongs to the command thread.
    // The form is given only the value snapshot in Book.
    internal sealed partial class RailNative {
        sealed class Track {
            internal MountingRail Rail;
            internal LineMate Mate;
            internal Matrix3D ToWorld,ToRail;
            internal RailLine Value;
        }
        sealed class SizeInfo {
            internal double Width,Grip;
            internal RailSection Section;
            internal string Mate,Problem;
        }
        struct Solid {
            internal Rect3D Box;
            internal Matrix3D World;
        }
        readonly Project project;
        readonly InstallationSpace space;
        readonly Dictionary<long,Track> tracks=new Dictionary<long,Track>();
        readonly Dictionary<long,Component> roots=new Dictionary<long,Component>();
        readonly Dictionary<string,Function> pending=new Dictionary<string,Function>();
        readonly Dictionary<long,Placement3D[]> children=new Dictionary<long,Placement3D[]>();
        readonly Dictionary<long,Placement3D> placements=new Dictionary<long,Placement3D>();
        readonly HashSet<long> selected=new HashSet<long>();
        readonly HashSet<long> functions=new HashSet<long>();
        internal readonly RailBook Book;
        internal RailNative(Project p,InstallationSpace s,IEnumerable<StorableObject> selection=null) {
            project=p;space=s;
            ToolUi.Require(p!=null && p.IsValid && s!=null && s.IsValid && p.Equals(s.Project),"布局空间无效，请重新选择。");
            Book=new RailBook {Project=p.ProjectName,Path=p.ProjectLinkFilePath,Guid=ToolUi.Value(()=>p.Properties.PROJ_GUID),
                Space=s.VisibleName,SpaceId=s.ObjectIdentifier,ReadOnly=p.IsReadOnly || s.IsReadOnly};
            foreach(var obj in selection??new StorableObject[0]) {
                if(obj==null || !obj.IsValid || !p.Equals(obj.Project))continue;
                var a=obj as ArticleReference;
                var f=(a==null?obj:a.ParentObject) as Function;
                if(f!=null)functions.Add(f.ObjectIdentifier);
                var group=obj as Group3D;
                if(group!=null)foreach(var part in group.SubPlacement3Ds)selected.Add(part.ObjectIdentifier);
                var source=AsPart(obj);
                if(source!=null && space.Equals(source.InstallationSpace)){
                    if(source is MountingRail)Book.PickedRail=source.ObjectIdentifier;
                    else selected.Add(source.ObjectIdentifier);
                }
            }
        }
        internal static Placement3D AsPart(StorableObject value) {
            var v=value as ViewPart;
            return v==null?value as Placement3D:v.Source as Placement3D;
        }
        static string N(double x){return x.ToString("0.#####",CultureInfo.InvariantCulture);}
        static string P(Point3D p){return N(p.X)+", "+N(p.Y)+", "+N(p.Z);}
        static Point3D Pt(PointD3D v){return new Point3D(v.X,v.Y,v.Z);}
        static string Matrix(Matrix3D m) {
            return String.Join(",",new[]{m.M11,m.M12,m.M13,m.M21,m.M22,m.M23,m.M31,m.M32,m.M33,
                m.OffsetX,m.OffsetY,m.OffsetZ}.Select(N));
        }
        static Matrix3D Inverse(Matrix3D m){m.Invert();return m;}
        static string Shape(Placement3D part,IEnumerable<Placement3D> tree){
            // Include the local positions of connector-bearing subcomponents.
            // Moving one inside a macro need not move its containing object.
            var parent=part.Parent;
            var root=(parent==null?"":parent.ObjectIdentifier.ToString())+"|"+Matrix(part.AbsoluteTransformation);
            return root+String.Concat(tree.OfType<Function3D>().Where(x=>!part.Equals(x) &&
                (x.ConnectionPointPositions??new ConnectionPointPosition[0]).Length!=0)
                .OrderBy(x=>x.ObjectIdentifier).Select(x=>"|"+x.ObjectIdentifier+"="+Matrix(x.AbsoluteTransformation)));
        }
        static string Description(ArticleReference r) {
            if(r==null)return "";
            var prop=r.Properties;
            var s=ToolUi.Value(()=>prop.ARTICLE_DESCR1);
            var zh=s.Split(';').FirstOrDefault(x=>x.StartsWith("zh_CN@",StringComparison.OrdinalIgnoreCase));
            var first=(zh??s.Split(';')[0]);
            return first.Substring(first.IndexOf('@')+1).Trim();
        }
        bool Protected(Placement3D x) {
            // Fixed device protects the article assignment. Relocating
            // an existing placement never edits that assignment.
            return (!Book.ReadOnly && x.IsReadOnly) || ToolUi.Value(()=>x.Properties.WRITEPROTECTED.ToBool())=="True" ||
                ToolUi.Value(()=>x.Properties.WRITEPROTECTED_AUTOMATIC.ToBool())=="True";
        }
        void ReadTrack(MountingRail rail) {
            var mate=rail.BaseMate;
            var value=new RailLine{Id=rail.ObjectIdentifier,Name=rail.Name};
            if(String.IsNullOrWhiteSpace(value.Name) || value.Name.EndsWith("+"))value.Name="导轨 ["+value.Id+"]";
            if(mate==null){value.Problem="导轨缺少安装线。";Book.Rails.Add(value);return;}
            var a=Pt(mate.StartPoint);var b=Pt(mate.EndPoint);
            var frame=mate.Transformation;
            value.Origin=P(a);value.End=P(b);value.Length=(b-a).Length;
            var axis=b-a;
            value.StartsAtRight=axis.X < -value.Length*.999;
            value.Direction=Math.Abs(axis.X)>value.Length*.999?(axis.X>0?"向右 (+X)":"向左 (-X)"):
                Math.Abs(axis.Z)>value.Length*.999?(axis.Z>0?"向上 (+Z)":"向下 (-Z)"):"朝终点";
            value.Frame=Matrix(frame)+"|"+value.Origin+"|"+value.End;
            if(!frame.HasInverse || value.Length<.001 || (frame.Transform(new Point3D())-a).Length>.01 ||
                (frame.Transform(new Point3D(value.Length,0,0))-b).Length>.01) {
                value.Problem="导轨安装线方向或长度无效。";Book.Rails.Add(value);return;
            }
            if(Protected(rail))value.Problem="目标导轨受保护。";
            Book.Rails.Add(value);
            tracks.Add(value.Id,new Track{Rail=rail,Mate=mate,ToWorld=frame,ToRail=Inverse(frame),Value=value});
        }
        static Solid[] Solids(IEnumerable<Placement3D> tree) {
            var result=new List<Solid>();
            foreach(var e in tree.OfType<Component>()) {
                var box=e.GetBoundingBoxRelative();
                if(!box.IsEmpty && box.SizeX>0 && box.SizeY>0 && box.SizeZ>0)
                    result.Add(new Solid{Box=box,World=e.AbsoluteTransformation});
            }
            return result.ToArray();
        }
        // The local mesh X axis is not necessarily the rail axis. Transform
        // each child solid separately before taking the enclosing interval.
        static Rect3D ProjectBounds(IEnumerable<Solid> solids,Matrix3D toFrame) {
            var result=Rect3D.Empty;
            foreach(var s in solids) {
                var m=s.World*toFrame;
                var b=s.Box;
                for(int i=0;i<8;i++)result.Union(m.Transform(new Point3D(
                    b.X+((i&1)==0?0:b.SizeX),b.Y+((i&2)==0?0:b.SizeY),b.Z+((i&4)==0?0:b.SizeZ))));
            }
            return result;
        }
        static bool AtLine(Rect3D b,double length) {
            return !b.IsEmpty && b.X+b.SizeX>0 && b.X<length && b.Y<=.2 && b.Y+b.SizeY>=-.2 &&
                b.Z<=.2 && b.Z+b.SizeZ>=-.2;
        }
        static RailSection Section(Rect3D b) {
            return new RailSection{Bottom=b.Y,Top=b.Y+b.SizeY,Back=b.Z,Front=b.Z+b.SizeZ};
        }
        void ReadStructure() {
            foreach(var obj in placements.Values.Where(v=>v is Duct || v is MountingRail)) {
                var solid=new Solid{Box=obj.GetBoundingBoxRelative(),World=obj.AbsoluteTransformation};
                if(solid.Box.IsEmpty)continue;
                foreach(var track in tracks.Values) {
                    if(track.Value.Id==obj.ObjectIdentifier)continue;
                    var box=ProjectBounds(new[]{solid},track.ToRail);
                    if(box.X>=track.Value.Length || box.X+box.SizeX<=0)continue;
                    var name=(obj is Duct?"线槽":"导轨")+" ["+obj.ObjectIdentifier+"]";
                    track.Value.Surroundings.Add(new RailBlock{Left=box.X,Right=box.X+box.SizeX,
                        Name=name,Section=Section(box)});
                }
            }
        }
        static PointMate FindMate(Component c,LineMate line,string requested=null) {
            var mates=c.GetSourceMates(Mate.Enums.PlacementOptions.None);
            return mates.Where(x=>(requested==null || x.Name==requested) && x.CanSnapTo(line))
                .OrderBy(x=>x is HandleMate?0:x.Name=="M4" || (x.Name??"").EndsWith("#M4")?1:x.IsBaseMate?2:3)
                .FirstOrDefault();
        }
        static SizeInfo Measure(Component c,Solid[] solids,LineMate rail) {
            if(rail==null)return new SizeInfo{Problem="没有可用安装线"};
            var m=FindMate(c,rail);
            if(m==null)return new SizeInfo{Problem="没有匹配的导轨安装点"};
            var box=ProjectBounds(solids,Inverse(m.Transformation));
            if(box.IsEmpty || box.SizeX<=0)return new SizeInfo{Problem="缺少可测量的三维实体"};
            return new SizeInfo{Mate=m.Name,Width=box.SizeX,Grip=-box.X,Section=Section(box)};
        }
        static void Dimensions(RailPart p,SizeInfo size){
            p.Width=size.Width;p.Grip=size.Grip;p.Mate=size.Mate;p.Problem=size.Problem;p.Section=size.Section;
        }
        void Index() {
            foreach(var item in ToolUi.Children(space)) {
                if(item is MountingRail)ReadTrack((MountingRail)item);
                if(item is Component && !(item.Parent is Component))roots.Add(item.ObjectIdentifier,(Component)item);
                if(item is Component || item is MountingRail || item is Duct || item is MountingPanel)
                    placements[item.ObjectIdentifier]=item;
            }
            Book.Rails.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Name,b.Name));
        }
        RailPart ReadPart(Component item,bool forInsert) {
            var id=item.ObjectIdentifier;
            var tree=new[]{(Placement3D)item}.Concat(ToolUi.Children(item)).ToArray();
            var solids=Solids(tree);
            var parent=item.Parent;var native=parent as MountingRail;
            var group=item.Group3D;
            var art=item.ArticleReferences.FirstOrDefault();
            var part=new RailPart{ObjectId=id,Key="C"+id,Name=item.Name,Shape=Shape(item,tree),
                Number=art==null?"":art.PartNr,Variant=art==null?"":art.VariantNr,Description=Description(art),
                Members=tree.OfType<Function3D>().Select(x=>x.ObjectIdentifier).Distinct().OrderBy(x=>x).ToArray(),
                Group=group==null?0:group.ObjectIdentifier};
            children[id]=tree;
            part.Picked=part.Members.Any(selected.Contains);
            part.Plate=RailPart.EndPiece(part.Description);
            if(String.IsNullOrWhiteSpace(part.Name) || part.Name.EndsWith("+"))part.Name="元件 ["+id+"]";
            var found=new List<long>();
            foreach(var track in tracks.Values) {
                var box=ProjectBounds(solids,track.ToRail);
                bool attached=native!=null && native.Equals(track.Rail);
                if(!attached) {
                    if(!AtLine(box,track.Value.Length))continue;
                    // An enclosure can be a single component containing
                    // hundreds of separated solids. Its outer box surrounds
                    // every rail. Only metal crossing the line occupies it.
                    var hits=solids.Where(s=>AtLine(ProjectBounds(new[]{s},track.ToRail),track.Value.Length)).ToArray();
                    if(hits.Length==0)continue;
                    if(box.SizeX>track.Value.Length+1) {
                        foreach(var hit in hits){
                            var span=ProjectBounds(new[]{hit},track.ToRail);
                            track.Value.Obstacles.Add(new RailBlock{Key=part.Key,Name=part.Name,Left=span.X,Right=span.X+span.SizeX});
                        }
                        continue;
                    }
                }
                if(box.IsEmpty) {
                    if(attached)track.Value.Problem="导轨上存在未能测量的部件 "+part.Name;
                    continue;
                }
                track.Value.Obstacles.Add(new RailBlock{Key=part.Key,Name=part.Name,Left=box.X,Right=box.X+box.SizeX});
                if(!attached && (native!=null || !(parent is Plane || parent is InstallationSpace ||
                    parent is MountingPanel) || box.SizeX>track.Value.Length+1))continue;
                found.Add(track.Value.Id);part.Source=track.Value.Id;part.Left=box.X;part.Width=box.SizeX;part.Section=Section(box);
            }
            if(found.Count>1)part.Problem="同时跨越多根导轨，无法确定所属导轨";
            if(native!=null && part.Source==0)part.Problem="无法读取原导轨";
            if(part.Source==0 && forInsert && part.Problem==null) {
                var track=tracks.Values.FirstOrDefault();
                Dimensions(part,Measure(item,solids,track==null?null:track.Mate));
            }
            if(tree.Any(x=>x is MountingRail || x is MountingPanel) || !(parent is Plane || parent is MountingRail ||
                parent is InstallationSpace || parent is MountingPanel))part.Problem="上级或子级为独立安装结构";
            if(tree.OfType<Component>().Any(Protected))part.Problem="元件或子件受保护";
            return part;
        }
        void CheckGroups(){
            var map=Book.Parts.GroupBy(p=>p.Group).Where(g=>g.Key!=0);
            foreach(var group in map) {
                var g=roots[group.First().ObjectId].Group3D;
                var ids=new HashSet<long>(group.SelectMany(p=>p.Members));
                if(g.SubPlacement3Ds.Any(p=>!ids.Contains(p.ObjectIdentifier)))
                    foreach(var p in group)p.Problem="原生组还包含其他对象，不能拆分";
            }
        }
        internal RailBook Scan(RailMode mode,JobStatus job,RailPlan reviewed=null) {
            job.Report("正在读取布局空间和导轨",2);
            Index();
            ToolUi.Require(mode==RailMode.Inspect || Book.Rails.Count!=0,Book.Space+" 中没有安装导轨。");
            ReadStructure();
            int index=0;
            foreach(var item in roots.Values) {
                job.Check();
                job.Report("正在核对安装位置  "+(++index)+" / "+roots.Count,5+index*38/roots.Count);
                Book.Parts.Add(ReadPart(item,mode==RailMode.Insert));
            }
            CheckGroups();
            job.Phase("已安装元件");
            if(mode==RailMode.Insert)ReadPending(job,reviewed==null?null:
                new HashSet<long>(reviewed.Items.Where(x=>x.Part.Pending).Select(x=>x.Part.ObjectId)));
            if(mode==RailMode.Insert)job.Phase("待安装元件");
            job.Report("正在核对接线和线长",82);
            Book.Wires.AddRange(ReadWires(space.Connection3Ds,job,reviewed==null?null:
                new HashSet<long>(reviewed.Items.SelectMany(x=>x.Part.Members))));
            job.Phase("三维接线");
            job.Report(reviewed==null?"准备预览":"正在复核排布",reviewed==null?100:85);
            job.Check();
            return Book;
        }
    }
}
