using System;
using System.Collections.Generic;
using System.Linq;
using ZBPlugins.Wiring;

internal static class RoutePlannerTests {
    static int count;
    static void Check(bool ok,string label) {
        count++;
        if(!ok)throw new Exception(label);
    }
    static void Reject(Action operation,string label) {
        try{operation();}catch(ArgumentException){Check(true,label);return;}
        throw new Exception(label);
    }
    static Port Pin(string key,XYZ p,Body part=null,int d=0,int n=2) {
        return new Port{Key=key,Name="X"+key,Pin="1",Point=p,Owner=part,Direction=d,Normal=n};
    }
    static RoutePlan Plan(RouteScene scene,RouteOptions opt=null) {
        return RoutePlanner.Build(scene,scene.Ports,opt??new RouteOptions());
    }
    static Run3D X(double a,double b){return new Run3D(new XYZ(a,0,0),new XYZ(b,0,0));}
    static void Geometry() {
        var p=new XYZ(-1,2.34567,3);
        Check(p.ToString()=="-1, 2.346, 3","毫米坐标精度");
        foreach(int n in new[]{0,1,2})Check(p.Project(n).Restore(n).Equals(p),"平面坐标还原");
        Reject(()=>new XYZ(Double.NaN,0,0),"拒绝非数值坐标");
        Reject(()=>new Run3D(p,p),"拒绝零段");
        Reject(()=>new Run3D(p,new XYZ(3,1,2)),"拒绝斜线");
        Reject(()=>new RouteOptions{Depth=Double.PositiveInfinity}.Check(),"无穷深度");
        Reject(()=>new RouteOptions{Exit=2,Clearance=4}.Check(),"间隙大于出线距离");
        Reject(()=>new RouteOptions{Alignment=-1}.Check(),"并排容差");
        Reject(()=>new RouteOptions{Side=8}.Check(),"主干侧");
        var lines=new[]{X(0,10),X(20,4),X(20,22),X(22,0),X(31,32)};
        var prior=new[]{X(4,2),X(3,10),X(20,40),new Run3D(new XYZ(0,0,1),new XYZ(5,0,1))};
        var result=Run3D.Combine(lines,prior).ToArray();
        Check(result.Sum(s=>s.Length)==23 && result.Where(s=>!s.Existing).Sum(s=>s.Length)==12,"重合、反向、间断与部分覆盖");
        var fork=new[]{X(0,30),new Run3D(new XYZ(10,0,0),new XYZ(10,9,0)),
            new Run3D(new XYZ(20,0,-5),new XYZ(20,0,5))};
        Check(Run3D.Combine(fork,new Run3D[0]).Count()==6,"T 形与三维交点分段");
    }
    static void RowsAndBranches() {
        var scene=new RouteScene();
        var a=new Body(1,"XT1",new XYZ(0,0,0),new XYZ(20,50,20));
        var b=new Body(2,"XT2",new XYZ(70,0,0),new XYZ(100,53,30));
        scene.Bodies.AddRange(new[]{a,b});
        scene.Ports.Add(Pin("A",new XYZ(5,48,10),a,2));
        Check(!Plan(scene).CanCreate,"不对单点建网");
        scene.Ports.Add(Pin("B",new XYZ(80,50,25),b,2));
        var first=Plan(scene);
        var branches=new List<string>();
        var measured=RoutePlanner.Build(scene,scene.Ports,new RouteOptions(),(done,total)=>branches.Add(done+"/"+total));
        Check(first.Matches(measured) && branches.SequenceEqual(new[]{"1/1"}),"自由选点分支进度不改变路径");
        Check(first.CanCreate && first.Normal==2 && first.Depth==10,"主平面与深度");
        Check(first.Outlets["A"].Equals(new XYZ(5,68,10)) && first.Outlets["B"].Equals(new XYZ(80,68,25)),"同排端点向外对齐");
        Check(first.Lines.Count==2 && first.Lines.Sum(l=>l.Length)==90,"平面段和立段");
        var custom=new RouteOptions{Forced=-2};
        custom.Individual["A"]=2;
        var mixed=Plan(scene,custom);
        Check(mixed.CanCreate && mixed.Outlets["A"].Y==65 && mixed.Outlets["B"].Y==-15,"逐点方向覆盖全局");
        Check(!first.Matches(mixed),"改参数后原预览失效");
        custom.Individual["A"]=5;
        Reject(()=>Plan(scene,custom),"无效单点方向");
        var shell=new Body(9,"组合件",a.Lo,a.Hi);
        shell.Include(new XYZ(-1,-2,-3),new XYZ(25,55,23));
        Check(shell.Center.Equals(new XYZ(12,26.5,10)) && shell.Hi.Y==55,"组合件外框合并");
        Check(Plan(scene,new RouteOptions{Alignment=0}).Outlets["A"].Y==65,"禁用并排");
        Check(Plan(scene,new RouteOptions{Forced=-2}).Outlets["B"].Y==-15,"手动指定方向");
        scene.Ports.Reverse();
        Check(first.Matches(Plan(scene)),"选择顺序稳定");
        scene.Existing.AddRange(first.Lines);
        Check(!Plan(scene).CanCreate && Plan(scene).Lines.All(l=>l.Existing),"重复执行不写入");
        scene.Existing.Clear();
        scene.Bodies.Add(new Body(3,"阻挡",new XYZ(1,55,0),new XYZ(10,59,20)));
        Check(!Plan(scene).CanCreate && Plan(scene).Issues["A"].Contains("阻挡"),"出线被挡禁止部分写入");
        scene.Bodies.RemoveAt(2);
        scene.Ports[0].Direction=0;
        Check(Plan(scene).Issues.Count==1 && Plan(scene,new RouteOptions{Forced=2}).CanCreate,"缺方向时人工选择");
        scene.Ports[0].Direction=3;scene.Ports[1].Direction=-3;
        Check(Plan(scene).Error.Contains("相反"),"双面朝外不穿板");
        scene.Ports[1].Direction=3;
        Check(Plan(scene).Depth==45 && !Plan(scene,new RouteOptions{Depth=5}).CanCreate,"法向出线与穿体检查");
        Check(Plan(scene,new RouteOptions{Depth=44}).Issues["B"].Contains("折返"),"正向出线不能回折至预留段");
        Check(Plan(scene,new RouteOptions{Forced=-3,Depth=-13}).Issues["A"].Contains("折返"),"负向出线不能回折至预留段");
        Check(Plan(scene,new RouteOptions{Forced=-3,Depth=-15}).CanCreate,"引出段端点可直接汇线");
        scene.Ports[1].Direction=-1;
        Check(Plan(scene,new RouteOptions{Forced=-1}).Outlets["A"].X==-15,"负向坐标");
    }
    static void Obstacles() {
        for(int n=0;n<3;n++) {
            var scene=new RouteScene();
            scene.Ports.Add(Pin("P",new XYZ(0,0,10).Restore(n)));
            scene.Ports.Add(Pin("Q",new XYZ(100,0,10).Restore(n)));
            var obstacle=new Body(11,"窄挡板",new XYZ(41,-9,0).Restore(n),new XYZ(41.2,19,15).Restore(n));
            scene.Bodies.Add(obstacle);
            var settings=new RouteOptions{Normal=n,Clearance=3};
            var plan=Plan(scene,settings);
            Check(plan.CanCreate && plan.Lines.Count==3 && Math.Abs(plan.Lines.Sum(l=>l.Length)-124)<.001,"最短绕行和转弯");
            Check(plan.Lines.All(l=>!obstacle.Inflate(3).Blocks(l.A,l.B)),"不能漏过窄障碍");
            settings.Depth=30;
            Check(Plan(scene,settings).Lines.Count==3 && Plan(scene,settings).Lines.Sum(l=>l.Length)==140,"深度错开可跨越障碍");
            scene.Bodies.Add(new Body(12,"立段阻挡",new XYZ(-5,-5,17).Restore(n),new XYZ(5,5,19).Restore(n)));
            Check(Plan(scene,settings).Issues["P"].Contains("立段阻挡"),"立段碰撞");
            scene.Ports[0].Point=new XYZ(0,0,30).Restore(n);
            settings.Depth=null;
            var raised=Plan(scene,settings);
            Check(raised.CanCreate && raised.Depth==22,"自动深度避开立段障碍");
        }
        var s=new RouteScene();
        s.Ports.Add(Pin("A",new XYZ(0,0,0)));
        s.Ports.Add(Pin("B",new XYZ(20,0,0)));
        s.Ports.Add(Pin("C",new XYZ(10,12,0)));
        var t=Plan(s,new RouteOptions{Normal=2});
        Check(t.Lines.Count==3 && t.Lines.Sum(l=>l.Length)==32,"汇入公共主干并在支路处分段");
        for(int side=1;side<=4;side++) {
            var opt=new RouteOptions{Normal=2,Side=side};
            var r=Plan(s,opt);
            Check(r.CanCreate && r.Lines.Any(l=>side==1?l.A.X==-15:side==2?l.B.X==35:side==3?l.B.Y==27:l.A.Y==-15),"指定主干位置");
        }
        s.Bodies.AddRange(new[]{new Body(1,"左",new XYZ(-10,-12,-2),new XYZ(-7,12,2)),
            new Body(2,"右",new XYZ(7,-12,-2),new XYZ(10,12,2)),
            new Body(3,"上",new XYZ(-12,7,-2),new XYZ(12,10,2)),
            new Body(4,"下",new XYZ(-12,-10,-2),new XYZ(12,-7,2))});
        s.Ports.RemoveAt(2);
        Check(!Plan(s,new RouteOptions{Normal=2}).CanCreate,"封闭区域不生成半条路径");
    }
    static void Networks() {
        // Independent reachability check, including co-linear pins along
        // a shared segment, on negative coordinates and different planes.
        var rng=new Random(7325);
        for(int i=0;i<36;i++) {
            var scene=new RouteScene();
            var opt=new RouteOptions{Normal=i%3,Side=i%5,Clearance=2};
            for(int j=0;j<8;j++){
                var point=new XYZ(j%2==0?-110:110,rng.Next(-90,91),rng.Next(-8,9)).Restore(opt.Normal);
                scene.Ports.Add(Pin(j.ToString(),point));
            }
            for(int j=0;j<5;j++) {
                int x=rng.Next(-70,55),y=rng.Next(-60,40);
                scene.Bodies.Add(new Body(j,"障碍",new XYZ(x,y,-25).Restore(opt.Normal),
                    new XYZ(x+17,y+28,25).Restore(opt.Normal)));
            }
            var plan=Plan(scene,opt);
            Check(plan.CanCreate && plan.Lines.All(line=>line.Length>0 &&
                !scene.Bodies.Any(b=>b.Inflate(opt.Clearance).Blocks(line.A,line.B))),"随机障碍避让 "+i);
            var reached=new HashSet<XYZ>{plan.Lines[0].A};
            int before;
            do {
                before=reached.Count;
                foreach(var l in plan.Lines)
                    if(reached.Contains(l.A) || reached.Contains(l.B)){reached.Add(l.A);reached.Add(l.B);}
            }while(before!=reached.Count);
            Check(plan.Lines.All(l=>reached.Contains(l.A) && reached.Contains(l.B)) && scene.Ports.All(p=>
                plan.Lines.Any(l=>l.Covers(p.Point[l.Axis]) && l.A.With(l.Axis,p.Point[l.Axis]).Equals(p.Point))),"每个接入点均连通 "+i);
            scene.Ports.Reverse();
            Check(plan.Matches(Plan(scene,opt)),"异序稳定 "+i);
            scene.Existing.AddRange(plan.Lines.Select(l=>new Run3D(l.B,l.A,true)));
            var again=Plan(scene,opt);
            Check(!again.CanCreate && again.Lines.Count==plan.Lines.Count && again.Lines.All(l=>l.Existing),"重复选区不增加路径 "+i);
        }
    }
    static Port Real(string key,XYZ at,Direction3 d,RouteScene scene) {
        var b=new Body(scene.Bodies.Count+1,key,new XYZ(at.X-2,at.Y-2,at.Z-2),new XYZ(at.X+2,at.Y+2,at.Z+2));
        var p=Pin(key,at,b,d.Axis);p.Vector=d;
        scene.Ports.Add(p);scene.Bodies.Add(b);return p;
    }
    static void Directions() {
        var v=new Direction3(0,3,-4);
        Check(v.Valid && v.Axis==0 && v.Travel(new XYZ(),10).Equals(new XYZ(0,6,-8)),"保留斜向轴线");
        Check(!new Direction3().Valid,"无方向");
        foreach(int d in new[]{-3,-2,-1,1,2,3})Check(Direction3.Along(d).Axis==d,"六轴单位向量 "+d);
        var scene=new RouteScene();
        var a=Real("A",new XYZ(0,0,0),v,scene);
        Real("B",new XYZ(55,30,0),Direction3.Along(3),scene);
        var o=new RouteOptions{AutoExit=true,Exit=10};
        var r=Plan(scene,o);
        Check(r.CanCreate && r.Outlets["A"].Equals(new XYZ(0,6,-8)),"斜向引出再接正交线");
        var tip=r.Outlets["A"];
        Check(r.Lines.Where(line=>line.A.Equals(tip) || line.B.Equals(tip)).All(line=>
            (line.A.Equals(tip)?1:-1)*v[line.Axis]>=0),"斜向接线口前方不得折返");
        o.Individual["A"]=1;
        Check(o.Vector(a).Axis==1 && a.Original.Axis==0,"覆盖不改原向量");
        o.Individual.Clear();
        var corner=new Body(9,"角部",new XYZ(-1,4,-2),new XYZ(1,6,-1));
        Check(!corner.Crosses(a.Point,r.Outlets["A"]),"斜线没有穿过相邻角部");
        scene.Bodies.Add(new Body(10,"正前",new XYZ(-1,3,-5),new XYZ(1,4,-4)));
        Check(!Plan(scene,o).CanCreate && Plan(scene,o).Issues["A"].Contains("正前"),"斜向引出遇到实体");

        scene=new RouteScene();
        a=Real("A",new XYZ(),Direction3.Along(1),scene);
        Real("B",new XYZ(-45,0,0),Direction3.Along(-1),scene);
        var turn=Plan(scene,o);
        Check(turn.CanCreate && turn.Lines.All(l=>l.Axis!=0 || l.A.Y!=0 || l.A.Z!=0),"同一直线上两个向外连接点不折返");
        scene.Bodies.Add(new Body(11,"相邻接触器",new XYZ(10,-5,-5),new XYZ(20,5,5)));
        Check(Plan(scene,o).Outlets["A"].X==7,"自动直出保留相邻实体的间隙");
        o.AutoExit=false;
        Check(!Plan(scene,o).CanCreate,"固定直出长度不自动缩短");

        scene=new RouteScene();
        a=Real("A",new XYZ(),Direction3.Along(3),scene);
        Real("B",new XYZ(50,30,0),Direction3.Along(3),scene);
        a.Preferred=1;
        r=Plan(scene,o);
        Check(r.Lines.Single(l=>l.A.Equals(r.Outlets["A"])).Axis==0,"先沿宏定义的 X 布线");
        a.Preferred=2;r=Plan(scene,o);
        Check(r.Lines.Single(l=>l.A.Equals(r.Outlets["A"])).Axis==1,"布线偏好更改为 Y");
        o.UsePreference=false;
        Check(o.Preference(a)==0 && o.Vector(a).Axis==3,"关闭布线偏好仍保持物理引出");
    }
    static void Connections() {
        var scene=new RouteScene();
        var a=Real("A",new XYZ(0,0,0),Direction3.Along(3),scene);
        var b=Real("B",new XYZ(40,0,0),Direction3.Along(3),scene);
        var c=Real("C",new XYZ(0,60,0),Direction3.Along(3),scene);
        var d=Real("D",new XYZ(40,60,0),Direction3.Along(3),scene);
        b.Partner=true;
        var ab=new RouteLink{From=a,To=b,Key="ab",Number="123",Picked=true};
        var cd=new RouteLink{From=c,To=d,Key="cd",Number="124",Routed=true};
        scene.Links.AddRange(new[]{ab,cd});
        var o=new RouteOptions{Exit=10,AutoExit=true};
        o.Connections.AddRange(scene.Links);
        var two=Plan(scene,o);
        var progress=new List<string>();
        var measured=RoutePlanner.Build(scene,scene.Ports,o,(done,total)=>progress.Add(done+"/"+total));
        Check(two.Matches(measured) && progress.SequenceEqual(new[]{"1/2","2/2"}),"每条连接只上报一次进度");
        Check(two.CanCreate && two.Lines.Count==2 && two.Lines.All(l=>l.Axis==0) && two.Paths.Count==2,
            "两个独立的源目标对无额外跨线");
        Check(ab.Has(a) && !ab.Has(c) && cd.Touches(d.Owner.Id) && ab.Picked && cd.Routed && b.Partner,"识别远端与源目标");
        Check(two.Matches(Plan(scene,o)),"批量再计算稳定");
        scene.Existing.AddRange(two.Lines.Take(1));
        var partial=Plan(scene,o);
        Check(partial.CanCreate && partial.Additions.Count()==1 && partial.Matches(Plan(scene,o)),"部分已有覆盖仍可复核");
        scene.Existing.AddRange(two.Lines.Skip(1));
        Check(!Plan(scene,o).CanCreate,"重复批量不新增");
        scene.Existing.Clear();
        scene.Links[0]=new RouteLink{From=b,To=a,Key="ab",Number="123"};
        Check(!Plan(scene,o).CanCreate,"源目标反转阻止写入");
        scene.Links[0]=ab;
        Check(!RoutePlanner.Build(scene,new[]{a,b},o).CanCreate,"所选端点与连接不符");
        d.Vector=new Direction3();d.Direction=0;
        var bad=Plan(scene,o);
        Check(!bad.CanCreate && bad.Issues.ContainsKey(d.Key) && bad.Paths["ab"].CanCreate,"一条失败时禁止部分生成");
    }
    static void ThreeAxes() {
        var scene=new RouteScene();
        var a=Real("A",new XYZ(0,0,0),Direction3.Along(1),scene);
        var b=Real("B",new XYZ(100,100,100),Direction3.Along(-1),scene);
        var opt=new RouteOptions{Exit=10,Clearance=1,AutoExit=true};
        // A box in the middle of each of the simple depth legs. Any
        // common X, Y or Z depth is unreachable from at least one end.
        long id=20;
        foreach(int k in new[]{0,1,2})foreach(var x in new[]{new XYZ(10,0,0),new XYZ(90,100,100)}) {
            bool low=x.X<50;
            var pos=x.With(k,low?35:65);
            scene.Bodies.Add(new Body(id++,"挡块",pos,pos).Inflate(5));
        }
        for(int k=0;k<3;k++)Check(!Plan(scene,new RouteOptions{Exit=10,Clearance=1,Normal=k}).CanCreate,"固定平面不被替换 "+k);
        var r=Plan(scene,opt);
        Check(r.Detour && r.CanCreate && r.Lines.Count>=4 && r.Lines.All(line=>
            scene.Bodies.All(box=>!box.Inflate(1).Blocks(line.A,line.B))),"跨层三维绕行并复核所有障碍");
        Check(r.Outlets[a.Key].X==10 && r.Outlets[b.Key].X==90 && r.Matches(Plan(scene,opt)),"三维绕行方向和复算");
    }
    static void ComparePlans(){
        var scene=new RouteScene();
        var a=Pin("A",new XYZ(0,0,0));var b=Pin("B",new XYZ(200,0,0));
        var c=Pin("C",new XYZ(50,0,0));var d=Pin("D",new XYZ(160,0,0));
        scene.Ports.AddRange(new[]{a,b,c,d});
        scene.Links.Add(new RouteLink{Key="pair1",Number="10",From=a,To=b});
        scene.Links.Add(new RouteLink{Key="pair2",Number="11",From=d,To=c});
        var opt=new RouteOptions{Pitch=60,Clearance=0,Normal=2};
        opt.Connections.AddRange(scene.Links);
        var set=BundlePlan.Compare(scene,scene.Ports,opt,null);
        Check(set.Length==4 && set.All(x=>x.Valid && x.Plan.Paths.Count==2),"四种方案保留独立配对");
        foreach(var p in set){
            Check(p.Spans.Count==3 && p.Trunk==110 && p.Added==200 && p.Length==310 && p.Turns==0,"部分重合按所有者分段");
            Check(p.Spans.Single(x=>x.Shared).Positions(60).Select(v=>v.X).SequenceEqual(new[]{77.5,132.5}),"扎带位于共用直段内");
            Check(p.Plan.Matches(Plan(scene,p.Options)),"复算与预览相同");
        }
        c.Point=new XYZ(50,12,0);d.Point=new XYZ(160,12,0);
        set=BundlePlan.Compare(scene,scene.Ports,opt,null);
        Check(set[0].Trunk==0 && set[1].Length==310 && set[2].Turns==0,"最短与少弯独立路径");
        var shared=set[3];
        Check(shared.Trunk==110 && shared.Added==224 && shared.Length==334 && shared.Turns==2,"共用优先以支线换取主干复用");
        Check(shared.Plan.Paths["pair2"].Lines.All(l=>l.A.X>=50 && l.B.X<=160),"无多余支线");
        scene.Existing.Add(X(5,90));
        scene.Bodies.Add(new Body(50,"挡块",new XYZ(92,-8,-5),new XYZ(115,17,5)));
        foreach(var proposal in BundlePlan.Compare(scene,scene.Ports,opt,null)){
            Check(proposal.Valid && proposal.Plan.Lines.All(l=>!scene.Bodies[0].Blocks(l.A,l.B)),"共享和已有段都要重新避障");
            Check(proposal.Plan.Matches(Plan(scene,proposal.Options)),"绕障稳定");
        }
        Reject(()=>new RouteOptions{Pitch=Double.NaN}.Check(),"非法扎带间距");
        Reject(()=>new RouteOptions{Goal=(RouteGoal)10}.Check(),"非法策略");
    }
    static void Main() {
        var first=new Port{Key="1/13",Name="=P+L-AP2",Connector="XS10",Pin="2"};
        var other=new Port{Key="1/13",Name="=P+L-AP2",Connector="XS11",Pin="2"};
        Check(first.Terminal=="AP2 / XS10:2" && other.Label=="=P+L-AP2 / XS11:2","同号点按插头区分");
        Check(!first.SamePin(other),"插头变动后重新预览");
        first.Connector="";
        Check(first.Terminal=="AP2 / 2","未指定插头的端点沿用原名称");
        Geometry();RowsAndBranches();Obstacles();Networks();Directions();Connections();ThreeAxes();ComparePlans();
        Console.WriteLine("ZBPlugins 3D routing tests passed: "+count);
    }
}
