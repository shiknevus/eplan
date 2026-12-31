using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Media3D;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.HEServices;

namespace ZBPlugins.Mounting {
    internal sealed partial class RailNative {
        sealed class Placed {
            internal RailChange Change;
            internal Component Part;
            internal Placement3D Parent;
            internal string Identity;
            internal Placement3D[] Tree;
            internal Matrix3D World;
        }
        static string Identity(IEnumerable<Placement3D> tree) {
            return String.Join("\n",tree.OfType<Function3D>().OrderBy(f=>f.ObjectIdentifier).Select(f=>{
                var group=f.Group3D;
                var drawings=f.CrossReferencedObjectsAll.OfType<Function>().Select(x=>x.ObjectIdentifier).Distinct().OrderBy(x=>x);
                return f.ObjectIdentifier+"|"+f.Name+"|"+(group==null?0:group.ObjectIdentifier)+"|"+String.Join(",",drawings)+"|"+
                    String.Join(",",f.ArticleReferences.Select(a=>a.PartNr+"/"+a.VariantNr+"/"+a.Count));
            }));
        }
        static string RefKey(RailPart p){return "N"+p.ObjectId+"-"+p.Reference;}
        static Placement3D[] Tree(Component c) {
            return new[]{(Placement3D)c}.Concat(ToolUi.Children(c)).ToArray();
        }
        Placed Prepare(RailChange change,Track target) {
            var part=change.Part;
            var result=new Placed{Change=change};
            if(part.Pending)return result;
            var c=roots[part.ObjectId];
            result.Part=c;
            result.Identity=Identity(children[part.ObjectId]);
            if(part.Source==0)return result;
            var source=tracks[part.Source];
            var m=c.AbsoluteTransformation*source.ToRail;
            m.OffsetX+=change.Start-part.Left;
            result.World=m*target.ToWorld;
            result.Parent=c.Parent;
            if(source!=target) {
                if(c.Parent.Equals(source.Rail)) {
                    ToolUi.Require(FindMate(c,target.Mate)!=null || FindMate(c,source.Mate)==null,
                        part.Name+" 的安装点不匹配目标导轨。");
                    result.Parent=target.Rail;
                }
                else if(c.Parent.Equals(source.Rail.Parent))result.Parent=target.Rail.Parent;
                else if(!source.Rail.Parent.Equals(target.Rail.Parent))
                    throw new InvalidOperationException(part.Name+" 未挂在原导轨或其安装面上，无法确认跨安装面的归属。");
            }
            return result;
        }
        void Place(Placed item,Track target) {
            var part=item.Change.Part;
            if(part.Source==0) {
                if(part.Pending) {
                    var extra=new List<Placement3D>();
                    item.Part=Component.Create(project,part.Number,part.Variant,extra);
                    ToolUi.Require(item.Part!=null && extra.Count==0,part.Name+" 含独立附加对象或无法创建完整部件，请用原生放置。");
                }
                var c=item.Part;
                var mate=FindMate(c,target.Mate,part.Mate);
                ToolUi.Require(mate!=null,part.Name+" 缺少匹配目标导轨的安装点。");
                item.Parent=target.Rail;
                mate.SnapTo(target.Mate,item.Change.Start+part.Grip);
                if(part.Pending) {
                    // NameParts omits the terminal suffix on some P8 devices.
                    var f=pending[RefKey(part)];
                    c.Name=f.Name;
                    ToolUi.Require(c.Name==part.Name && c.ArticleReferences.Any(a=>a.PartNr==part.Number && a.VariantNr==part.Variant)
                        && f.CrossReferencedObjectsAll.Any(o=>c.Equals(o)),part.Name+" 未建立与原理图部件的关联。");
                }
            }else{
                // Move the original objects in the rail's own basis, keeping
                // the depth, orientation, child geometry and object identities.
                if(!item.Part.Parent.Equals(item.Parent))item.Part.SetParent(item.Parent,false);
                item.Part.AbsoluteTransformation=item.World;
            }
        }
        void Verify(Placed item,Track target) {
            var part=item.Change.Part;
            var c=item.Part;
            ToolUi.Require(c.IsValid && c.IsPlaced && space.Equals(c.InstallationSpace) && item.Parent.Equals(c.Parent),
                part.Name+" 所属安装面或导轨发生意外变化。");
            var tree=item.Tree=Tree(c);
            if(!part.Pending) {
                ToolUi.Require(c.ObjectIdentifier==part.ObjectId && Identity(tree)==item.Identity,
                    part.Name+" 的位号、部件、子件或原生组关联发生变化。");
                if(part.Source!=0) {
                    var delta=c.AbsoluteTransformation*Inverse(item.World);
                    ToolUi.Require(new[]{new Point3D(),new Point3D(100,0,0),new Point3D(0,100,0),new Point3D(0,0,100)}
                        .All(p=>(delta.Transform(p)-p).Length<.01),part.Name+" 的安装姿态与预览不符。");
                }
            }
            var box=ProjectBounds(Solids(tree),target.ToRail);
            ToolUi.Require(!box.IsEmpty && Math.Abs(box.X-item.Change.Start)<.01 &&
                Math.Abs(box.SizeX-part.Width)<.01,part.Name+" 的实际安装区间与预览不符。");
        }
        void VerifyPending(Placed[] moved) {
            var refs=moved.Where(x=>x.Change.Part.Pending).Select(x=>x.Change.Part).GroupBy(RefKey).ToArray();
            if(refs.Length==0)return;
            // Re-open references through the finder. The old reference proxy
            // still reports its cached pre-insertion quantity.
            var current=new DMObjectsFinder(project).GetArticleReferences(null)
                .Where(a=>a.ParentObject is Function).ToLookup(a=>RefKey((Function)a.ParentObject,a));
            foreach(var group in refs) {
                var p=group.First();
                var r=current[group.Key].SingleOrDefault(a=>a.PartNr==p.Number && a.VariantNr==p.Variant);
                ToolUi.Require(r!=null && Remaining(r)==p.Remaining-group.Count(),
                    p.Name+" 的工程待安装数量未按预期减少，请检查部件引用。");
            }
        }
        void CheckCollisions(Placed[] moved,Track target,JobStatus job) {
            var objects=new Dictionary<long,Placement3D>(placements);
            var owners=new Dictionary<long,Placed>();
            foreach(var p in moved)foreach(var x in p.Tree.OfType<Component>()) {
                objects[x.ObjectIdentifier]=x;
                owners[x.ObjectIdentifier]=p;
            }
            objects.Remove(target.Value.Id);
            var boxes=new Dictionary<long,Rect3D>();
            foreach(var pair in objects) {
                job.Check();
                boxes[pair.Key]=pair.Value.GetBoundingBox(false);
            }
            using(var service=new Placement3DService()){
                foreach(var a in owners){
                    job.Check();
                    var obj=objects[a.Key];
                    var box=boxes[a.Key];
                    if(box.IsEmpty)continue;
                    foreach(var b in objects) {
                        Placed other;
                        if(owners.TryGetValue(b.Key,out other) && (other==a.Value || b.Key<a.Key))continue;
                        if(!box.IntersectsWith(boxes[b.Key]))continue;
                        job.Check();
                        if(!service.CheckIfPlacementsCollide(obj,b.Value,true,true))continue;
                        var part=b.Value as Function3D;
                        string name=other!=null?other.Change.Part.Name:part==null?"":part.Name;
                        if(b.Value is Duct)name="线槽 ["+b.Key+"]";
                        else if(String.IsNullOrWhiteSpace(name) || name.EndsWith("+"))name="对象 ["+b.Key+"]";
                        throw new InvalidOperationException(a.Value.Change.Part.Name+" 与 "+name+" 发生碰撞，请调整位置或留量。");
                    }
                }
            }
        }
        void VerifyWires(RailRecord before,JobStatus job) {
            if(before.Wires.Count==0)return;
            var known=new HashSet<long>(before.Wires.Select(w=>w.Id));
            var current=ReadWires(space.Connection3Ds.Where(c=>known.Contains(c.ObjectIdentifier)),job).ToDictionary(w=>w.Id);
            foreach(var wire in before.Wires) {
                RailWire w;
                ToolUi.Require(current.TryGetValue(wire.Id,out w) && w.A.Device==wire.A.Device && w.A.Pin==wire.A.Pin &&
                    w.B.Device==wire.B.Device && w.B.Pin==wire.B.Pin,wire.Code+" 的原连接或两端连接点发生变化。");
            }
        }
        internal RailRecord Apply(RailPlan reviewed,string title,JobStatus job) {
            ToolUi.Require(reviewed!=null && reviewed.Ready && reviewed.Request.Mode!=RailMode.Inspect &&
                reviewed.Changes.Any(),"没有可以执行的排布。");
            ToolUi.Require(!Book.ReadOnly,"工程或布局空间为只读。");
            RailRecord before=null;
            ToolUi.Commit(project,title,()=>{
                job.Check();
                var live=new RailNative(project,space);
                var book=live.Scan(reviewed.Request.Mode,job,reviewed);
                var plan=RailPlan.Build(book,reviewed.Request);
                ToolUi.Require(!book.ReadOnly && book.Guid==Book.Guid && book.SpaceId==Book.SpaceId &&
                    book.Path==Book.Path && reviewed.SameAs(plan),
                    "工程、空位、部件或接线已变化，请重新预览。"+(plan.Error??""));
                var track=live.tracks[plan.Target.Id];
                before=RailRecord.Capture(book,plan.Changes.Select(x=>x.Part));
                var targets=plan.Changes.Select(x=>live.Prepare(x,track)).ToArray();
                int index=0;
                foreach(var item in targets){
                    job.Check();
                    job.Report("正在安装  "+(++index)+" / "+targets.Length+"  "+item.Change.Part.Name,85+index*7/targets.Length);
                    live.Place(item,track);
                }
                job.Report("正在回读位置、部件和原生组",93);
                foreach(var item in targets){job.Check();live.Verify(item,track);}
                live.VerifyPending(targets);
                job.Report("正在检查安装碰撞与连接点",96);
                live.CheckCollisions(targets,track,job);
                live.VerifyWires(before,job);
                job.Check();
            });
            return before;
        }
    }
}
