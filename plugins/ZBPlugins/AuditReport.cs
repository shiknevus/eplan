using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ZBPlugins {
    internal enum AuditSection { Review, Limited, Summary }

    // Only valid for the current command. Never put runtime IDs in exported data.
    internal sealed class JumpTarget {
        internal readonly string Key,Container,Kind,Location,Description;
        internal JumpTarget(string key,string container,string kind,string location,string description) {
            Key=key;Container=container;Kind=kind;Location=location;Description=description;
        }
        internal static JumpTarget[] Unique(IEnumerable<JumpTarget> points) {
            return points.Where(p=>p!=null).GroupBy(p=>p.Key,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        }
    }

    // A snapshot of values only. Searching, copying and switching groups never
    // needs access to the EPLAN project or any of its object handles.
    internal sealed class AuditGroup {
        internal readonly AuditSection Section;
        internal readonly string Area, Title, Scope, Advice, Unit;
        internal readonly string[] Columns;
        internal readonly List<string[]> Rows = new List<string[]>();
        // Match returns the original arrays even after filtering. Identical text
        // can refer to different placements, so use the row instance as key.
        readonly Dictionary<string[],JumpTarget[]> locations=new Dictionary<string[],JumpTarget[]>();
        internal AuditGroup At(IEnumerable<JumpTarget> points) {
            var places=JumpTarget.Unique(points);
            if(places.Length>0)locations.Add(Rows.Last(),places);
            return this;
        }
        internal AuditGroup At(params JumpTarget[] points){return At((IEnumerable<JumpTarget>)points);}
        internal JumpTarget[] Targets(string[] row) {
            JumpTarget[] places;
            return row!=null && locations.TryGetValue(row,out places)?places:new JumpTarget[0];
        }
        internal string Result;
        internal string CountText { get { return Result ?? Rows.Count + " " + Unit; } }

        internal AuditGroup(AuditSection section,string area,string title,string scope,string unit,
                            string advice,string[] columns) {
            Section=section;Area=area;Title=title;Scope=scope;Unit=unit;
            Advice=advice;Columns=columns;
        }
        internal AuditGroup Add(params object[] values) {
            if(values.Length!=Columns.Length)throw new ArgumentException("核查明细列数不匹配 "+Title);
            Rows.Add(values.Select(v=>Convert.ToString(v,CultureInfo.InvariantCulture)??"").ToArray());
            return this;
        }
        internal bool HasIdentifier(string query) {
            return query.Length!=0 && (Columns[0]=="线号" || Columns[0]=="视图编号") &&
                Rows.Any(row=>String.Equals(row[0],query,StringComparison.OrdinalIgnoreCase));
        }
        internal IEnumerable<string[]> Match(string filter,bool exact=false) {
            var query=(filter??"").Trim();
            if(exact)return HasIdentifier(query)
                ? Rows.Where(row=>String.Equals(row[0],query,StringComparison.OrdinalIgnoreCase))
                : Enumerable.Empty<string[]>();
            Func<string,bool> contains=s=>s.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
            if(query.Length==0 || contains(Area) || contains(Title) || contains(Scope) || Columns.Any(contains))
                return Rows;
            return Rows.Where(row=>row.Any(contains));
        }
    }

    internal sealed class AuditReport {
        internal readonly string ProjectName, ProjectPath;
        internal int Pages, Books, Views, Pairs;
        internal string PlainText;
        internal readonly List<AuditGroup> Groups = new List<AuditGroup>();
        readonly Dictionary<Tuple<AuditSection,string,string,string>,AuditGroup> index =
            new Dictionary<Tuple<AuditSection,string,string,string>,AuditGroup>();

        internal AuditReport(string name,string path) {
            ProjectName=name;ProjectPath=path;
        }
        internal bool ExactIdentifier(AuditSection section,string filter) {
            string query=(filter??"").Trim();
            return query.Length!=0 && Groups.Any(g=>g.Section==section && g.HasIdentifier(query));
        }
        internal AuditGroup Group(AuditSection section,string area,string title,string scope,string unit,
                                  string advice,params string[] columns) {
            var key=Tuple.Create(section,area,title,scope);
            AuditGroup group;
            if(!index.TryGetValue(key,out group)) {
                group=new AuditGroup(section,area,title,scope,unit,advice,columns);
                index.Add(key,group);
                Groups.Add(group);
            } else if(!group.Columns.SequenceEqual(columns) || group.Unit!=unit || group.Advice!=advice) {
                throw new ArgumentException("核查分组定义不一致 "+title);
            }
            return group;
        }
        internal AuditGroup Review(string area,string title,string scope,string unit,
                                   string advice,params string[] columns) {
            return Group(AuditSection.Review,area,title,scope,unit,advice,columns);
        }
        internal AuditGroup Summary(string area,string title,string scope,string result,
                                    string advice,params string[] columns) {
            var group=Group(AuditSection.Summary,area,title,scope,"项",advice,columns);
            group.Result=result;
            return group;
        }
        internal AuditGroup Limited(string area,string title,string scope,string result,string reason,string advice) {
            var group=Group(AuditSection.Limited,area,title,scope,"项",advice,"范围","未比对的原因");
            group.Add(scope,reason);
            group.Result=result;
            return group;
        }
        internal static string LengthDelta(string from,string to) {
            var a=AuditRules.Metres(from,"");
            var b=AuditRules.Metres(to,"");
            if(!a.HasValue || !b.HasValue)return "—";
            return (b.Value-a.Value).ToString("+0.#########;-0.#########;0",CultureInfo.InvariantCulture)+" m";
        }
    }
}
