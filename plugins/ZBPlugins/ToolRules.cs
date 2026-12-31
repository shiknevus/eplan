using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZBPlugins {
    // Kept independent of the EPLAN runtime for regression tests.
    internal static class ToolRules {
        internal static Stream Resource(string name) {
            var stream=typeof(ToolRules).Assembly.GetManifestResourceStream("ZBPlugins."+name);
            if(stream==null)throw new InvalidOperationException("缺少报表设置资源 "+name);
            return stream;
        }
        // Automatic candidates must have a letter and a digit. A direct selection
        // may also express intent for unnumbered or purely numeric designations.
        internal static string DeviceTag(string key,bool selected) {
            if(String.IsNullOrEmpty(key))return null;
            int separator=key.LastIndexOf('-');
            if(separator<0 || key.Any(Char.IsControl))return null;
            string tag=key.Substring(separator+1);
            if(tag.Length==0 || !Char.IsLetterOrDigit(tag[0]) ||
               tag.Any(c=>!Char.IsLetterOrDigit(c) && c!='.' && c!='_'))return null;
            return selected || (tag.Any(Char.IsLetter) && tag.Any(Char.IsDigit)) ? tag : null;
        }
        // An inherited property has a negative height sentinel. Both the
        // explicit and layer values use model millimetres in a view part.
        internal const double LabelHeight=2.2;
        internal const double MinimumLabelHeight=1.5;
        internal static double PaperHeight(double height,double scale,double layerHeight) {
            if(!(scale>0 && scale<10000))return 0;
            double size=(height>0?height:layerHeight)/scale;
            return size>0 && size<10000?size:0;
        }
        internal static bool SmallLabel(double paperHeight) {
            return paperHeight>0 && paperHeight<MinimumLabelHeight-0.000001;
        }
        // All distances below are paper millimetres. A label inside a
        // body, or a gap too small to show an arrow, stays unchanged.
        internal static bool OutsideBody(double x,double y,double halfWidth,double height,
                                         double left,double bottom,double right,double top) {
            if(!(left<right && bottom<top && halfWidth>0 && height>=MinimumLabelHeight))return false;
            double vertical=Math.Max(bottom-y,y-top)-height*0.86;
            double lateral=Math.Max(left-x,x-right)-halfWidth;
            return Math.Max(vertical,lateral)>=0.55;
        }
        internal static bool BareLeaderGap(double offset,double gap,double height) {
            return height>=MinimumLabelHeight && Math.Abs(offset)<=0.15 &&
                gap>=height*0.75+1.0 && gap<=height*2.8;
        }
        internal static bool MatchesDevice(string key,string caption) {
            if(String.IsNullOrEmpty(key) || String.IsNullOrWhiteSpace(caption))return false;
            string text=caption.Trim().TrimStart('-');
            // Keep the full device chain when the drawing displays more than
            // the last designation. Never shorten arbitrary property text.
            return text.Length!=0 && (text==key || key.EndsWith("-"+text,StringComparison.Ordinal)) &&
                text.IndexOfAny(new[]{'\t','\r','\n',':'})<0;
        }

        // The planner returns comma-separated short tags with an optional
        // reason in full-width parentheses. DeviceTag excludes both delimiters.
        internal static string LabelSkips(string raw) {
            if(String.IsNullOrEmpty(raw))return "";
            var items=raw.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(s=>{
                int i=s.LastIndexOf('（');
                bool known=i>0 && s.EndsWith("）",StringComparison.Ordinal);
                return new {Tag=known?s.Substring(0,i):s,Reason=known?s.Substring(i+1,s.Length-i-2):"未能排版"};
            }).ToArray();
            var summary=new StringBuilder();
            foreach(var group in items.GroupBy(q=>q.Reason)){
                var labels=group.GroupBy(q=>q.Tag).Select(g=>g.Count()==1?g.Key:g.Key+" ×"+g.Count()).ToArray();
                summary.Append("\r\n").Append(group.Key).Append("，跳过 ").Append(group.Count()).Append(" 项   ");
                for(int i=0;i<labels.Length;i++){
                    if(i!=0)summary.Append(i%10==0?"\r\n    ":"、");
                    summary.Append(labels[i]);
                }
            }
            return summary.ToString();
        }
        internal sealed class DirectionOptions {
            internal static readonly string[] Axes={"ZY","+Z","-Z","+Y","-Y","+X","-X"};
            internal string First="",Second="",Upper="(上)",Lower="(下)",Axis="ZY";
            internal double Threshold=3;
            internal void Validate() {
                if(!Axes.Contains(Axis))throw new ArgumentException("未知的方向基准。");
                if((First=="")!=(Second=="") || (First!="" && First==Second) || Upper==Lower ||
                    String.IsNullOrWhiteSpace(Upper) || String.IsNullOrWhiteSpace(Lower) ||
                    new[]{First,Second,Upper,Lower}.Any(s=>s.Contains(";") || s.Any(Char.IsControl)) ||
                    Double.IsNaN(Threshold) || Double.IsInfinity(Threshold) || Threshold<0)
                    throw new ArgumentException("请同时填写两个不同的点名或都留空，使用不同的非空标记、非负间距，字段中不能含分号。");
            }
            internal string[] Pair(string order) {
                var seq=(order??"").Split(';').Select(s=>s.Trim()).Where(s=>s!="").ToArray();
                // Never guess which two terminals of a multi-level component form a pair.
                var pair=First==""?seq:new[]{First,Second};
                return pair.Length==2 && pair[0]!=pair[1] && pair.All(p=>seq.Count(s=>p==s)==1) ? pair : null;
            }
        }
        internal static string Direction(string order,string saved,double dx,double dy,double dz,DirectionOptions options,out string reason) {
            reason="";
            options.Validate();
            var pair=options.Pair(order);
            if(pair==null){reason="连接点顺序缺失、重复或未指定唯一的一对";return null;}
            if(new[]{dx,dy,dz}.Any(n=>Double.IsNaN(n) || Double.IsInfinity(n))) {
                reason="连接点坐标无效"; return null;
            }
            double difference;
            switch(options.Axis) {
                case "+X":difference=dx;break;
                case "-X":difference=-dx;break;
                case "+Y":difference=dy;break;
                case "-Y":difference=-dy;break;
                case "+Z":difference=dz;break;
                case "-Z":difference=-dz;break;
                default:difference=Math.Abs(dz)>options.Threshold?dz:dy;break;
            }
            if(Math.Abs(difference)<=options.Threshold) {
                reason="所选方向间距不超过 "+options.Threshold+" mm"; return null;
            }
            var seq=(order??"").Split(';').Select(s=>s.Trim()).ToList();
            var old=(saved??"").Split(';').ToList();
            int i=seq.IndexOf(pair[0]),j=seq.IndexOf(pair[1]);
            while(old.Count<=Math.Max(i,j))old.Add("");
            string[] reserved={"",options.Upper,options.Lower};
            if(options.Upper=="(上)" && options.Lower=="(下)")
                reserved=reserved.Concat(new[]{"（上）","（下）"}).ToArray();
            if(!reserved.Contains(old[i]) || !reserved.Contains(old[j])) {
                reason="保留已有人工说明";return null;
            }
            bool firstHigh=difference>0;
            old[i]=firstHigh?options.Upper:options.Lower;
            old[j]=firstHigh?options.Lower:options.Upper;
            return String.Join(";",old);
        }

        internal static string PageParent(string name) {
            int slash=name.LastIndexOf('/');
            return slash<0?"":name.Substring(0,slash);
        }
        internal static string PageNumber(string name) {
            return name.Substring(name.LastIndexOf('/')+1);
        }
        // Accept a run like 003, 003.1, 003.2, 004. Gaps are never filled by assumption.
        internal static bool NextPage(string previous,string current) {
            var a=PageNumber(previous).Split('.');
            var b=PageNumber(current).Split('.');
            if(PageParent(previous)!=PageParent(current) || b.Length>a.Length+1)return false;
            foreach(string component in a) {
                int ignored;
                if(!Int32.TryParse(component,NumberStyles.None,CultureInfo.InvariantCulture,out ignored))return false;
            }
            for(int i=0;i<b.Length;i++) {
                int n,m=0;
                if(!Int32.TryParse(b[i],NumberStyles.None,CultureInfo.InvariantCulture,out n) ||
                   (i<a.Length && !Int32.TryParse(a[i],NumberStyles.None,CultureInfo.InvariantCulture,out m)))return false;
                if(i+1==b.Length)return n>m && n-m==1;
                if(m!=n)return false;
            }
            return false;
        }
        internal static bool ReportField(int property,int index,string value) {
            if(String.IsNullOrWhiteSpace(value))return false;
            if(property==11901)return index>=1 && index<=1000;
            // Only native property-reference blocks with literal separators, never action syntax.
            return property==11091 && index>=1 && index<=100 && value.Length<=32768 &&
                Regex.IsMatch(value,@"\A[^\[\]<>\r\n]*(?:\[\d+<\d+,[^\[\]<>\r\n]*>\][^\[\]<>\r\n]*)+\z",RegexOptions.CultureInvariant);
        }
        internal static string FileName(string raw) {
            var bad = Path.GetInvalidFileNameChars();
            var s = new string((raw ?? "").Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd(' ', '.');
            if (s.Length == 0) throw new InvalidOperationException("缺少有效的文件名。");
            if (Regex.IsMatch(s, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])[ ]*(\.|$)", RegexOptions.IgnoreCase))
                s = "_" + s;
            return s;
        }

        // Never let a cell from a project act as a spreadsheet formula.
        internal static string CsvCell(string raw) {
            string value = (raw ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            string first = value.TrimStart();
            if (first.Length > 0 && "=+-@".IndexOf(first[0]) >= 0) value = "'" + value;
            return "\"" + value.Replace("\"","\"\"") + "\"";
        }
        internal static void Csv(string path, IEnumerable<string[]> rows) {
            using (var s = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var w = new StreamWriter(s, new UTF8Encoding(true)))
                foreach (var r in rows) w.WriteLine(String.Join(",", r.Select(CsvCell)));
        }
        internal static string NewPath(string directory, string prefix) {
            return Path.Combine(directory, FileName(prefix) + "_" +
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture) +
                "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        }
        internal static string LabelKey(string part, string variant) {
            return (part ?? "").Trim() + "\t" + (variant ?? "").Trim();
        }
    }
}
