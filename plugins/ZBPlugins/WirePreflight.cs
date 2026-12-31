using System;
using System.Collections.Generic;
using System.Linq;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal static class WirePreflight {
        static void Pin(WireRun wire,Port port,bool source) {
            string role=source?"源":"目标";
            if(port==null){wire.Flag(WireMode.Check,role+"连接点不可用","核对部件放置、连接点图样及索引",true);return;}
            if(!port.Original.Valid){
                wire.Flag(WireMode.Check,role+"端没有出线方向","请检查连接点图样的方向向量",true);return;
            }
            if(!wire.Routed || wire.Points.Length<2)return;
            var trace=wire.Points;
            int i=source?0:trace.Length-1;
            int step=source?1:-1;
            // Route points may begin at a duct rather than at the pin. A
            // direction is only comparable if the lead actually starts here.
            if(WireGeometry.Dist(trace[i],port.Point)>.05)return;
            int j=i+step;
            while(j>=0 && j<trace.Length && trace[i].Equals(trace[j]))j+=step;
            if(j<0 || j>=trace.Length)return;
            double dot=0;
            for(int k=0;k<3;k++)dot+=(trace[j][k]-trace[i][k])*port.Original[k];
            if(dot<-.05)wire.Flag(WireMode.Check,role+"端走向与出线方向相反","核对旋转后的接线口和首段路径",false,i);
        }
        internal static void Run(WireBook book){
            var numbers=book.Rows.Where(x=>x.Id>0 && x.Number!="").ToLookup(w=>w.Number);
            foreach(var w in book.Rows.Where(x=>x.Id>0)){
                if(w.Number=="")w.Flag(WireMode.Check,"未编线号","以连接对象编号查找",true);
                else if(numbers[w.Number].Count()>1)w.Flag(WireMode.Check,"同号连接 "+numbers[w.Number].Count()+" 条","请核对编号范围和两端针脚");
                Pin(w,w.A,true);Pin(w,w.B,false);
                if(w.A!=null && w.A==w.B)w.Flag(WireMode.Check,"两端为同一连接点","核对源、目标和连接点索引");
                if(!w.Routed)w.Flag(WireMode.Check,"尚未布线","核对两个端点和路径网络");
                else{
                    if(w.Points.Length<2 || w.Distance<=0)w.Flag(WireMode.Check,"实际走线为空","请在 EPLAN 复核布线状态");
                    if(w.Routing=="RoutingWithNetwork" && w.Nodes.Count==0)w.Flag(WireMode.Check,"未取得途经路径","请检查路径网络",true);
                    var m=AuditRules.Metres(w.Length,"");
                    if(!m.HasValue || m.Value<=0)w.Flag(WireMode.Check,"线长缺失或单位不明","确认原生布线结果和单位",true);
                }
                if(w.Locked!="")w.Flag(WireMode.Check,w.Locked,"本次禁止重布",true);
            }
            Gaps(book);
        }
        // Only report nearly meeting collinear manual runs. Split paths,
        // covered joints, T junctions and coincident ends are not small gaps.
        static void Gaps(WireBook book){
            var segments=book.Nodes.Values.Where(n=>!n.Curved && !n.A.Equals(n.B)).ToArray();
            for(int i=0;i<3;i++){
                int axis=i;
                var groups=segments.Where(n=>n.A.With(axis,n.B[axis]).Equals(n.B)).GroupBy(n=>n.A.With(axis,0));
                foreach(var group in groups){
                    WireNode prior=null;double upper=0;
                    foreach(var n in group.OrderBy(v=>Math.Min(v.A[axis],v.B[axis]))){
                        double lo=Math.Min(n.A[i],n.B[i]),hi=Math.Max(n.A[i],n.B[i]);
                        if(prior!=null && n.Manual && prior.Manual && lo>upper+.001 && lo-upper<=5){
                            var a=group.Key.With(i,upper);var b=group.Key.With(i,lo);
                            if(!segments.Any(t=>t!=n && t!=prior && (t.A.Equals(a) || t.A.Equals(b) || t.B.Equals(a) || t.B.Equals(b)))){
                                var w=new WireRun{Selected=book.Scope=="整个布局空间" || book.Rows.Any(r=>r.Selected && (r.Has(n.Id)||r.Has(prior.Id))),
                                    Start=prior.Label,End=n.Label,Points=new[]{a,b},Number="路径"};
                                w.Places.Add(prior.Target);w.Places.Add(n.Target);
                                w.Flag(WireMode.Check,"疑似路径断点 "+XYZ.Number(lo-upper)+" mm","同轴手动直段。请结合网络容差确认，不自动连接",false,0);
                                book.Rows.Add(w);
                            }
                        }
                        if(prior==null || hi>upper){prior=n;upper=hi;}
                    }
                }
            }
        }
    }
}
