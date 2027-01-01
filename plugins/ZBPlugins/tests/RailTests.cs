using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ZBPlugins.Mounting;

// No EPLAN installation, project or display is needed for the planner.
internal static class RailTests {
    static int count;
    static void Check(bool ok,string test) {
        count++;if(!ok)throw new Exception(test);
    }
    static bool Close(double a,double b){return Math.Abs(a-b)<RailPlan.Epsilon;}
    static RailBook Sample(){
        var b=new RailBook {Project="P",Path=@"D:\Lab\P.elk",Space="Cabinet",SpaceId=701,Guid="test",
            ReadOnly=false,PickedRail=10};
        b.Rails.Add(new RailLine{Id=10,Name="DR1",Length=100,Origin="0",End="100",Frame="A",Direction="+X",Problem=null,StartsAtRight=false});
        b.Rails.Add(new RailLine{Id=20,Name="DR2",Length=125,Origin="0",End="125",Frame="B",Direction="-X"});
        return b;
    }
    static RailPart Add(RailBook b,long id,long on,double x,double w,bool pending=false) {
        var p=new RailPart {Key=id.ToString(),ObjectId=id,Number="Material"+id,Variant="1",Name="X"+id,Description="",Group=0,
            Width=w,Left=x,Source=on,Pending=pending,Reference=1,Unit=1,Remaining=1,Picked=false,Shape="At"+x,Mate="G1",Grip=0,
            Members=pending?new long[0]:new[]{id},Section=new RailSection{Bottom=-5,Top=5,Back=-2,Front=18}};
        b.Parts.Add(p);
        if(on!=0)b.Rails.Single(l=>l.Id==on).Obstacles.Add(new RailBlock{Key=p.Key,Name=p.Name,Left=x,Right=x+w});
        return p;
    }
    static RailRequest Request(RailMode mode,long target,params int[] ids){
        return new RailRequest{Mode=mode,Target=target,Keys=ids.Select(x=>x.ToString()).ToArray()};
    }
    static RailWire Wire(long id,long a,long b,string number="W1"){
        return new RailWire{Id=id,Number=number,Length="1.839 m",Route="1,2,3;10,2,3|7",Routed=true,
            A=new WireEnd{Device=a,Pin="1",Label="A"+a+" / 1",Position="1,2,3"},
            B=new WireEnd{Device=b,Pin="2",Label="B"+b+" / 2",Position="10,2,3"}};
    }
    static void Packing(){
        var b=Sample();
        Add(b,1,10,8,10);Add(b,2,10,14,7);Add(b,3,10,60,20);
        var large=Add(b,4,0,0,25.5,true);
        Add(b,5,0,0,5.15,true);
        var old=Add(b,6,20,15,8.15);
        var q=Request(RailMode.Insert,10,4,5,6);
        q.Margin=1;q.Gap=1;
        var p=RailPlan.Build(b,q);
        Check(p.Ready && p.Gaps.Count==3 && p.Changes.Count()==3,"merge overlapping occupied intervals");
        Check(Close(p.Items.Single(x=>x.Part==large).Start,22),"first fit uses actual width and clearance");
        Check(Close(p.Items.Single(x=>x.Part.ObjectId==5).Start,1),"backfill shorter gap");
        Check(Close(p.Items.Single(x=>x.Part==old).Start,48.5),"mixed new and installed");
        q.Position=RailPosition.FromEnd;
        var reverse=RailPlan.Build(b,q);
        Check(reverse.Ready && Close(reverse.Items.Single(x=>x.Part==large).End,59),"reverse first fit");
        Check(Close(reverse.Items.Single(x=>x.Part.ObjectId==5).End,99),"reverse backfill");
        q.Position=RailPosition.At;q.Distance=25;
        Check(!RailPlan.Build(b,q).Ready,"manual overrun into next occupied interval");
        q.Distance=22;
        Check(!RailPlan.Build(b,q).Ready,"manual sequence must fit edge to edge");
        q.Distance=21;q.Gap=0;
        var exact=RailPlan.Build(b,q);
        Check(exact.Ready && Close(exact.Items.Single(x=>x.Part==old).End,59.8),"manual valid sequence");
        q.Distance=0;
        Check(!RailPlan.Build(b,q).Ready,"start margin");
        q.Margin=50;
        Check(!RailPlan.Build(b,q).Ready,"end margins consume rail");
        q.Margin=0;q.Gap=-1;
        Check(!RailPlan.Build(b,q).Ready,"negative spacing");
        q.Gap=0;q.Distance=Double.NaN;
        Check(!RailPlan.Build(b,q).Ready,"invalid number");
        q.Distance=0;q.Position=RailPosition.Shift;
        Check(!RailPlan.Build(b,q).Ready,"no shift on loose inserts");
        q.Position=RailPosition.FromStart;q.Keys=new[]{"4","4"};
        Check(!RailPlan.Build(b,q).Ready,"same unit cannot be added twice");
        q.Keys=new[]{"404"};
        Check(!RailPlan.Build(b,q).Ready,"expired pending reference");
        q.Keys=new[]{"4"};large.Width=Double.PositiveInfinity;
        Check(!RailPlan.Build(b,q).Ready,"unknown solid width");
        large.Width=100;
        Check(!RailPlan.Build(b,q).Ready,"no continuous slot");
        large.Width=5;
        b.Rails[0].Problem="locked";
        Check(RailPlan.Build(b,q).Error=="locked","blocked destination");
    }
    static void Move(){
        var b=Sample();
        var left=Add(b,1,10,9,3);left.Plate=true;
        var a=Add(b,2,10,12.2,5.15);a.Group=20;
        var other=Add(b,3,10,20,8.15);other.Group=20;
        var right=Add(b,4,10,28.2,2);right.Plate=true;
        Add(b,5,10,55,10);
        Add(b,6,20,0,10);
        var q=Request(RailMode.Move,10,2);
        q.Position=RailPosition.Shift;q.Distance=-5;
        var plan=RailPlan.Build(b,q);
        Check(plan.Ready && plan.Extra==3 && plan.Items.Count==4,"expand native group and both plates");
        Check(plan.Items.All(x=>Close(x.Start,x.Part.Left-5)),"negative shift preserves intervals");
        q.Distance=7.5;
        Check(RailPlan.Build(b,q).Items.All(x=>Close(x.Start,x.Part.Left+7.5)),"positive shift preserves intervals");
        q.Distance=0;
        Check(!RailPlan.Build(b,q).Ready,"zero shift");
        q.Distance=25;
        Check(!RailPlan.Build(b,q).Ready,"overlap outer neighbour");
        q.Distance=24.8;q.Gap=.5;
        Check(!RailPlan.Build(b,q).Ready,"external clearance");
        q.Target=20;
        Check(!RailPlan.Build(b,q).Ready,"shift cannot change rails");
        q.Position=RailPosition.FromStart;
        var across=RailPlan.Build(b,q);
        Check(across.Ready && Close(across.Items.First().Start,10.5) && Close(across.Items.Last().End,31.7),"rigid cross-rail move");
        q.Position=RailPosition.FromEnd;q.Margin=1;
        Check(Close(RailPlan.Build(b,q).Items.Last().End,124),"cross-rail move from end");
        q.EndPlates=false;
        var bare=RailPlan.Build(b,q);
        Check(bare.Ready && bare.Extra==1 && bare.Items.All(x=>!x.Part.Plate),"allow optional adjacent plates, keep native group");
        q.Keys=new[]{"2","6"};
        Check(!RailPlan.Build(b,q).Ready,"different sources");
        q.Keys=new[]{"3"};a.Problem="protected";
        Check(!RailPlan.Build(b,q).Ready,"cannot break protected group");
        q.Mode=RailMode.Inspect;q.Target=0;
        Check(RailPlan.Build(b,q).Ready,"inspect protected component without rail");
        Check(RailPart.EndPiece("挡板") && RailPart.EndPiece("端子固定件") && RailPart.EndPiece("End clamp E/UK") &&
            !RailPart.EndPiece("接地端子"),"end piece identification");
        b=Sample();Add(b,5,10,10,5);Add(b,6,10,15.5,2).Plate=true;Add(b,7,10,17.55,10);
        Check(RailPlan.Build(b,Request(RailMode.Move,20,5)).Extra==0,"do not steal another bank's plate");
        Check(RailPlan.Build(b,Request(RailMode.Move,20,7)).Extra==1,"nearer bank owns plate");
    }
    static void Clash(){
        var b=Sample();
        var track=b.Rails[0];
        track.Surroundings.Add(new RailBlock{Name="Duct1",Left=-10,Right=22,Section=new RailSection{Bottom=4,Top=20,Back=0,Front=30}});
        track.Surroundings.Add(new RailBlock{Name="Duct2",Left=20,Right=40,Section=new RailSection{Bottom=2,Top=20,Back=0,Front=30}});
        var a=Add(b,1,0,0,8,true);
        var q=Request(RailMode.Insert,10,1);
        var p=RailPlan.Build(b,q);
        Check(p.Ready && Close(p.Items[0].Start,40),"skip overlapping ducts");
        q.Position=RailPosition.At;q.Distance=10;
        Check(RailPlan.Build(b,q).Error.Contains("Duct1"),"manual collision identified");
        a.Section.Top=2;
        Check(RailPlan.Build(b,q).Ready,"shorter component fits underneath");
        a.Section.Top=5;
        track.Surroundings.Add(new RailBlock{Name="Duct3",Left=52,Right=110,Section=track.Surroundings[0].Section});
        q.Position=RailPosition.FromEnd;
        Check(Close(RailPlan.Build(b,q).Items.First().Start,44),"right-to-left duct check");
        a.Width=13;
        Check(!RailPlan.Build(b,q).Ready,"space blocked above the rail");
    }
    static void Connections(){
        var b=Sample();
        var a=Add(b,11,10,20,12);a.Members=new long[]{11,12};
        var second=Add(b,15,10,33,8);
        var pending=Add(b,19,0,0,4,true);
        var w1=Wire(1,11,14);var w2=Wire(2,13,12);
        b.Wires.AddRange(new[]{w1,w2,Wire(3,13,15),Wire(4,13,14)});
        var q=Request(RailMode.Move,20,11);
        var p=RailPlan.Build(b,q);
        Check(p.Ready && p.Wires.SequenceEqual(new[]{w1,w2}),"affected pins include children, exclude unrelated wires");
        var existing=RailRecord.Capture(b,new[]{a,pending});
        Check(existing.Devices.Count==1 && existing.Wires.SequenceEqual(p.Wires),"ignore pending members");
        var snapshot=RailRecord.Capture(b,new[]{a,second});
        var same=RailRecord.Compare(existing.Wires,new[]{w2,w1});
        Check(same.Length==2 && same.All(r=>!r.Review),"duplicate numbers with stable object IDs");
        var moved=Wire(1,11,14);moved.A.Position="8,2,3";
        var change=WireChange.Compare(w1,moved);
        Check(change.Review && change.Reason.Contains("路径未变") && change.Reason.Contains("线长未变"),"stale routing despite routed flag");
        moved.Length="2.02 m";moved.Route="8,2,3;10,2,3|7";
        Check(WireChange.Compare(w1,moved).Reason.Contains("路径改变") && WireChange.Compare(w1,moved).Reason.Contains("线长改变"),"trace and length changed");
        moved.Routed=false;moved.B.Pin="7";
        Check(WireChange.Compare(w1,moved).Reason.Contains("已失去布线") && WireChange.Compare(w1,moved).Reason.Contains("端点改变"),"lost route or reassignment");
        moved.Length="";
        Check(WireChange.Compare(w1,moved).Reason.Contains("缺少线长") && moved.WireLength=="未记录","no fabricated lengths");
        var rebuilt=Wire(20,11,14);
        var pair=RailRecord.Compare(existing.Wires,new[]{rebuilt,w2});
        Check(pair.Length==2 && pair.Single(r=>r.Review).Reason=="连接已重建","unique end pair matches rebuilt connection");
        var parallel=RailRecord.Compare(new[]{w1,Wire(2,11,14)},new[]{rebuilt,Wire(21,11,14)});
        Check(parallel.Length==4 && parallel.All(r=>r.Review),"ambiguous parallel wires never matched by number");
        var missing=RailRecord.Compare(existing.Wires,new[]{w2,Wire(5,11,82)});
        Check(missing.Count(r=>r.Before==null)==1 && missing.Count(r=>r.After==null)==1,"additions and removals");
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N")+".xml");
        try{
            Check(RailRecord.Load(path,b)==null,"absent snapshot");
            snapshot.Save(path);existing.Save(path);
            var reload=RailRecord.Load(path,b);
            Check(reload.Devices.Count==1 && reload.Wires.Count==2 && reload.Wires.First().Same(w1) &&
                reload.Devices[0].Members.Length==2,"save and atomically replace snapshot");
            var location=RailRecord.Location(b);
            b.SpaceId++;
            Check(RailRecord.Load(path,b)==null && RailRecord.Location(b)!=location,"separate layout spaces");
            b.SpaceId--;b.Guid="Different";
            Check(RailRecord.Load(path,b)==null && RailRecord.Location(b)!=location,"separate projects at same path");
            b.Guid="test";b.Path=@"D:\Other\P.elk";
            Check(RailRecord.Load(path,b)==null && RailRecord.Location(b)!=location,"separate project copies");
        }finally{if(File.Exists(path))File.Delete(path);}
        var other=Sample();var x=Add(other,11,10,20,12);x.Members=new long[]{11,12};
        other.Wires.AddRange(new[]{Wire(1,11,14),Wire(2,13,12)});
        Check(p.SameAs(RailPlan.Build(other,q)),"compare independent fresh preflight");
        other.Wires[0].A.Position="changed";
        Check(!p.SameAs(RailPlan.Build(other,q)),"changed endpoint requires new preview");
        other.Wires[0].A.Position=w1.A.Position;
        x.Group=22;
        Check(!p.SameAs(RailPlan.Build(other,q)),"changed native group requires new preview");
        x.Group=0;other.Rails[1].Frame="changed";
        Check(!p.SameAs(RailPlan.Build(other,q)),"changed axis requires new preview");
    }
    // An independent 0.5 mm sweep checks the first fit on both sides.
    static void Sweep(){
        var random=new Random(8712);
        for(int i=0;i<400;i++){
            var b=Sample();
            for(int n=0;n<10;n++)Add(b,n+1,10,random.Next(-10,200)*.5,random.Next(2,35)*.5);
            double width=random.Next(2,65)*.5;Add(b,1000,0,0,width,true);
            var q=Request(RailMode.Insert,10,1000);
            q.Margin=random.Next(0,9)*.5;q.Gap=random.Next(0,6)*.5;
            var valid=Enumerable.Range(0,201).Select(v=>v*.5).Where(x=>x>=q.Margin && x+width<=100-q.Margin &&
                b.Rails[0].Obstacles.All(z=>x>=z.Right+q.Gap || x+width+q.Gap<=z.Left)).ToArray();
            foreach(var mode in new[]{RailPosition.FromStart,RailPosition.FromEnd}){
                q.Position=mode;
                var plan=RailPlan.Build(b,q);
                Check(valid.Length==0?!plan.Ready:plan.Ready && Close(plan.Items.First().Start,mode==RailPosition.FromStart?
                    valid.First():valid.Last()),"first fit sweep "+i+" "+mode);
            }
        }
    }
    static void Recommendations(){
        var b=Sample();
        b.Rails[0].Frame="1,0,0,0,1,0,0,0,1,0,0,0";
        b.Rails[0].Origin="0,0,0";b.Rails[0].End="100,0,0";
        b.Rails[1].Frame="-1,0,0,0,-1,0,0,0,1,125,80,0";
        b.Rails[1].Origin="125,80,0";b.Rails[1].End="0,80,0";
        var part=Add(b,1,10,10,10);
        var wire=Wire(21,1,45);
        wire.A.Position="15,0,0";wire.B.Position="77,15,0";b.Wires.Add(wire);
        var req=Request(RailMode.Move,10,1);req.Margin=4;req.Gap=2;
        var proposals=RailRecommend.Search(b,req);
        var first=proposals.First();
        Check(first.Plan.Target.Id==10 && Close(first.Plan.Request.Distance,72),"minimum wire distance on original rail");
        Check(Close(first.Length,15) && first.Bends==0 && first.Delta=="-62","same model before and after and bend count");
        var second=proposals.First(x=>x.Plan.Target.Id==20);
        Check(Close(second.Plan.Request.Distance,43) && Close(second.Length,65),"reverse X rail anchor transform");
        Check(proposals.All(s=>s.Plan.Ready && s.Plan.SameAs(RailPlan.Build(b,s.Plan.Request))),"all proposals are reproducible");
        Add(b,2,10,70,12);
        var limited=RailRecommend.Search(b,req);
        Check(limited.All(s=>s.Plan.Target.Id!=10 || s.Plan.Items[0].End<=68 || s.Plan.Items[0].Start>=84),"spacing around fixed body");
        b.Rails[1].Problem="locked";
        b.Rails[0].Surroundings.Add(new RailBlock{Left=51,Right=60,Section=part.Section,Name="wireway"});
        Check(RailRecommend.Search(b,req).All(s=>s.Plan.Target.Id==10 && (s.Plan.Items[0].End<=51 || s.Plan.Items[0].Start>=60)),"blocked rail and neighboring solid");
        wire.B.Position="";
        var missing=RailRecommend.Search(b,req).First();
        Check(missing.Count==0 && missing.Unknown==1 && missing.Delta=="—" && missing.Estimated=="—","no invented wiring length");
        Check(b.Parts[0].Left==10 && req.Distance==0 && req.Position==RailPosition.FromStart,"preview has no side effects");
        var spare=Add(b,3,0,0,6,true);
        b.Anchors.Add(new RailAnchor{Key=spare.Key,Point="34,0,0",Code="S1"});
        var ins=RailRecommend.Search(b,Request(RailMode.Insert,10,3)).First();
        Check(Close(ins.Plan.Request.Distance,31) && ins.Approx==1 && ins.Delta=="—","pending part ranked with schematic anchor");
        req.Margin=80;Check(RailRecommend.Search(b,req).Length==0,"no candidate when margins exceed length");
        bool cancelled=false;
        try{RailRecommend.Search(b,req,()=>{throw new OperationCanceledException();});}catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"recommendation cancellable");
    }
    public static int Main(){
        try{
            Packing();Move();Clash();Connections();Sweep();Recommendations();
            Console.WriteLine("ZBPlugins rail placement and wiring tests passed: "+count);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
