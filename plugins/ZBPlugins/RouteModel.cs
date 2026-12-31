using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media.Media3D;

namespace ZBPlugins.Wiring {
    internal sealed partial class RouteScene {
        internal readonly Dictionary<long,ModelPart> Parts=new Dictionary<long,ModelPart>();
        internal readonly HashSet<long> Enclosures=new HashSet<long>();
        internal Func<Action<string,int>,RouteModel> LoadModel;
    }

    // Value snapshots only. The owning device may consist of hundreds of
    // separate solids, each with its own local origin, orientation and colors.
    internal sealed class ModelPart {
        internal long Owner;
        internal Matrix3D World;
        internal Body Solid;
    }
    internal struct ModelVertex {
        internal readonly float X,Y,Z;
        internal ModelVertex(Point3D p) {X=(float)p.X;Y=(float)p.Y;Z=(float)p.Z;}
    }
    internal sealed class ModelMesh {
        internal long Owner;
        internal int Color;
        internal ModelVertex[] Points;
        internal int[] Triangles;
        internal XYZ Min,Max;
    }
    internal sealed class RouteModel {
        internal readonly List<ModelMesh> Meshes=new List<ModelMesh>();
        internal int TriangleCount {get{return Meshes.Sum(m=>m.Triangles.Length/3);}}
        internal int Objects;
    }

    // This is the narrow subset written by EPLAN Export3D, not a general
    // VRML viewer. FacePoints alone loses tessellation (including holes).
    // WRI associates each DEF with a real placement. Apply that placement's
    // precise SDK matrix once, avoiding rounded nested VRML rotations.
    internal sealed class ModelReader {
        readonly Dictionary<string,ModelPart> objects=new Dictionary<string,ModelPart>();
        readonly RouteModel model=new RouteModel();
        readonly HashSet<ModelPart> seen=new HashSet<ModelPart>();
        readonly byte[] buffer=new byte[65536];
        readonly StringBuilder text=new StringBuilder(64);
        readonly Stream input;
        readonly Action<int> progress;
        readonly long length;
        int offset,used,c,reported=-1;
        ModelReader(Stream stream,Action<int> report) {
            input=stream;progress=report;length=stream.Length;Next();
        }
        void Refill() {
            // Position counts consumed bytes only once the previous block
            // is exhausted. Reserve 100% for a successfully validated model.
            if(progress!=null && length>0) {
                int percent=(int)(input.Position*100/length);
                if(percent>reported && percent<100)progress(reported=percent);
            }
            used=input.Read(buffer,0,buffer.Length);offset=0;
        }
        void Next() {
            if(offset==used) {
                Refill();
                if(used==0){c=-1;return;}
            }
            c=buffer[offset++];
        }
        void Skip() {
            while(c>=0 && (c<=32 || c==',' || c=='#')) {
                if(c=='#')while(c>=0 && c!='\n')Next();
                else Next();
            }
        }
        static InvalidDataException Bad(){return new InvalidDataException("布局空间的模型数据不完整或格式不受支持。");}
        string Token() {
            Skip();
            if(c<0)return null;
            if(c=='"') {
                Next();
                while(c!='"' && c>=0){if(c=='\\')Next();Next();}
                if(c<0)throw Bad();
                Next();return "\"";
            }
            if(c=='[' || c==']' || c=='{' || c=='}') {
                char ch=(char)c;Next();return ch.ToString();
            }
            text.Clear();
            while(c>32 && c!=',' && c!='[' && c!=']' && c!='{' && c!='}') {
                if(text.Length>=256)throw Bad();
                text.Append((char)c);Next();
            }
            return text.ToString();
        }
        int Integer() {
            Skip();
            bool negative=c=='-';
            if(negative || c=='+')Next();
            if(c<'0' || c>'9')throw Bad();
            int value=0;
            do {value=checked(value*10+(c-'0'));Next();}while(c>='0' && c<='9');
            return negative?-value:value;
        }
        double Number() {
            Skip();
            bool negative=c=='-';
            if(negative || c=='+')Next();
            double value=0,divisor=1;
            bool digit=false;
            while(c>='0' && c<='9'){value=value*10+c-'0';Next();digit=true;}
            if(c=='.') {
                Next();
                while(c>='0' && c<='9'){value=value*10+c-'0';divisor*=10;Next();digit=true;}
            }
            if(!digit)throw Bad();
            value/=divisor;
            if(c=='e' || c=='E'){Next();value*=Math.Pow(10,Integer());}
            if(Double.IsNaN(value) || Double.IsInfinity(value))throw Bad();
            return negative?-value:value;
        }
        int Channel(){return Math.Max(0,Math.Min(255,(int)Math.Round(Number()*255)));}
        void SkipBlock() {
            if(Token()!="{")throw Bad();
            int depth=1;
            while(depth>0) {
                if(c<0)throw Bad();
                if(c=='{')depth++;
                if(c=='}')depth--;
                Next();
            }
        }
        void Face(ModelPart part,int color) {
            if(Token()!="{")throw Bad();
            var vertices=new List<ModelVertex>();
            var indices=new List<int>();
            var matrix=part.World;
            var bounds=Rect3D.Empty;
            int depth=1;
            while(depth!=0) {
                string token=Token();
                if(token==null)throw Bad();
                if(token=="{")depth++;
                else if(token=="}")depth--;
                else if(token=="point") {
                    if(Token()!="[")throw Bad();
                    for(Skip();c!=']';Skip()) {
                        var world=matrix.Transform(new Point3D(Number(),Number(),Number()));
                        vertices.Add(new ModelVertex(world));bounds.Union(world);
                    }
                    Next();
                }else if(token=="coordIndex") {
                    if(Token()!="[")throw Bad();
                    int first=-1,previous=-1;
                    for(Skip();c!=']';Skip()) {
                        int index=Integer();
                        if(index==-1){first=previous=-1;continue;}
                        if(index<0 || index>=vertices.Count)throw Bad();
                        if(first<0)first=index;
                        else {
                            if(previous>=0){indices.Add(first);indices.Add(previous);indices.Add(index);}
                            previous=index;
                        }
                    }
                    Next();
                }
            }
            if(indices.Count==0)return;
            model.Meshes.Add(new ModelMesh{Owner=part.Owner,Points=vertices.ToArray(),Triangles=indices.ToArray(),
                Color=color,Min=new XYZ(bounds.X,bounds.Y,bounds.Z),
                Max=new XYZ(bounds.X+bounds.SizeX,bounds.Y+bounds.SizeY,bounds.Z+bounds.SizeZ)});
            seen.Add(part);
        }
        RouteModel Read() {
            var stack=new Stack<ModelPart>();
            int color=0;
            ModelPart current=null,next=null;
            bool definition=false;
            string token;
            while((token=Token())!=null) {
                switch(token) {
                    case "DEF":
                        objects.TryGetValue(Token(),out next);
                        definition=true;
                        break;
                    case "{":stack.Push(current);if(definition)current=next;definition=false;break;
                    case "}":if(stack.Count==0)throw Bad();current=stack.Pop();break;
                    case "Shape":color=0xaaaaaa;break;
                    case "diffuseColor":color=(Channel()<<16)|(Channel()<<8)|Channel();break;
                    case "IndexedLineSet":SkipBlock();break;
                    case "IndexedFaceSet":
                        if(current==null)SkipBlock();
                        else Face(current,color);
                        break;
                }
            }
            if(stack.Count!=0 || model.Meshes.Count==0)throw Bad();
            model.Objects=seen.Count;
            return model;
        }
        internal static RouteModel Load(string directory,IDictionary<long,ModelPart> placements,Action<int> progress=null) {
            string path=Directory.EnumerateFiles(directory,"*.wrl").SingleOrDefault();
            if(path==null || !File.Exists(Path.ChangeExtension(path,".wri")))
                throw new InvalidDataException("EPLAN 未导出模型或部件索引，请检查 3D 导出许可。");
            using(var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan)) {
                var reader=new ModelReader(source,progress);
                foreach(var row in File.ReadLines(Path.ChangeExtension(path,".wri"))) {
                    var fields=row.Split('\t');
                    if(fields.Length<2)continue;
                    var id=fields.Last().Trim().Split('/');
                    long key;ModelPart part;
                    if(id.Length==4 && Int64.TryParse(id[2],NumberStyles.Integer,CultureInfo.InvariantCulture,out key) &&
                        placements.TryGetValue(key,out part))reader.objects[fields[0]]=part;
                }
                var result=reader.Read();
                if(progress!=null)progress(100);
                return result;
            }
        }
    }
}
