using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media.Media3D;
using System.Xml.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using Eplan.EplApi.MasterData;

namespace ZBPlugins.Edz {
    internal sealed class StepResult : IDisposable {
        internal readonly EdzWork Work=new EdzWork();
        internal Package Pack;
        internal byte[] Image;
        internal string Notice="";
        internal int Bodies;
        internal double Width,Height,Depth;
        internal string Dimensions {get{return String.Format(CultureInfo.InvariantCulture,
            "{0:0.###} × {1:0.###} × {2:0.###} mm",Width,Height,Depth);}}
        public void Dispose(){if(Pack!=null)Pack.Dispose();Work.Dispose();}
    }

    internal static class StepNative {
        internal static string Template(){
            string dir=PathMap.SubstitutePath("$(MD_TEMPLATES)");
            if(!Directory.Exists(dir))return "";
            return new[]{"GB_bas001.zw9","IEC_bas001.zw9"}.Select(name=>Path.Combine(dir,name))
                .FirstOrDefault(File.Exists)??"";
        }
        static Rect3D Bounds(Placement3D node){
            var a=node.Corners.LowerLeftBackAbsolute;var b=node.Corners.UpperRightFrontAbsolute;
            var result=new Rect3D(new Point3D(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z)),
                new Size3D(Math.Abs(b.X-a.X),Math.Abs(b.Y-a.Y),Math.Abs(b.Z-a.Z)));
            return result;
        }
        static Matrix3D Facing(int face){
            var m=Matrix3D.Identity;
            switch(face){
                case 1:m.Rotate(new Quaternion(new Vector3D(1,0,0),180));break;
                case 2:m.Rotate(new Quaternion(new Vector3D(0,1,0),-90));break;
                case 3:m.Rotate(new Quaternion(new Vector3D(0,1,0),90));break;
                case 4:m.Rotate(new Quaternion(new Vector3D(1,0,0),90));break;
                case 5:m.Rotate(new Quaternion(new Vector3D(1,0,0),-90));break;
            }
            return m;
        }
        static MultiLangString Caption(string text){
            var m=new MultiLangString();m.AddString(ISOCode.Language.L_zh_CN,text);return m;
        }
        static void Templates(StepResult result){
            // The EPLAN method operates on every part of a database. It must
            // only ever see this throwaway database containing a single part.
            using(var temp=new EdzWork()){
                string id="ZBT_"+Guid.NewGuid().ToString("N").Substring(0,12);
                string path=temp.At(id+".alk");
                var db=new MDPartsManagement().CreateDatabase(path);
                if(db==null)throw new IOException("创建功能模板临时库失败。");
                try{
                    if(!File.Exists(path) || !EdzPath.Names.Equals(db.Name.Split('|')[0],id))
                        throw new IOException("功能模板临时库标识不符。");
                    const string name="ZB_TEMP_TEMPLATE";
                    var part=db.AddPart(name,"1");
                    part.Properties[22145]=result.Work.At("schematic.ema");
                    db.CreateFunctionTemplatesFromMacro(false);
                    string xml=temp.At("template.xml");
                    db.ExportParts(xml,MDPartsDatabase.DataFormat.XML,db.GetPartVariants(name));
                    var template=EdzPath.Xml(new Payload(xml).Small()).Root.Element("part");
                    var entries=template.Elements("variant").Elements("functiontemplate").ToArray();
                    if(entries.Length==0)throw new InvalidDataException("二维宏没有可提取的功能模板。");
                    result.Pack.Article.Elements("variant").Single().Add(entries);
                }finally{db.Close();}
            }
        }
        static void AddPins(Component top,StepSpec spec,Rect3D box) {
            if(spec.Pins.Count==0)return;
            if(top.ConnectionPointPositions.Length!=0)throw new InvalidOperationException("导入实体已带有连接点，无法安全追加。");
            var inv=top.AbsoluteTransformation;inv.Invert();
            var bounds=Bounds(top);
            var low=inv.Transform(bounds.Location);
            var high=inv.Transform(new Point3D(bounds.X+bounds.SizeX,bounds.Y+bounds.SizeY,bounds.Z+bounds.SizeZ));
            var min=new Point3D(Math.Min(low.X,high.X),Math.Min(low.Y,high.Y),Math.Min(low.Z,high.Z));
            top.AreConnectionPointPositionsLocal=true;
            for(short i=0;i<spec.Pins.Count;i++){
                var pin=spec.Pins[i];
                if(pin.X<-.01 || pin.Y<-.01 || pin.Z<-.01 || pin.X>box.SizeX+.01 || pin.Y>box.SizeY+.01 || pin.Z>box.SizeZ+.01)
                    throw new InvalidDataException("接点 "+pin.Name+" 超出模型范围，请使用选定安装方向下的相对坐标。");
                var offset=inv.Transform(new Point3D(box.X+pin.X,box.Y+pin.Y,box.Z+pin.Z))-min;
                var vector=inv.Transform(new Vector3D(pin.U,pin.V,pin.W));vector.Normalize();
                var cp=top.AddConnectionPointPosition();cp.Name=pin.Name;
                cp.XPosition=offset.X;cp.YPosition=offset.Y;cp.ZPosition=offset.Z;
                cp.XVector=vector.X;cp.YVector=vector.Y;cp.ZVector=vector.Z;
                cp.DirectionOfConnectionPoint=new PointD3D(vector.X,vector.Y,vector.Z);
                top.StoreConnectionPointPosition(cp,i);
            }
            var actual=top.ConnectionPointPositions;
            if(actual.Length!=spec.Pins.Count)throw new InvalidDataException("宏连接点数量回读不符。");
            for(int i=0;i<actual.Length;i++) {
                var pin=spec.Pins[i];var point=actual[i];var world=top.AbsoluteTransformation;
                var pos=world.Transform(min+new Vector3D(point.XPosition,point.YPosition,point.ZPosition));
                var dir=world.Transform(new Vector3D(point.XVector,point.YVector,point.ZVector));
                if(point.Name!=pin.Name || (pos-new Point3D(box.X+pin.X,box.Y+pin.Y,box.Z+pin.Z)).Length>0.01 ||
                    (dir-new Vector3D(pin.U,pin.V,pin.W)).Length>1e-5)
                    throw new InvalidDataException("接点坐标或方向回读不符 "+pin.Name);
            }
        }
        static void Generate(Project p,StepSpec spec,string path,StepResult result,CancellationToken token,Action<string,int> report) {
            var space=new Import3D().STEP(p,spec.Step);
            if(space==null)throw new InvalidDataException("STEP 导入未生成布局空间。");
            var bodies=space.Children.ToArray();
            if(bodies.Length==0)throw new InvalidDataException("STEP 中没有实体。");
            result.Bodies=bodies.Length;
            report("核对安装方向与装配尺寸",48);
            token.ThrowIfCancellationRequested();
            var top=bodies.OfType<Component>().OrderByDescending(n=>{
                var b=Bounds(n);return b.SizeX*b.SizeY+b.SizeY*b.SizeZ+b.SizeX*b.SizeZ;
            }).FirstOrDefault();
            if(top==null)throw new InvalidDataException("没有可作为安装件的三维组件。");
            foreach(var body in bodies) {
                token.ThrowIfCancellationRequested();
                if(spec.Face!=0)body.AbsoluteTransformation=body.AbsoluteTransformation*Facing(spec.Face);
            }
            Rect3D bounds=Rect3D.Empty;
            foreach(var body in bodies)bounds.Union(Bounds(body));
            if(bounds.IsEmpty || bounds.SizeX<1e-5 || bounds.SizeY<1e-5 || bounds.SizeZ<1e-5)
                throw new InvalidDataException("模型没有有效的宽、高、深。");
            result.Width=bounds.SizeX;result.Height=bounds.SizeY;result.Depth=bounds.SizeZ;
            foreach(var child in bodies)if(child.ObjectIdentifier!=top.ObjectIdentifier)child.SetParent(top,true);
            if(space.Children.Count()!=1)throw new InvalidOperationException("多个实体未能组成单个设备。");
            var origin=spec.Anchor==0?new Point3D(bounds.X+bounds.SizeX/2,bounds.Y+bounds.SizeY/2,bounds.Z):bounds.Location;
            var inverse=top.AbsoluteTransformation;
            inverse.Invert();
            // EPLAN projects a user grip onto the placement plane, defaulting
            // to local Z=0. Define the selected back plane first, otherwise a
            // rotated solid can acquire a different grip when written to EMA.
            var local=inverse.Transform(origin);
            var normal=inverse.Transform(new Vector3D(0,0,-1));normal.Normalize();
            using(var area=new PlacementArea(normal,new PointD3D(local.X,local.Y,local.Z)))
                top.PlacementArea=area;
            var grip=Matrix3D.Identity;
            grip.Translate((Vector3D)origin);
            var handle=new HandleMate();
            handle.Create(Caption("安装基准"),grip*inverse);
            top.AddMatePersistent(handle);
            var grips=top.GetSourceMates(Mate.Enums.PlacementOptions.None).OfType<HandleMate>().ToArray();
            if(grips.Length!=1 || (grips[0].Transformation.Transform(new Point3D())-origin).Length>.01)
                throw new InvalidDataException("安装基准投影与所选背面不符。");
            AddPins(top,spec,bounds);
            report("生成三维窗口宏",65);
            token.ThrowIfCancellationRequested();
            using(var macro=new WindowMacro()){
                macro.Create(path,0,space.Children.ToArray(),true,
                    Caption(spec.Description==""?spec.Number:spec.Description),new PointD3D(origin.X,origin.Y,origin.Z));
                var saved=macro.ReferencePoint3D;
                if((new Point3D(saved.X,saved.Y,saved.Z)-origin).Length>.01)
                    throw new InvalidDataException("已生成宏的安装基准与预览设置不符。");
            }
            if(!File.Exists(path) || EdzArchive.Variants(path)!="10_0")throw new InvalidDataException("三维宏变体回读失败。");
        }
        internal static StepResult Build(StepSpec spec,CancellationToken token,Action<string,int> report) {
            token.ThrowIfCancellationRequested();
            spec.Validate();token.ThrowIfCancellationRequested();
            var tell=report;
            report=(message,percent)=>{
                if(tell!=null)tell(message,percent);
                token.ThrowIfCancellationRequested();
            };
            var result=new StepResult();
            try{
                report("创建临时基础项目",4);
                var path=result.Work.At("model.ema");
                using(var scratch=new EdzWork()){
                    string link=scratch.At("Model.elk");
                    var pm=new ProjectManager();
                    Project project;
                    using(new LockingStep())project=pm.CreateProject(link,spec.Template);
                    if(project==null)throw new IOException("无法创建临时基础项目。");
                    try {
                        if(!EdzPath.Names.Equals(Path.GetFullPath(project.ProjectLinkFilePath),link))
                            throw new InvalidOperationException("临时项目路径核对失败。");
                        token.ThrowIfCancellationRequested();
                        report("EPLAN 正在导入 STEP",20);
                        using(var safety=SafetyPoint.Create()){
                            try{Generate(project,spec,path,result,token,report);}
                            finally{safety.Rollback();}
                        }
                    }finally{using(new LockingStep())project.Close();}
                }
                token.ThrowIfCancellationRequested();
                report("渲染三维宏",80);
                try{result.Image=PreviewNative.Draw(path,"10_0");}
                catch(Exception e){result.Notice="渲染未完成 "+e.Message;}
                token.ThrowIfCancellationRequested();
                report("组装 EDZ 并检查连接点",94);
                result.Pack=spec.Assemble(path,result.Image,result.Width,result.Height,result.Depth,result.Work);
                if(spec.Schematic!="" && spec.ReadTemplates){
                    report("从二维宏提取功能模板",96);
                    try{Templates(result);}
                    catch(Exception e){result.Notice+="\r\n功能模板未提取  "+e.Message;}
                }
                var findings=Review.Check(result.Pack);
                foreach(var issue in findings.Where(x=>x.Group=="针脚对照" || x.Group=="功能模板"))
                    result.Notice+="\r\n"+issue.Message;
                var errors=findings.Where(f=>f.Blocking).ToArray();
                if(errors.Length!=0)throw new InvalidDataException(String.Join("；",errors.Select(e=>e.Message)));
                token.ThrowIfCancellationRequested();
                report("已生成预览",100);
                return result;
            }catch{result.Dispose();throw;}
        }
    }
}
