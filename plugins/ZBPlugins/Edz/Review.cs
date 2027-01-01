using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal sealed class Finding {
        internal string Part,Group,Message;
        internal bool Blocking;
        internal string[] Cells(){return new[]{Blocking?"错误":"复核",Part,Group,Message};}
    }
    internal static class Review {
        internal static readonly string[,] Links={
            {"groupsymbolmacro","P_ARTICLE_GROUPSYMBOLMACRO","2D 宏","$(MD_MACROS)"},
            {"graphicmacro","P_ARTICLE_MACRO","3D 宏","$(MD_MACROS)"},
            {"picturefile","P_ARTICLE_PICTUREFILE","图片","$(MD_IMG)"}
        };
        internal static bool Number(string raw,out double number){
            return Double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out number)
                && !Double.IsNaN(number) && !Double.IsInfinity(number);
        }
        internal static string[] MacroTypes(byte[] bytes){return MacroTypes(new Payload(bytes));}
        internal static string[] MacroTypes(Payload bytes) {
            var expected=new List<string>();
            var variants=new List<string>();
            using(var data=bytes.Open())
            using(var r=XmlReader.Create(data.Length>4*Archive.MB?(Stream)new MacroStream(data):data,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=1536L*Archive.MB})) {
                r.MoveToContent();
                if(r.LocalName!="EplanPxfRoot" || r.GetAttribute("Type")!="WindowMacro")
                    throw new InvalidDataException("不是 EPLAN 窗口宏。");
                r.Read();
                while(!r.EOF) {
                    if(r.NodeType!=XmlNodeType.Element){r.Read();continue;}
                    bool entry=r.LocalName=="EplPxfDirEntry";
                    if(!entry && !(r.LocalName=="MacroVariant" && r.Depth==1)){r.Read();continue;}
                    int type,id;
                    if(!Int32.TryParse(r.GetAttribute("MacroFuncType"),out type) || type<0 ||
                       !Int32.TryParse(r.GetAttribute("VariantId"),out id) || id<0)
                        throw new InvalidDataException("宏表达类型或变体无效。");
                    (entry?expected:variants).Add(type+"_"+id);
                    // Skip still checks XML well-formedness but doesn't build
                    // multi-megabyte string attributes for individual 3D solids.
                    r.Skip();
                }
            }
            if(variants.Count==0 || variants.Distinct().Count()!=variants.Count)
                throw new InvalidDataException("宏变体为空或重复。");
            if(expected.Count!=0 && (expected.Count!=variants.Count || !new HashSet<string>(expected).SetEquals(variants)))
                throw new InvalidDataException("目录中的宏变体与实际数据不一致。");
            return variants.ToArray();
        }
        internal static List<Finding> Check(Package pack){
            var findings=new List<Finding>();
            string current=pack.Number;
            Action<bool,string,string> flag=(bad,group,note)=>findings.Add(new Finding{Blocking=bad,Part=current,Group=group,Message=note});
            foreach(string problem in pack.Errors)flag(true,"清单",problem);
            foreach(string warning in pack.Warnings)flag(false,"清单",warning);
            foreach(var group in pack.Articles) {
                current=Parts.Key(group);
                XElement part;
                try{part=pack.Part(group);}catch(Exception e){flag(true,"部件",e.Message);continue;}
                Func<string,string> read=key=>Parts.Field(part,key);
                var ids=Parts.Variants(part);
                if(ids.Length==0 || ids.Any(String.IsNullOrWhiteSpace) || ids.Distinct(EdzPath.Names).Count()!=ids.Length)
                    flag(true,"变型","变型缺失或编号重复。");
                if(read("P_ARTICLE_ORDERNR")=="")flag(false,"订货号","未填写订货号，按部件编号识别。");
                if(read("P_ARTICLE_DISCONTINUED")=="1" || Regex.IsMatch(read("P_ARTICLE_DESCR1"),"禁用|停产|禁止使用|废止"))
                    flag(false,"选型","存在停产或限制使用标记，请查受控物料表。");
                if(!part.Descendants("functiontemplate").Any())flag(false,"功能模板","无功能模板，需确认电气用途。");
                if(Regex.IsMatch(read("P_ARTICLE_MACRO"),@"\S")){
                    var missing=new List<string>();
                    foreach(var dimension in new[]{"WIDTH","HEIGHT","DEPTH"}){
                        double mm;
                        if(!Number(read("P_ARTICLE_"+dimension),out mm) || mm<=0)missing.Add(dimension);
                    }
                    if(missing.Count>0)flag(false,"安装尺寸","未填写有效的 "+String.Join(" / ",missing));
                }
                for(int i=0;i<Links.GetLength(0);i++) {
                    string field=read(Links[i,1]).Replace('/','\\'),label=Links[i,2];
                    var items=Parts.Items(group).Where(x=>Parts.Field(x,"name")==Links[i,0]).ToArray();
                    if(items.Length>1){flag(true,label,"同一部件的引用不唯一。");continue;}
                    if(items.Length==0) {
                        if(field!="")flag(true,label,"属性已引用文件，但包清单未关联 "+field);
                        else if(i!=1 || read("P_ARTICLE_DOES_NOT_NEED_3D_MACRO")!="1")flag(false,label,"未配置，请按使用场景确认。");
                        continue;
                    }
                    var locator=Parts.Field(items[0],"locator").Replace('/','\\');
                    if(field.Length==0)flag(false,label,"包中有文件，部件属性为空。");
                    else if(!EdzPath.Names.Equals(field,Links[i,3]+"\\"+locator) && !EdzPath.Names.Equals(field,locator))
                        flag(false,label,"路径与资源不一致，建议先标准化。"+field+" → "+locator);
                    Payload data;
                    if(!pack.Files.TryGetValue(EdzPath.Item(items[0]),out data)){flag(true,label,"缺少资源 "+locator);continue;}
                    if(i<2) {
                        if(!locator.EndsWith(".ema",StringComparison.OrdinalIgnoreCase)) {
                            flag(false,label,"非 EMA 格式，仅核对文件存在性。");continue;
                        }
                        try {
                            var types=pack.MacroTypes(data);
                            if(i==1 && !types.Any(t=>t.StartsWith("10_",StringComparison.Ordinal)))
                                flag(true,label,"缺少三维安装表达类型。");
                            if(i==0 && types.All(t=>t.StartsWith("10_",StringComparison.Ordinal)))
                                flag(true,label,"只有三维表达类型。");
                        }catch(OperationCanceledException){throw;}
                        catch(Exception ex){flag(true,label,locator+"  "+ex.Message);}
                    } else if(data.Length>32*Archive.MB || !LooksLikePicture(data.Small()))flag(false,label,"图片过大或格式无法识别 "+locator);
                }
                string drill=read("P_ARTICLE_REF_CONSTRUCTION_NAME");
                if(drill!="" && !pack.Metadata.Values.SelectMany(x=>x.Descendants("construction"))
                    .Any(x=>Parts.Field(x,"P_PART_CONSTRUCTION_NAME")==drill))flag(pack.Items.Any(n=>Parts.Field(n,"name")=="construction" && n.Parent.Parent==group),"开孔","包内未找到引用的开孔图样 "+drill);
                string cp=read("P_ARTICLE_REF_TERMINAL_NAME");
                if(cp=="") {
                    if(read("P_ARTICLE_MACRO")!="")flag(false,"连接点","未引用独立图样，请核对宏内局部接点。");
                    continue;
                }
                var patterns=pack.Metadata.Values.SelectMany(d=>d.Descendants("terminal"))
                    .Where(t=>Parts.Field(t,"P_PART_TERMINAL_NAME")==cp).ToArray();
                if(patterns.Length!=1){flag(patterns.Length>1 || Parts.Items(group).Any(n=>Parts.Field(n,"name")=="connectionpoints"),"连接点","图样缺失或重名 "+cp);continue;}
                var points=patterns[0].Elements("terminalPosition").ToArray();
                if(points.Length==0)flag(false,"连接点","图样无坐标位置 "+cp);
                var pins=new HashSet<string>(EdzPath.Names);
                foreach(var node in points) {
                    var name=Parts.Field(node,"name");
                    if(name=="")flag(false,"连接点","存在未命名接点。");
                    else if(!pins.Add(name))flag(false,"连接点","重名接点，核对插头、层和接线侧 "+name);
                    double length=0;
                    bool known=true;
                    foreach(string axis in new[]{"x","y","z"}) {
                        double v;
                        if(!Number(Parts.Field(node,axis+"pos"),out v))flag(false,"连接点",name+" 的 "+axis+" 坐标不完整。");
                        if(!Number(Parts.Field(node,axis+"dir"),out v))known=false;
                        else length+=v*v;
                    }
                    if(!known || length<1e-10)flag(false,"出线方向",name+" 未给出非零出线矢量。");
                }
                var planned=part.Descendants("functiontemplate").SelectMany(f=>Parts.Field(f,"connectionDesignation")
                    .Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)).Distinct(EdzPath.Names);
                var unmatched=planned.Where(n=>!pins.Contains(n)).ToArray();
                if(unmatched.Length>0)flag(false,"针脚对照","功能模板中有 "+unmatched.Length+" 个点名未在图样中直接匹配 "+String.Join("、",unmatched.Take(12)));
            }
            return findings;
        }
        internal static bool LooksLikePicture(byte[] b) {
            return b.Length>12 && ((b[0]==0x89 && b[1]=='P' && b[2]=='N' && b[3]=='G') ||
                (b[0]==0xff && b[1]==0xd8) || (b[0]=='B' && b[1]=='M') ||
                (b[0]=='G' && b[1]=='I' && b[2]=='F') || (b[0]=='I' && b[1]=='I') || (b[0]=='M' && b[1]=='M'));
        }
    }

    internal sealed class Change {
        internal string Category,Item,Before,After;
        internal string[] Cells(){return new[]{Category,Item,Before,After};}
    }

    internal static class Compare {
        static void Describe(XElement node,string path,IDictionary<string,string> fields) {
            foreach(var attr in node.Attributes())fields[path+" / "+attr.Name]=attr.Value;
            if(!node.HasElements && !String.IsNullOrWhiteSpace(node.Value))fields[path+" / 文本"]=node.Value;
            var counts=new Dictionary<string,int>();
            foreach(var sub in node.Elements()){
                string key=sub.Name.LocalName;
                string index=new[]{"P_ARTICLE_VARIANT","pos","name","partnr"}.Select(n=>(string)sub.Attribute(n))
                    .FirstOrDefault(v=>!String.IsNullOrEmpty(v));
                if(index!=null)key+="["+index+"]";
                int count;
                counts.TryGetValue(key,out count);counts[key]=count+1;
                Describe(sub,path+" / "+key+(count>0?" #"+(count+1):""),fields);
            }
        }
        static SortedDictionary<string,string> Describe(Package p) {
            var fields=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(var group in p.Groups){
                string caption=group==p.Main?"主件":Parts.Kind(group)+" ["+Parts.Key(group)+"]";
                var counts=new Dictionary<string,int>();
                foreach(var item in Parts.Items(group)){
                    var role=Parts.Field(item,"name");
                    int seq;counts.TryGetValue(role,out seq);counts[role]=seq+1;
                    string key=caption+" / "+role+(seq>0?" #"+(seq+1):"");
                    var name=EdzPath.Item(item);
                    fields[key+" / 文件"]=name;
                    XDocument md;Payload bytes;
                    if(p.Metadata.TryGetValue(name,out md))Describe(md.Root,key,fields);
                    else if(p.Files.TryGetValue(name,out bytes)){
                        fields[key+" / SHA-256"]=bytes.Digest();
                        if(name.EndsWith(".ema",StringComparison.OrdinalIgnoreCase)){
                            try{fields[key+" / 表达类型_变体"]=String.Join(", ",p.MacroTypes(bytes));}
                            catch(OperationCanceledException){throw;}
                            catch(Exception ex){fields[key+" / 宏检查"]=ex.Message;}
                        }
                    }else fields[key+" / 状态"]="缺失";
                }
            }
            return fields;
        }
        internal static List<Change> Difference(Package left,Package right){
            var a=Describe(left);var b=Describe(right);
            var rows=new List<Change>();
            foreach(var key in a.Keys.Union(b.Keys).OrderBy(x=>x,StringComparer.Ordinal)) {
                string before,after;
                bool had=a.TryGetValue(key,out before),has=b.TryGetValue(key,out after);
                if(before==after)continue;
                rows.Add(new Change{Category=!had?"新增":!has?"移除":"变化",Item=key,Before=before??"",After=after??""});
            }
            return rows;
        }
    }
}
