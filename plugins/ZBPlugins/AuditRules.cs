using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ZBPlugins {
    // This optional file only changes the read-only audit. It is never consulted by a write command.
    internal sealed class AuditRules {
        internal sealed class Column {
            internal int Property;
            internal double? X;
        }
        internal sealed class Form {
            internal string Role="",Group="",LengthUnit="";
            internal readonly Dictionary<string,Column> Columns=new Dictionary<string,Column>();
        }
        internal readonly Dictionary<string,Form> Forms=new Dictionary<string,Form>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> RequiredBooks=new List<string>(),RequiredGroups=new List<string>();
        internal readonly Dictionary<string,string> Addresses=new Dictionary<string,string>(StringComparer.Ordinal);
        internal bool StrictBooks,AllWires,CableProject;

        static string Required(XElement e,string name) {
            string value=((string)e.Attribute(name)??"").Trim();
            if(value=="")throw new InvalidDataException("缺少核查规则属性 "+name);
            return value;
        }
        static string FormKey(string form,string filter) {
            return filter==null?form:form+"\t"+filter.Trim();
        }
        internal static AuditRules Load(string file) {
            if(!File.Exists(file))return new AuditRules();
            using(var input=File.OpenRead(file))
            using(var reader=XmlReader.Create(input,new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=1024*1024}))
                return Parse(XElement.Load(reader));
        }
        internal static AuditRules Parse(XElement root) {
            if(root.Name!="audit")throw new InvalidDataException("核查规则根节点应为 audit。");
            var r=new AuditRules{StrictBooks=(bool?)root.Attribute("strictBooks")??false,
                AllWires=(bool?)root.Attribute("allWires")??false,CableProject=(bool?)root.Attribute("cableProject")??false};
            foreach(var item in root.Elements()) {
                if(item.Name=="book")r.RequiredBooks.Add(Required(item,"location"));
                else if(item.Name=="group")r.RequiredGroups.Add(Required(item,"name"));
                else if(item.Name=="address")r.Addresses.Add(Required(item,"from"),Required(item,"to"));
                else if(item.Name=="form") {
                    var form=new Form{Role=(string)item.Attribute("role")??"",Group=(string)item.Attribute("group")??"",
                        LengthUnit=(string)item.Attribute("lengthUnit")??""};
                    if(!new[]{"","materials","supply","parts","wires"}.Contains(form.Role) ||
                        !new[]{"","m","mm","cm"}.Contains(form.LengthUnit))throw new InvalidDataException("未知报表用途或长度单位。");
                    foreach(var c in item.Elements()) {
                        string field=Required(c,"field");
                        var column=new Column{Property=(int?)c.Attribute("property")??0,X=(double?)c.Attribute("x")};
                        if(c.Name!="column" || !new[]{"code","model","name","qty","unit","number","length"}.Contains(field)
                            || column.Property<0 || (column.Property==0 && !column.X.HasValue) ||
                            (column.X.HasValue && !(Math.Abs(column.X.Value)<1000000)))
                            throw new InvalidDataException("核查列需要有效的属性号或横坐标 "+field);
                        form.Columns.Add(field,column);
                    }
                    r.Forms.Add(FormKey(Required(item,"name"),(string)item.Attribute("filter")),form);
                } else throw new InvalidDataException("未知核查规则 "+item.Name);
            }
            return r;
        }

        // Native filter schemas often pair reports using the same stem. Without a
        // shared identifier, audit each report on its own instead of inventing a unit.
        internal Form Resolve(string name,string filter,string plant,string page,bool wire) {
            Form source;
            if(!Forms.TryGetValue(FormKey(name??"",filter??""),out source) &&
                !Forms.TryGetValue(name??"",out source))source=new Form();
            var resolved=new Form{Role=source.Role,Group=source.Group,LengthUnit=source.LengthUnit};
            foreach(var pair in source.Columns)resolved.Columns.Add(pair.Key,pair.Value);
            string stem=(filter??"").Trim();
            Match match=Regex.Match(stem,@"^(.+?)[_. -](MX|DL|JL)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(match.Success) {
                string suffix=match.Groups[2].Value.ToUpperInvariant();
                if(wire==(suffix=="JL")) {
                    stem=match.Groups[1].Value;
                    if(resolved.Role=="")resolved.Role=wire?"wires":suffix=="MX"?"materials":"supply";
                }
            }
            if(resolved.Role=="")resolved.Role=wire?"wires":"parts";
            if(wire!=(resolved.Role=="wires"))throw new InvalidDataException("表格用途与 EPLAN 报表类型不符 "+name);
            if(resolved.Group=="") {
                if(stem=="")stem=ToolRules.PageParent(page);
                resolved.Group=((plant??"")+" "+stem).Trim();
            }
            return resolved;
        }
        internal string NormalizeAddress(string address) {
            foreach(var prefix in Addresses.Keys.OrderByDescending(s=>s.Length))
                if(address.StartsWith(prefix,StringComparison.Ordinal))return Addresses[prefix]+address.Substring(prefix.Length);
            return address;
        }
        internal static decimal? Metres(string value,string defaultUnit) {
            var match=Regex.Match(value??"", @"^\s*(\d+(?:[.,]\d+)?)\s*(mm|cm|m|毫米|厘米|米)?\s*$",
                RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
            if(!match.Success)return null;
            string unit=match.Groups[2].Value.ToLowerInvariant();
            if(unit=="")unit=defaultUnit;
            decimal n;
            if(!Decimal.TryParse(match.Groups[1].Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n))return null;
            if(unit=="m" || unit=="米")return n;
            if(unit=="mm" || unit=="毫米")return n/1000;
            if(unit=="cm" || unit=="厘米")return n/100;
            return null;
        }

        static readonly Dictionary<string,string> Colors=new Dictionary<string,string>{
            {"黑","BK"},{"棕","BN"},{"褐","BN"},{"红","RD"},{"橙","OG"},{"黄","YE"},{"绿","GN"},
            {"蓝","BU"},{"紫","VT"},{"灰","GY"},{"白","WH"},{"粉红","PK"}};
        internal static bool DifferentColor(string code,string model) {
            if(String.IsNullOrWhiteSpace(code) || !Colors.Values.Contains(code))return false;
            var match=Regex.Match(model??"",@"[（(](粉红|[黑棕褐红橙黄绿蓝紫灰白])色?[）)]");
            return match.Success && Colors[match.Groups[1].Value]!=code;
        }
    }
}
