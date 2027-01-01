using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal sealed class PinData {
        internal string Name;
        internal double X,Y,Z,U,V,W;
        internal static List<PinData> Parse(string text){
            var result=new List<PinData>();
            var names=new HashSet<string>(EdzPath.Names);
            int line=0;
            foreach(string record in (text??"").Replace("\r","").Split('\n')){
                line++;
                if(String.IsNullOrWhiteSpace(record) || record.TrimStart().StartsWith("#",StringComparison.Ordinal))continue;
                var cols=record.Split(record.Contains("\t")?'\t':',').Select(x=>x.Trim()).ToArray();
                if(result.Count==0 && cols.Length==7 && cols[1].Equals("X",StringComparison.OrdinalIgnoreCase))continue;
                string issue="接点表第 "+line+" 行";
                if(cols.Length!=7 || cols[0]=="")throw new InvalidDataException(issue+" 需要点名和六个数值。");
                if(!names.Add(cols[0]))throw new InvalidDataException(issue+" 点名重复 "+cols[0]);
                Standard.Name(cols[0],"点名");
                var v=new double[6];
                for(int i=0;i<6;i++)if(!Review.Number(cols[i+1],out v[i]) || Math.Abs(v[i])>1000000)
                    throw new InvalidDataException(issue+" 第 "+(i+2)+" 列的数值无效。");
                var len=Math.Sqrt(v[3]*v[3]+v[4]*v[4]+v[5]*v[5]);
                if(len<1e-8)throw new InvalidDataException(issue+" 出线方向不能全为零。");
                result.Add(new PinData{Name=cols[0],X=v[0],Y=v[1],Z=v[2],U=v[3]/len,V=v[4]/len,W=v[5]/len});
            }
            if(result.Count>Int16.MaxValue)throw new InvalidDataException("连接点数超出平台限制。");
            return result;
        }
        internal XElement Xml(int index){
            return new XElement("terminalPosition",new XAttribute("pos",index),new XAttribute("name",Name),
                new XAttribute("xpos",X),new XAttribute("ypos",Y),new XAttribute("zpos",Z),
                new XAttribute("xdir",U),new XAttribute("ydir",V),new XAttribute("zdir",W),
                new XAttribute("direction",0),new XAttribute("level",0),new XAttribute("targetinfo",0));
        }
    }

    internal sealed class StepSpec {
        internal string Step="",Template="",Schematic="",Picture="",Number="",Order="",Model="",Maker="",Description="",Variant="1",Folder="ZB";
        internal List<PinData> Pins=new List<PinData>();
        internal bool ReadTemplates=true;
        internal int Face,Anchor;
        internal static string[] Faces={"−Z 面（原 XY 面）","+Z 面","−X 面","+X 面","−Y 面","+Y 面"};
        internal static string[] Anchors={"背面中心","背面左下角"};
        internal void Validate() {
            Standard.Name(Number,"部件编号");Standard.Name(Variant,"变型");
            EdzPath.Literal(Folder);
            if(Description.Contains(";"))throw new InvalidDataException("名称中请使用全角分号。");
            if(Face<0 || Face>=Faces.Length || Anchor<0 || Anchor>=Anchors.Length)throw new InvalidDataException("请选择安装面和基准点。");
            if(!File.Exists(Step) || !new[]{".stp",".step"}.Contains(Path.GetExtension(Step),EdzPath.Names))
                throw new InvalidDataException("请选择已有的 STEP 或 STP 文件。");
            if(!File.Exists(Template) || !Template.EndsWith(".zw9",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择本机的基础项目模板 .zw9。");
            if(Schematic!=""){
                if(!File.Exists(Schematic) || !Schematic.EndsWith(".ema",StringComparison.OrdinalIgnoreCase) ||
                    Review.MacroTypes(new Payload(Schematic)).All(v=>v.StartsWith("10_",StringComparison.Ordinal)))
                    throw new InvalidDataException("请选择有效的二维窗口宏。");
            }
            if(Picture!="" && (!File.Exists(Picture) || !Review.LooksLikePicture(new Payload(Picture).Small())))
                throw new InvalidDataException("请检查图片文件。");
        }
        static XDocument Records(XElement data){
            return new XDocument(new XElement("partsmanagement",new XAttribute("count",1),
                new XAttribute("length-unit","mm"),new XAttribute("weight-unit","kg"),
                new XAttribute("type","EPLAN.PartsManagement"),new XAttribute("build","2022.0"),data));
        }
        internal Package Assemble(string macro,byte[] rendered,double width,double height,double depth,EdzWork work){
            var items=new XElement("items");
            var group=new XElement("package",new XAttribute("type","part"),new XAttribute("key",Number),new XAttribute("name",Number),items);
            var package=new Package(new XElement("manifest",new XAttribute("version","2.0"),new XElement("packages",group)),group);
            string safe=ToolRules.FileName(Number),stem=ToolRules.FileName(Order==""?Number:Order);
            Func<string,string,string,string> add=(type,role,path)=>{
                var entry=new XElement("item",new XAttribute("type",type),new XAttribute("name",role),new XAttribute("locator",path));
                items.Add(entry);return EdzPath.Item(entry);
            };
            var part=new XElement("part",new XAttribute("P_ARTICLE_PARTNR",Number),new XAttribute("P_ARTICLE_PARTTYPE",1),
                new XAttribute("P_ARTICLE_TYPENR",Model),new XAttribute("P_ARTICLE_ORDERNR",Order),
                new XAttribute("P_ARTICLE_DESCR1","zh_CN@"+(Description==""?Number:Description)+";"),
                new XAttribute("P_ARTICLE_WIDTH",width),new XAttribute("P_ARTICLE_HEIGHT",height),new XAttribute("P_ARTICLE_DEPTH",depth),
                new XAttribute("P_ARTICLE_PRODUCTTOPGROUP",1),new XAttribute("P_ARTICLE_PRODUCTGROUP",0),
                new XAttribute("P_ARTICLE_PRODUCTSUBGROUP",0),new XAttribute("P_ARTICLE_CRAFT_ELECTRICAL",1),
                new XElement("variant",new XAttribute("P_ARTICLE_VARIANT",Variant)));
            package.Metadata.Add(add("partxml","part",safe+".part.xml"),Records(part));
            if(Maker!=""){
                part.SetAttributeValue("P_ARTICLE_MANUFACTURER",Maker);
                package.Metadata.Add(add("partxml","manufacturer",ToolRules.FileName(Maker)+".manufacturer.xml"),
                    Records(new XElement("address",new XAttribute("class",12),new XAttribute("P_PART_ADDRESS_SHORTNAME",Maker),
                    new XAttribute("P_PART_ADDRESS_LONGNAME",Maker),new XAttribute("P_PART_ADDRESS_NAME1",Maker))));
            }
            string three=Folder+"\\"+stem+"_3D.ema";
            part.SetAttributeValue("P_ARTICLE_MACRO",LibraryPaths.MacroPrefix+three);
            package.Files.Add(add("macro","graphicmacro",three),new Payload(macro));
            if(Schematic!="") {
                string two=Folder+"\\"+stem+"_2D.ema",local=work.At("schematic.ema");
                File.Copy(Schematic,local,false);
                part.SetAttributeValue("P_ARTICLE_GROUPSYMBOLMACRO",LibraryPaths.MacroPrefix+two);
                package.Files.Add(add("macro","groupsymbolmacro",two),new Payload(local));
            }
            if(Picture!="" || rendered!=null) {
                string pic=Folder+"\\"+safe+(Picture!=""?Path.GetExtension(Picture):".png");
                part.SetAttributeValue("P_ARTICLE_PICTUREFILE",@"$(MD_IMG)\"+pic);
                package.Files.Add(add("picture","picturefile",pic),new Payload(Picture!=""?new Payload(Picture).Small():rendered));
            }
            if(Pins.Count>0) {
                string pattern=Number+"_CP";
                part.SetAttributeValue("P_ARTICLE_REF_TERMINAL_NAME",pattern);
                var terminal=new XElement("terminal",new XAttribute("P_PART_TERMINAL_NAME",pattern),
                    new XAttribute("P_PART_TERMINAL_DIRECTION",0),Pins.Select((pin,index)=>pin.Xml(index)));
                package.Metadata.Add(add("partxml","connectionpoints",safe+".connectionpoints.xml"),Records(terminal));
            }
            return package;
        }
    }
}
