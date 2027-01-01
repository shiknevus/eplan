using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins.Electrical {
    // The reader never starts Excel, recalculates a formula, follows an
    // external relationship or writes to the source document.
    internal sealed class InputSheet {
        internal readonly string Name;
        internal readonly SortedDictionary<int,Dictionary<int,string>> Rows=new SortedDictionary<int,Dictionary<int,string>>();
        internal readonly List<string> Notes=new List<string>();
        int count;
        internal InputSheet(string name){Name=name;}
        internal void Set(int row,int column,string value){
            if(String.IsNullOrWhiteSpace(value))return;
            if(row<=0 || column<=0 || row>1048576 || column>16384 || ++count>350000 || value.Length>32767)
                throw new InvalidDataException(Name+" 数据规模或单元格内容超过限制，请拆分后导入。");
            Dictionary<int,string> line;
            if(!Rows.TryGetValue(row,out line))Rows.Add(row,line=new Dictionary<int,string>());
            line[column]=value.Trim();
        }
        internal string Get(int row,int col){
            Dictionary<int,string> line;string s;
            return Rows.TryGetValue(row,out line) && line.TryGetValue(col,out s)?s:"";
        }
        internal static string Column(int column){
            string s="";
            while(column>0){column--;s=(char)('A'+column%26)+s;column/=26;}
            return s;
        }
    }

    internal static class ScheduleReader {
        const long Limit=32*1024*1024;
        static Exception Error(string why){return new InvalidDataException("接口表读取失败。"+why);}
        internal static IEnumerable<InputSheet> Read(string file,Action check=null){
            string ext=Path.GetExtension(file).ToLowerInvariant();
            using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(s.Length>Limit)throw Error("文件大于 32 MB，请拆分为多个工作簿。");
                if(ext==".xlsx"){
                    using(var zip=new ZipArchive(s,ZipArchiveMode.Read)){
                        if(zip.Entries.Count>10000 || zip.Entries.Where(e=>e.FullName.EndsWith(".xml")).Sum(e=>e.Length)>4*Limit)
                            throw Error("工作簿内容过大，请另存需要的工作表。");
                        var doc=Xml(zip,"xl/workbook.xml");
                        var rel=Xml(zip,"xl/_rels/workbook.xml.rels");
                        var targets=All(rel,"Relationship").Where(r=>(string)r.Attribute("TargetMode")!="External" &&
                            ((string)r.Attribute("Type")??"").EndsWith("/worksheet",StringComparison.Ordinal))
                            .ToDictionary(x=>(string)x.Attribute("Id"),x=>(string)x.Attribute("Target"));
                        var text=zip.GetEntry("xl/sharedStrings.xml")==null?new string[0]:
                            All(Xml(zip,"xl/sharedStrings.xml"),"si").Select(Content).ToArray();
                        var formats=Formats(zip);
                        foreach(var el in All(doc,"sheet")){
                            if(check!=null)check();
                            var id=el.Attributes().FirstOrDefault(a=>a.Name.LocalName=="id");
                            string path;
                            if(id==null || !targets.TryGetValue(id.Value,out path))continue;
                            if(String.IsNullOrEmpty(path) || path.Contains(":") || path.Contains("..") || path.Contains("\\"))
                                throw Error("无效的工作表路径。");
                            path=path.StartsWith("/")?path.Substring(1):"xl/"+path;
                            var sheet=new InputSheet((string)el.Attribute("name")??path);
                            if(((string)el.Attribute("state")??"visible")!="visible")sheet.Notes.Add("包含隐藏的工作表");
                            Fill(sheet,Xml(zip,path),text,formats,check);
                            yield return sheet;
                        }
                    }
                }else if(ext==".tsv" || ext==".csv"){
                    string data;
                    using(var reader=new StreamReader(s,new UTF8Encoding(false,true),true,4096,true)){
                        try{data=reader.ReadToEnd();}
                        catch(DecoderFallbackException){
                            s.Position=0;
                            using(var other=new StreamReader(s,Encoding.GetEncoding(936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback)))
                                data=other.ReadToEnd();
                        }
                    }
                    yield return Delimited(data,ext==".tsv"?'\t':',',Path.GetFileName(file),check);
                }else throw Error("支持 .xlsx、.csv、.tsv，请先转换旧版工作簿。");
            }
        }
        static XDocument Xml(ZipArchive zip,string path){
            var e=zip.GetEntry(path);
            if(e==null || e.Length>Limit)throw Error("缺少或无法读取 "+path);
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=Limit};
            using(var s=e.Open())using(var r=XmlReader.Create(s,settings))return XDocument.Load(r);
        }
        static IEnumerable<XElement> All(XContainer doc,string name){return doc.Descendants().Where(e=>e.Name.LocalName==name);}
        static string Content(XElement container){
            return String.Concat(All(container,"t").Where(x=>x.Parent.Name.LocalName!="rPh").Select(e=>e.Value));
        }
        static Dictionary<int,int> Formats(ZipArchive zip){
            var result=new Dictionary<int,int>();
            if(zip.GetEntry("xl/styles.xml")==null)return result;
            var doc=Xml(zip,"xl/styles.xml");
            var masks=All(doc,"numFmt").Where(x=>Regex.IsMatch((string)x.Attribute("formatCode")??"","^0{2,32}$"))
                .ToDictionary(x=>(int)x.Attribute("numFmtId"),x=>x.Attribute("formatCode").Value.Length);
            int n=0;
            foreach(var xf in All(doc,"cellXfs").Elements().Where(x=>x.Name.LocalName=="xf")){
                int w;
                if(masks.TryGetValue((int?)xf.Attribute("numFmtId")??0,out w))result[n]=w;
                n++;
            }
            return result;
        }
        static int Address(string value,out int col){
            var m=Regex.Match(value??"",@"^\$?([A-Za-z]{1,3})\$?([1-9]\d{0,6})$");
            if(!m.Success)throw Error("单元格地址格式无效 "+value);
            col=0;
            foreach(char c in m.Groups[1].Value.ToUpperInvariant())col=col*26+c-'A'+1;
            return Int32.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);
        }
        static void Fill(InputSheet sheet,XDocument doc,string[] text,Dictionary<int,int> formats,Action check){
            int formulas=0,skipped=0,errors=0,count=0;
            foreach(var cell in All(doc,"c")){
                if(check!=null && (++count&255)==0)check();
                int col;int row=Address((string)cell.Attribute("r"),out col);
                string type=(string)cell.Attribute("t");
                string value=type=="inlineStr"?Content(cell):(string)cell.Elements().FirstOrDefault(e=>e.Name.LocalName=="v")??"";
                if(type=="e"){errors++;continue;}
                if(cell.Elements().Any(e=>e.Name.LocalName=="f")){if(value==""){skipped++;continue;}formulas++;}
                int i;
                if(type=="s"){
                    if(!Int32.TryParse(value,out i) || i<0 || i>=text.Length)throw Error("共享字符串编号无效。");
                    value=text[i];
                }else if((type==null || type=="n") && formats.TryGetValue((int?)cell.Attribute("s")??0,out i) &&
                    Regex.IsMatch(value,@"^[0-9]+$"))value=value.PadLeft(i,'0');
                sheet.Set(row,col,value);
            }
            foreach(var merge in All(doc,"mergeCell")){
                string[] ends=((string)merge.Attribute("ref")??"").Split(':');
                if(ends.Length!=2)continue;
                int x,y;int a=Address(ends[0],out x),b=Address(ends[1],out y);
                // Vertical merges explicitly repeat the source address. Blank
                // unmerged cells remain blank, including after section breaks.
                if(x!=y || b<=a)continue;
                string origin=sheet.Get(a,x);
                if(origin=="")continue;
                if(b-a>50000)throw Error("合并区域过大。");
                for(int i=a+1;i<=b;i++)if(sheet.Get(i,x)=="")sheet.Set(i,x,origin);
            }
            if(formulas>0)sheet.Notes.Add(formulas+" 个公式使用保存时的缓存值");
            if(skipped+errors>0)sheet.Notes.Add((skipped+errors)+" 个错误或无缓存单元格未读取");
        }
        internal static InputSheet Delimited(string data,char separator,string name,Action check=null){
            var sheet=new InputSheet(name);
            var value=new StringBuilder();
            bool quoted=false,closed=false;
            int line=1,column=1,start=1;
            for(int i=0;i<=data.Length;i++){
                if(check!=null && (i&8191)==0)check();
                char c=i==data.Length?'\n':data[i];
                if(quoted){
                    if(c=='"'){
                        if(i+1<data.Length && data[i+1]=='"'){value.Append('"');i++;}
                        else {quoted=false;closed=true;}
                    }else{
                        if(c=='\n' || c=='\r' && (i+1>=data.Length || data[i+1]!='\n'))line++;
                        value.Append(c);
                    }
                }else if(c==separator || c=='\n' || c=='\r'){
                    sheet.Set(start,column++,value.ToString());value.Clear();closed=false;
                    if(c!=separator){
                        if(c=='\r' && i+1<data.Length && data[i+1]=='\n')i++;
                        start=++line;column=1;
                    }
                }else if(closed){
                    if(!Char.IsWhiteSpace(c))throw Error("第 "+start+" 行的引号后有多余字符。");
                }else if(c=='"' && value.Length==0)quoted=true;
                else value.Append(c);
            }
            if(quoted)throw Error("第 "+start+" 行存在未闭合的引号。");
            return sheet;
        }
    }
}
