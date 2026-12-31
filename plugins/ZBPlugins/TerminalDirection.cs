using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using System.Windows.Media.Media3D;
using Eplan.EplApi.DataModel.E3D;
using Eplan.EplApi.DataModel.EObjects;

namespace ZBPlugins {
    internal static class TerminalDirection {
        internal const string Id="ZBTerminalDirection", Title="端子上下方向";
        internal sealed class Row {
            internal Terminal Term;
            internal string Name, Sheet, Order, Saved, Proposed, Reason, Position;
            internal bool CanWrite { get { return Proposed != null && Saved != Proposed; } }
            internal string[] Cells() {
                return new[] {Name,Sheet,Order,Saved,Proposed??"",Position,Reason};
            }
        }
        static Point3D Pos(Function3D f, ConnectionPointPosition c) {
            // Both connection points share the same local origin. Its translation cancels in the difference.
            return f.AbsoluteTransformation.Transform(new Point3D(c.XPosition,c.YPosition,c.ZPosition));
        }
        static Row Read(Terminal t, ILookup<string,Function3D> parts,ToolRules.DirectionOptions options) {
            var row = new Row {Term=t,Name=t.Name??"",Sheet=t.Page==null?"未放置":t.Page.Name,
                Order=ToolUi.Value(()=>t.Properties[20038]),Saved=ToolUi.Value(()=>t.Properties[20039]),
                Position="",Reason=""};
            if (row.Name.Length==0 || row.Name.EndsWith(":")) {row.Reason="缺少完整端子名";return row;}
            var pair=options.Pair(row.Order);
            if(pair==null){row.Reason="点名缺失、重复或需指定一对连接点";return row;}
            var candidates=new List<Function3D>();
            foreach(var f in parts[row.Name]) {
                var points=f.ConnectionPointPositions;
                if(points!=null && points.Any(c=>c.Name==pair[0]) && points.Any(c=>c.Name==pair[1])) candidates.Add(f);
            }
            if(candidates.Count!=1) {
                row.Reason=candidates.Count==0?"没有匹配的三维连接点 "+String.Join("、",pair):"三维放置不唯一";return row;
            }
            var source=candidates[0];var cp=source.ConnectionPointPositions;
            var one=cp.Where(c=>c.Name==pair[0]).ToArray();var two=cp.Where(c=>c.Name==pair[1]).ToArray();
            if(one.Length!=1||two.Length!=1) {row.Reason="连接点编号重复";return row;}
            var delta=Pos(source,one[0])-Pos(source,two[0]);
            row.Position=String.Format(CultureInfo.InvariantCulture,"{0:0.##} / {1:0.##} / {2:0.##}",delta.X,delta.Y,delta.Z);
            row.Proposed=ToolRules.Direction(row.Order,row.Saved,delta.X,delta.Y,delta.Z,options,out row.Reason);
            if(row.Proposed!=null) row.Reason=row.CanWrite?"可更新":"已一致";
            return row;
        }
        internal static List<Row> Scan(Project p,ToolRules.DirectionOptions options) {
            var terms=new DMObjectsFinder(p).GetFunctions(null).OfType<Terminal>().ToList();
            var partNames=new HashSet<string>(terms.Select(t=>t.Name),StringComparer.Ordinal);
            var parts=p.InstallationSpaces.SelectMany(s=>ToolUi.Children(s)).OfType<Function3D>()
                .Where(f=>partNames.Contains(f.Name)).ToLookup(f=>f.Name,StringComparer.Ordinal);
            var rows=new List<Row>();
            foreach(var t in terms) {
                CommandHost.Checkpoint();
                try {rows.Add(Read(t,parts,options));}
                catch (Eplan.EplApi.Base.BaseException e) {
                    rows.Add(new Row {Term=t,Name=t.Name,Sheet="",Order="",Saved="",Position="",Reason="跳过　"+e.Message});
                }
            }
            return rows.OrderByDescending(r=>r.CanWrite).ThenBy(r=>r.Name).ThenBy(r=>r.Sheet).ToList();
        }
        internal static void Apply(Project p, IList<Row> chosen,ToolRules.DirectionOptions options) {
            ToolUi.Writable(p);
            foreach(var row in chosen) {
                ToolUi.Require(row.CanWrite && row.Term.IsValid && row.Term.Project.Equals(p),"端子或工程已经变化。");
            }
            var current=Scan(p,options).ToDictionary(r=>r.Term.ObjectIdentifier);
            foreach(var r in chosen) {
                Row check;
                ToolUi.Require(current.TryGetValue(r.Term.ObjectIdentifier,out check) && check.CanWrite &&
                    check.Cells().SequenceEqual(r.Cells()),"预览后数据发生变化，请重新检查 "+r.Name);
            }
            foreach(var r in chosen) {
                CommandHost.Checkpoint();
                r.Term.Properties[20039]=r.Proposed;
                ToolUi.Require(ToolUi.Value(()=>r.Term.Properties[20039])==r.Proposed,"写入未通过回读 "+r.Name);
            }
        }
        internal static string Run(Project p, SelectionSet ss) {
            var values=ToolUi.Options(ToolUi.Caption(p.ProjectName,Title),
                "点名都留空时，按每个端子属性 20038 中唯一的一对点名匹配三维连接点。多点端子请指定点名。\r\n"+
                "ZY 先按世界坐标 Z 判断，再按 Y 判断。也可指定一个轴，正号表示坐标大的一端为上方，负号相反。",
                new ToolUi.Input("连接点 A（可选）"),new ToolUi.Input("连接点 B（可选）"),
                new ToolUi.Input("最小间距 (mm)","3"),new ToolUi.Input("上方标记","(上)"),new ToolUi.Input("下方标记","(下)"),
                new ToolUi.Input("方向基准","ZY",choices:ToolRules.DirectionOptions.Axes));
            if(values==null)return null;
            var options=new ToolRules.DirectionOptions{First=values[0],Second=values[1],Upper=values[3],Lower=values[4],Axis=values[5]};
            ToolUi.Require(Double.TryParse(values[2].Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out options.Threshold),"请输入有效间距。");
            options.Validate();
            var rows=CommandHost.Read(Title,()=>Scan(p,options));
            if(rows.Count==0)return "当前工程没有端子功能。";
            var picked=ss.Selection??new StorableObject[0];
            var terminals=picked.OfType<Terminal>().Where(t=>t.Project.Equals(p)).Select(t=>t.ObjectIdentifier).ToList();
            var names=new HashSet<string>(picked.OfType<Function3D>().Concat(picked.OfType<ViewPart>().Select(Layout.Source))
                .Where(t=>t!=null && t.Project.Equals(p) && !String.IsNullOrEmpty(t.Name)).Select(t=>t.Name),StringComparer.Ordinal);
            bool scoped=terminals.Count>0 || names.Count>0;
            if(scoped)rows=rows.Where(r=>terminals.Contains(r.Term.ObjectIdentifier) || names.Contains(r.Name)).ToList();
            if(rows.Count==0 || (!scoped && picked.Any(q=>q is Placement || q is Placement3D)))
                return "选区中没有可匹配的端子。请选择端子或三维端子放置，清空选择后可核对全工程。";
            var ids=ToolUi.Preview(p,Title,(scoped?"已选端子":"全工程")+"　可更新 "+rows.Count(r=>r.CanWrite)+
                " 项。方向基准 "+options.Axis+"，最小间距 "+options.Threshold+" mm。只写连接点描述 20039 的匹配槽位。\r\n"+
                "保留其他说明。图面方向与机柜俯视方向不一致时，请取消该行。需要出表时，再用原生报表更新。",
                new[]{"端子","原理图页","顺序 20038","现有说明","拟写说明","ΔX / ΔY / ΔZ (mm)","状态"},
                rows.Select(r=>r.Cells()).ToList(),i=>rows[i].CanWrite && !p.IsReadOnly,"写入选中端子",true);
            if(ids.Length==0)return null;
            ToolUi.CommitWithProgress(p,Title,()=>Apply(p,ids.Select(i=>rows[i]).ToArray(),options));
            return "已更新 "+ids.Length+" 个端子功能的连接点说明。接线、线长和报表保持原状。";
        }
    }
    public sealed class TerminalDirectionAction : IEplAction {
        public bool OnRegister(ref string name,ref int n){name=TerminalDirection.Id;n=25;return true;}
        public bool Execute(ActionCallingContext ctx){return ToolUi.Execute(TerminalDirection.Title,TerminalDirection.Run);}
        public void GetActionProperties(ref ActionProperties p){}
    }
}
