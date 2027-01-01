using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Media.Media3D;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;

namespace ZBPlugins.Mounting {
    internal sealed partial class RailNative {
        static int Remaining(ArticleReference r) {
            int n;
            return Int32.TryParse(ToolUi.Value(()=>r.Properties.ARTICLEREF_COUNT_NOTPLACED_3D),
                NumberStyles.Integer,CultureInfo.InvariantCulture,out n)?Math.Max(n,0):-1;
        }
        static string RefKey(Function f,ArticleReference r) {
            return "N"+f.ObjectIdentifier+"-"+r.ReferencePos;
        }
        SizeInfo PendingSize(ArticleReference r) {
            var track=tracks.Values.FirstOrDefault();
            if(track==null)return new SizeInfo{Problem="没有可用的导轨安装线"};
            try {
                using(var c=new Component()){
                    c.CreateTransient(project,r.PartNr,r.VariantNr);
                    var tree=new[]{(Placement3D)c}.Concat(ToolUi.Children(c));
                    return Measure(c,Solids(tree),track.Mate);
                }
            } catch(BaseException) {return new SizeInfo{Problem="没有可用的三维模型或部件数据"};}
            catch(ArgumentException){return new SizeInfo{Problem="部件或变型在本机部件库中不可用，无法核对安装尺寸"};}
        }
        void ReadPending(JobStatus job,HashSet<long> only) {
            if(only!=null && only.Count==0)return;
            job.Report("正在查找工程待安装元件",45);
            var refs=new DMObjectsFinder(project).GetArticleReferences(null);
            var sizes=new Dictionary<string,SizeInfo>();
            int index=0;
            foreach(var r in refs) {
                job.Check();
                index++;
                var f=r.ParentObject as Function;
                if(f==null || (only!=null && !only.Contains(f.ObjectIdentifier)) ||
                    r.BelongsToArticlePlacement || String.IsNullOrWhiteSpace(r.PartNr))continue;
                int count=Remaining(r);
                if(count<=0)continue;
                string key=RefKey(f,r);
                string model=r.PartNr+"\n"+r.VariantNr;
                if(pending.ContainsKey(key))continue;
                pending.Add(key,f);
                SizeInfo size;
                if(!sizes.TryGetValue(model,out size)){
                    job.Report("正在测量待安装部件  "+r.PartNr,45+index*35/refs.Length);
                    sizes[model]=size=PendingSize(r);
                }
                var description=Description(r);
                string name=f.Name;
                int units=size.Problem==null?count:1;
                for(int i=1;i<=units;i++) {
                    var item=new RailPart {Key=key+"-"+i,Name=name,ObjectId=f.ObjectIdentifier,Reference=r.ReferencePos,
                        Number=r.PartNr,Variant=r.VariantNr,Description=description,Pending=true,Unit=i,Remaining=count,
                        Shape=key+"|"+count+"|"+r.Count+"|"+r.IdentifyingName,Picked=i==1 && functions.Contains(f.ObjectIdentifier),
                        Plate=RailPart.EndPiece(description)};
                    Dimensions(item,size);
                    if(String.IsNullOrWhiteSpace(name))item.Problem="原理图设备位号为空";
                    if(item.Problem!=null)item.Picked=false;
                    Book.Parts.Add(item);
                }
            }
        }
        bool anchorsReady;
        internal void ReadAnchors(JobStatus job){
            if(anchorsReady)return;
            var unplaced=Book.Parts.Where(x=>x.Pending && x.Problem==null).ToArray();
            if(unplaced.Length==0)return;
            job.Report("匹配待安装元件的原理图对端",2);
            var anchors=new List<RailAnchor>();
            int skipped=0;
            var byId=unplaced.ToLookup(x=>x.ObjectId);
            var byName=unplaced.ToLookup(x=>x.Name,StringComparer.OrdinalIgnoreCase);
            var installed=Book.Parts.Where(x=>!x.Pending).ToLookup(x=>x.Name,StringComparer.OrdinalIgnoreCase);
            Func<Function,RailPart> pendingPart=f=>{
                if(f==null || !f.IsValid)return null;
                var found=byId[f.ObjectIdentifier].ToArray();
                if(found.Length==0 && !installed.Contains(f.Name))found=byName[f.Name].ToArray();
                return found.Length==1 && found[0].Remaining==1?found[0]:null;
            };
            var connections=new DMObjectsFinder(project).GetConnections(null);
            int index=0;
            foreach(var c in connections){
                job.Check();
                if(index++%80==0)job.Report("匹配待安装元件的原理图对端  "+index+" / "+connections.Length,2+index*68/connections.Length);
                if(c is Connection3D || c.RepresentationType!=DocumentTypeManager.DocumentType.Circuit)continue;
                try{
                    var a=c.StartSymbolReference as Function;var b=c.EndSymbolReference as Function;
                    var left=pendingPart(a);var right=pendingPart(b);
                    if((left==null && right==null) || c.IsTemplate)continue;
                    var item=left??right;var other=left==null?a:b;
                    var anchor=new RailAnchor{Key=item.Key,Code="原理图 #"+c.ObjectIdentifier};
                    if(left!=null && right!=null)anchor.Other=right.Key;
                    else if(other!=null && other.IsValid){
                        var peers=installed[other.Name].ToArray();Component part;
                        if(peers.Length==1 && roots.TryGetValue(peers[0].ObjectId,out part)){
                            anchor.Other=peers[0].Key;
                            var v=part.Corners;
                            var lo=Pt(v.LowerLeftBackAbsolute);var hi=Pt(v.UpperRightFrontAbsolute);
                            anchor.Point=P(lo+(hi-lo)*.5);
                        }
                    }
                    anchors.Add(anchor);
                }catch(BaseException){skipped++;}
            }
            // A cancelled recommendation may be retried in the same window.
            job.Check();
            Book.Anchors.AddRange(anchors);Book.SkippedAnchors=skipped;
            anchorsReady=true;
        }
        static WireEnd Endpoint(Function3D device,ConnectionPointPosition pin) {
            var end=new WireEnd{Label="端点未知",Pin="",Position=""};
            if(device==null || !device.IsValid)return end;
            end.Device=device.ObjectIdentifier;
            string label=device.Name;
            if(String.IsNullOrWhiteSpace(label) || label.EndsWith("+"))label="元件 ["+end.Device+"]";
            end.Label=label+" / 点位未知";
            if(pin==null)return end;
            string connector=ToolUi.Value(()=>pin.DeviceTag).Trim();
            string name=String.IsNullOrEmpty(pin.Name)?"#"+(pin.Index+1):pin.Name;
            end.Pin=pin.Index+"|"+connector+"|"+name;
            end.Label=label+(connector=="" || connector==label?"":"  "+connector)+" / "+name;
            try{
                var m=device.AbsoluteTransformationOfMacro;
                if(!m.HasInverse)return end;
                var inv=Inverse(m);
                var a=inv.Transform(Pt(device.Corners.LowerLeftBackAbsolute));
                var b=inv.Transform(Pt(device.Corners.UpperRightFrontAbsolute));
                var origin=new Point3D(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z));
                end.Position=P(m.Transform(origin+new Vector3D(pin.XPosition,pin.YPosition,pin.ZPosition)));
            }catch(BaseException) { /* Keep the connection even when a macro has no coordinates. */ }
            return end;
        }
        static RailWire[] ReadWires(IEnumerable<Connection3D> source,JobStatus job,HashSet<long> members=null) {
            var result=new List<RailWire>();
            var seen=new HashSet<long>();
            foreach(var c in source){
                job.Check();
                long id=c.ObjectIdentifier;
                if(!seen.Add(id))continue;
                var a=c.StartObject;var b=c.EndObject;
                if(members!=null && (a==null || !members.Contains(a.ObjectIdentifier)) &&
                    (b==null || !members.Contains(b.ObjectIdentifier)))continue;
                var props=((Connection)c).Properties;
                var wire=new RailWire{Id=id,Number=ToolUi.Value(()=>props.CONNECTION_DESIGNATION),
                    Length=ToolUi.Value(()=>props.CONNECTION_WIRELENGTH_FULL),Routed=c.IsRouted,Route="",
                    A=Endpoint(a,c.StartConnectionPointPosition),B=Endpoint(b,c.EndConnectionPointPosition)};
                if(wire.Routed)wire.Route=String.Join(";",(c.RoutePoints??new PointD3D[0]).Select(x=>P(Pt(x))))+"|"+
                    String.Join(",",(c.RouteNodes??new Placement3D[0]).Select(x=>x==null?"":x.ObjectIdentifier.ToString()));
                result.Add(wire);
            }
            return result.OrderBy(w=>w.Id).ToArray();
        }
        internal RailResult Compare(RailRecord record,JobStatus job) {
            ToolUi.Require(record!=null && record.Matches(Book),"当前工程和布局空间没有匹配的移位前接线记录。");
            var result=new RailResult();
            var ids=new HashSet<long>();
            var affected=new Dictionary<long,Connection3D>();
            job.Report("正在核对元件位置",10);
            var watched=new HashSet<long>(record.Devices.Select(d=>d.Id));
            var current=ToolUi.Children(space).OfType<Component>().Where(c=>watched.Contains(c.ObjectIdentifier))
                .ToDictionary(c=>c.ObjectIdentifier);
            foreach(var watch in record.Devices) {
                job.Check();
                Component c;
                if(!current.TryGetValue(watch.Id,out c)) {
                    result.Missing.Add(watch.Name);
                }else{
                    var tree=Tree(c);
                    var parts=tree.OfType<Function3D>().ToArray();
                    var members=parts.Select(x=>x.ObjectIdentifier).Distinct().OrderBy(x=>x).ToArray();
                    if(watch.Position==Shape(c,tree) && watch.Members.SequenceEqual(members))continue;
                    ids.UnionWith(members);
                    foreach(var part in parts){
                        job.Check();
                        foreach(var link in part.Connection3Ds??new Connection3D[0])affected[link.ObjectIdentifier]=link;
                    }
                    result.Moved.Add(watch);
                }
                ids.UnionWith(watch.Members);
            }
            if(ids.Count==0)return result;
            job.Report("正在复核移位元件的连接",60);
            var before=record.Wires.Where(w=>w.Touches(ids)).ToArray();
            // Read new connections directly from the moved objects. Only
            // look up missing old IDs, e.g. when both ends were reassigned.
            var lost=new HashSet<long>(before.Select(w=>w.Id).Except(affected.Keys));
            if(lost.Count!=0)foreach(var link in space.Connection3Ds){
                job.Check();
                if(lost.Remove(link.ObjectIdentifier))affected[link.ObjectIdentifier]=link;
                if(lost.Count==0)break;
            }
            var after=ReadWires(affected.Values,job);
            result.Rows.AddRange(RailRecord.Compare(before,after));
            job.Report("差异核对完成",100);
            return result;
        }
    }
}
