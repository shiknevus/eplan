using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal sealed class Supplement {
        readonly Dictionary<string,XElement> patterns=new Dictionary<string,XElement>(StringComparer.Ordinal);
        readonly XAttribute[] header;
        internal int Count {get{return patterns.Count;}}
        internal Supplement(string file) {
            if(new FileInfo(file).Length>32*Archive.MB)throw new InvalidDataException("图样 XML 超过 32 MB。");
            var root=EdzPath.Xml(File.ReadAllBytes(file),32).Root;
            if(root==null || (root.Name!="partsmanagement" && root.Name!="patterns"))throw new InvalidDataException("需要 EPLAN 部件图样 XML。");
            if(root.Name=="partsmanagement")header=root.Attributes().Where(a=>a.Name!="database" && a.Name!="count").ToArray();
            foreach(var n in root.Elements().Where(x=>x.Name=="terminal" || x.Name=="construction")){
                bool cp=n.Name=="terminal";
                string name=Parts.Field(n,cp?"P_PART_TERMINAL_NAME":"P_PART_CONSTRUCTION_NAME");
                if(name=="" || (cp && !n.Elements("terminalPosition").Any()))
                    throw new InvalidDataException("补充图样没有名称或连接点位置。");
                string key=n.Name+"\t"+name;
                if(patterns.ContainsKey(key))throw new InvalidDataException("补充图样重名 "+name);
                patterns.Add(key,n);
            }
            if(patterns.Count==0)throw new InvalidDataException("未找到连接点或开孔图样。");
        }
        internal void Apply(Package package,bool cp) {
            string kind=cp?"connectionpoints":"construction";
            string property=cp?"P_PART_TERMINAL_NAME":"P_PART_CONSTRUCTION_NAME";
            string element=cp?"terminal":"construction";
            string name=package.Field(cp?"P_ARTICLE_REF_TERMINAL_NAME":"P_ARTICLE_REF_CONSTRUCTION_NAME");
            XElement node;
            if(name=="" || package.ItemsNamed(kind).Any() || !patterns.TryGetValue(element+"\t"+name,out node))return;
            if(package.Metadata.Values.Any(d=>d.Descendants(element).Any(x=>Parts.Field(x,property)==name)))return;
            string path=EdzPath.Leaf(ToolRules.FileName(name)+"."+kind+".xml");
            var item=new XElement("item",new XAttribute("type","partxml"),new XAttribute("name",kind),new XAttribute("locator",path));
            var attrs=header??package.Article.Parent.Attributes().Where(a=>a.Name!="database" && a.Name!="count").ToArray();
            package.Metadata.Add(EdzPath.Item(item),new XDocument(new XElement("partsmanagement",attrs,new XAttribute("count",1),node)));
            if(cp)package.Main.Element("items").Add(item);
            else package.Main.Parent.Add(new XElement("package",new XAttribute("type",kind),new XAttribute("key",name),
                new XAttribute("name",name),new XElement("items",item)));
            package.Warnings.Add("已补充"+(cp?"连接点":"开孔")+"图样，请核实版本 "+name);
        }
    }

    internal sealed class Standard {
        internal readonly PartRow Row;
        internal string Number,Order,Model,Description,Group="",Stem="",Folder="ZB";
        internal bool Rename=true;
        internal Supplement Extra;
        internal Standard(PartRow row) {
            Row=row;Number=row.Number;Order=row.Order;Model=row.Type;Description=row.Description;
        }
        internal string BaseName {
            get{return EdzPath.Leaf(Stem!=""?Stem:ToolRules.FileName(Order!=""?Order:Number));}
        }
        internal static void Name(string value,string caption) {
            if(String.IsNullOrWhiteSpace(value) || value!=value.Trim() || value.Any(Char.IsControl))
                throw new InvalidDataException(caption+" 不能为空、带首尾空格或包含控制符。");
            XmlConvert.VerifyXmlChars(value);
        }
        internal static void Validate(IEnumerable<Standard> edits) {
            var numbers=new HashSet<string>(EdzPath.Names);
            var roots=new HashSet<string>(EdzPath.Names);
            foreach(var edit in edits){
                Name(edit.Number,"部件编号");
                if(!numbers.Add(edit.Number))throw new InvalidDataException("目标部件编号重复 "+edit.Number+"，请只选择一个版本。");
                foreach(var field in new[]{edit.Order,edit.Model,edit.Description,edit.Group})
                    if(field!="" && field.Any(Char.IsControl))throw new InvalidDataException("字段包含控制符 "+edit.Number);
                if(!edit.Rename)continue;
                var name=EdzPath.Literal(edit.Folder)+"\\"+edit.BaseName;
                if(!roots.Add(name))throw new InvalidDataException("资源名冲突 "+name+"，请分别指定宏基名，例如加颜色后缀。");
            }
        }
        static string Chinese(string value,string text) {
            if(text.IndexOf(';')>=0)throw new InvalidDataException("中文名称中请使用全角分号。");
            var parts=(value??"").Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries)
                .Where(x=>x.Length>5 && x[5]=='@' && !x.StartsWith("zh_CN@",StringComparison.OrdinalIgnoreCase)).ToList();
            parts.Insert(0,"zh_CN@"+text);
            return String.Join(";",parts)+";";
        }
        internal void Apply(Package p) {
            Validate(new[]{this});
            if(Row.Number!=p.Number)throw new InvalidDataException("待标准化的源部件已变更。");
            var article=p.Article;
            if(Number!=Row.Number) {
                if(p.Articles.Skip(1).Any() || p.Metadata.Values.Any(d=>d.Descendants().Attributes("partnr")
                    .Any(a=>EdzPath.Names.Equals(a.Value,p.Number))))
                    throw new InvalidDataException("存在关联部件或内部编号引用，请保留原部件编号。");
                var old=Parts.PartPath(p.Main);
                var md=p.Metadata[old];
                var resource=p.ItemsNamed("part").Single();
                var locator=EdzPath.Leaf(ToolRules.FileName(Number)+".part.xml");
                resource.SetAttributeValue("locator",locator);
                p.Metadata.Remove(old);p.Metadata.Add(EdzPath.Item(resource),md);
                p.Main.SetAttributeValue("key",Number);p.Main.SetAttributeValue("name",Number);
                article.SetAttributeValue("P_ARTICLE_PARTNR",Number);
            }
            if(Order!="" && Order!=Row.Order)article.SetAttributeValue("P_ARTICLE_ORDERNR",Order);
            if(Model!="" && Model!=Row.Type)article.SetAttributeValue("P_ARTICLE_TYPENR",Model);
            if(Description!="" && Description!=Row.Description)
                article.SetAttributeValue("P_ARTICLE_DESCR1",Chinese(Parts.Field(article,"P_ARTICLE_DESCR1"),Description));
            if(Group!="")article.SetAttributeValue("P_ARTICLE_GROUPNUMBER",Group);
            if(Extra!=null){Extra.Apply(p,true);Extra.Apply(p,false);}
            if(!Rename)return;
            for(int i=0;i<Review.Links.GetLength(0);i++){
                string role=Review.Links[i,0];
                var entries=p.ItemsNamed(role).ToArray();
                if(entries.Length==0)continue;
                if(entries.Length>1)throw new InvalidDataException("多项资源指向同一属性 "+role);
                var item=entries[0];
                var old=EdzPath.Item(item);
                string ext=Path.GetExtension(old);
                string stem=i==2?ToolRules.FileName(Number):BaseName+(i==0?"_2D":"_3D");
                string locator=EdzPath.Literal(Folder+"\\"+stem+ext);
                var previous=p.Files[old];
                item.SetAttributeValue("locator",locator);
                var dest=EdzPath.Item(item);
                if(!EdzPath.Names.Equals(old,dest)){
                    Payload collision;
                    if(p.Files.TryGetValue(dest,out collision) && collision.Digest()!=previous.Digest())
                        throw new InvalidDataException("目标资源重名 "+dest);
                    p.Files[dest]=previous;
                    // A linked part may still refer to the original file.
                    if(!p.Items.Any(x=>EdzPath.Names.Equals(EdzPath.Item(x),old)))p.Files.Remove(old);
                }
                article.SetAttributeValue(Review.Links[i,1],Review.Links[i,3]+"\\"+locator);
            }
        }
    }
}
