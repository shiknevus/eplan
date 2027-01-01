using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    // Whole-catalogue triage reads two directories and manifests. The separate
    // selected-part comparison decodes XML and hashes the actual payload bytes.
    internal static class ArchiveCompare {
        internal static readonly string[] Columns={"结果","类别","编号或包内路径","A","B","关联编号"};
        sealed class Item {
            internal string Group,Name,Value,Owner="",Warning="";
        }
        static Dictionary<string,Item> Map(string file,CancellationToken ct){
            var archive=new Archive(file);
            var manifest=archive.Manifest();
            var result=new Dictionary<string,Item>(EdzPath.Names);
            var owners=new Dictionary<string,HashSet<string>>(EdzPath.Names);
            foreach(var group in manifest.Root.Element("packages").Elements("package")){
                ct.ThrowIfCancellationRequested();
                string category=Parts.Kind(group),number=Parts.Key(group),key="GROUP\t"+category+"\t"+number;
                var entry=new Item{Group=category=="part"?"部件":category,Name=number,Owner=number};
                if(result.ContainsKey(key)){result[key].Warning="清单编号重复";continue;}
                result.Add(key,entry);
                var links=new List<string>();
                foreach(var item in Parts.Items(group)){
                    string name;
                    try{name=EdzPath.Item(item);}catch(Exception ex){entry.Warning=ex.Message;continue;}
                    HashSet<string> list;
                    if(!owners.TryGetValue(name,out list))owners.Add(name,list=new HashSet<string>(EdzPath.Names));
                    list.Add(number);
                    links.Add(Parts.Field(item,"name")+"    "+name);
                    if(!archive.Contains(name))entry.Warning="资源缺失或重名 "+name;
                }
                entry.Value=Parts.Field(group,"name")+"\r\n"+String.Join("\r\n",links.OrderBy(x=>x,EdzPath.Names));
            }
            foreach(var f in archive.Entries){
                ct.ThrowIfCancellationRequested();
                if(EdzPath.Names.Equals(f.Name,"manifest.xml") || f.Name.EndsWith("\\",StringComparison.Ordinal))continue;
                HashSet<string> related;
                var entry=new Item{Group="文件",Name=f.Name,Value=f.Size+" B    CRC32 "+(f.Checksum.HasValue?f.Checksum.Value.ToString("X8"):"—")};
                if(owners.TryGetValue(f.Name,out related))entry.Owner=String.Join(" / ",related.Take(12))+(related.Count>12?" …":"");
                if(!archive.Contains(f.Name) || f.Encrypted || f.Size<0 || (f.Size>0 && !f.Checksum.HasValue))entry.Warning="重名、加密或校验值不可用";
                result.Add("FILE\t"+f.Name,entry);
            }
            return result;
        }
        internal static List<string[]> Difference(string a,string b,CancellationToken ct,Action<string,int> report=null){
            if(EdzPath.Names.Equals(Path.GetFullPath(a),Path.GetFullPath(b)))throw new InvalidDataException("请选择两个不同的 EDZ 文件。");
            return EdzArchive.WithCancellation(()=>ct.IsCancellationRequested,()=>{
                using(var one=new FileStream(a,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var two=new FileStream(b,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    if(report!=null)report("读取 A 的清单及资源目录",5);
                    var left=Map(a,ct);
                    if(report!=null)report("读取 B 的清单及资源目录",43);
                    var right=Map(b,ct);
                    if(report!=null)report("比较编号、清单引用、大小与 CRC32",84);
                    var lines=new List<string[]>();
                    foreach(string key in left.Keys.Union(right.Keys,EdzPath.Names)){
                        ct.ThrowIfCancellationRequested();
                        Item x,y;
                        left.TryGetValue(key,out x);right.TryGetValue(key,out y);
                        string before=x==null?"":x.Value,after=y==null?"":y.Value;
                        var record=y??x;
                        string change=x==null?"新增":y==null?"移除":before!=after || x.Name!=y.Name?"变化":"";
                        if(x!=null && x.Warning!=""){before=x.Warning+"\r\n"+before;if(change=="")change="复核";}
                        if(y!=null && y.Warning!=""){after=y.Warning+"\r\n"+after;if(change=="")change="复核";}
                        if(change!="")lines.Add(new[]{change,record.Group,record.Name,before,after,record.Owner});
                    }
                    return lines;
                }
            });
        }
    }
}
