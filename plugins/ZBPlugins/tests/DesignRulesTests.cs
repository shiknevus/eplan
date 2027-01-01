using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ZBPlugins;
using ZBPlugins.Electrical;
using ZBPlugins.Wiring;

// Detached design checks must run without an EPLAN license or desktop.
internal static class DesignRulesTests {
    static int checks;
    static void Check(bool test,string message){
        if(!test)throw new Exception(message);checks++;
    }
    static void Refuse<T>(Action work,string message) where T:Exception{
        try{work();}catch(T){checks++;return;}
        throw new Exception(message);
    }
    static void Part(ZipArchive zip,string name,string xml){
        using(var s=zip.CreateEntry(name).Open())using(var w=new StreamWriter(s,new UTF8Encoding(false)))w.Write(xml);
    }
    static void Sheets(){
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".xlsx");
        try{
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create)){
                Part(zip,"xl/workbook.xml","<workbook xmlns:r='urn:r'><sheets><sheet name='接口 A' r:id='rId7'/></sheets></workbook>");
                Part(zip,"xl/_rels/workbook.xml.rels","<Relationships><Relationship Id='rId7' Type='urn:/worksheet' Target='/xl/worksheets/input.xml'/></Relationships>");
                Part(zip,"xl/sharedStrings.xml","<sst><si><r><t>接口</t></r><r><t>代号</t></r></si><si><t>A4/AP7/XS10</t></si></sst>");
                Part(zip,"xl/styles.xml","<styleSheet><numFmts><numFmt numFmtId='201' formatCode='00'/></numFmts><cellXfs><xf/><xf numFmtId='201'/></cellXfs></styleSheet>");
                Part(zip,"xl/worksheets/input.xml",
                    "<worksheet><sheetData><row r='2'><c r='A2' t='s'><v>0</v></c><c r='B2' t='inlineStr'><is><t>针脚</t></is></c>"+
                    "<c r='C2' t='inlineStr'><is><t>信号</t></is></c></row>"+
                    "<row r='3'><c r='A3' t='s'><v>1</v></c><c r='B3' s='1'><v>2</v></c><c r='C3' t='str'><f>TEXT(1)</f><v>RUN</v></c></row>"+
                    "<row r='4'><c r='B4' s='1'><v>3</v></c><c r='C4'><f>1/0</f></c></row>"+
                    "<row r='6'><c r='B6'><v>5</v></c></row></sheetData><mergeCells><mergeCell ref='A3:A4'/></mergeCells></worksheet>");
            }
            var data=InterfaceTable.Load(path);
            Check(data.Rows.Count==3 && data.Notes.Count==2,"xlsx formula cache and unread values");
            Check(data.Rows[0].Source=="接口 A!A3" && data.Rows[0].Pin=="02" && data.Rows[0].Signal=="RUN","xlsx rich text, style and source");
            Check(data.Rows[1].Device=="A4/AP7/XS10" && data.Rows[1].Pin=="03" && data.Rows[2].Device=="","strict vertical merge propagation");
            Refuse<OperationCanceledException>(()=>InterfaceTable.Load(path,()=>{throw new OperationCanceledException();}),"load cancellation");
            using(var file=new FileStream(path,FileMode.Truncate,FileAccess.Write))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create))Part(zip,"xl/workbook.xml","<!DOCTYPE root [<!ENTITY test 'data'>]><root>&test;</root>");
            Refuse<System.Xml.XmlException>(()=>InterfaceTable.Load(path),"DTD disabled");
        }finally{if(File.Exists(path))File.Delete(path);}
        var table=new InterfaceTable();
        table.Append(ScheduleReader.Delimited("发送柜接口,规格,接口代号,说明,接收柜接口,规格,接口代号,说明,保护盒接口,规格,接口代号,说明\r\n"+
            "\"a,\"\"b\"\"\",ST/OUT,A4/AP7/XS10,去往A3/A1/XS10,,,A5/AP3(V1-V46),备用,过流阈值,ST/IN,A3/A1/XS10,来自A4/AP7/XS10",',',"sheet"));
        Check(table.Rows.Count==3 && table.Rows[0].Description=="a,\"b\"","three independent blocks and quoted comma");
        Check(table.Rows[0].Direction=="OUT" && table.Rows[2].Direction=="IN" && table.Rows[2].Peer=="A4/AP7/XS10","direction and peer from schedule");
        Check(table.Rows[1].Range=="(V1-V46)" && table.Rows[1].Spare,"no automatic range expansion");
        var tsv=ScheduleReader.Delimited("设备位号\t针脚\t说明\nA\t01\t\"first\nsecond\"\nB\t02\tlast",'\t',"sheet");
        Check(tsv.Get(2,3)=="first\nsecond" && tsv.Get(4,2)=="02","multiline physical source numbers");
        Refuse<InvalidDataException>(()=>ScheduleReader.Delimited("a,b\n\"missing",',',"sheet"),"malformed quoted field");
        var s=new InputSheet("s");
        Check(InputSheet.Column(27)=="AA" && InputSheet.Column(16384)=="XFD","xlsx column labels");
        Refuse<InvalidDataException>(()=>s.Set(10000000,2,"x"),"invalid address");
    }
    static Contact Pin(CircuitBook b,long id,string name,string pin,int index=0){
        var p=new Contact{Device=name,Function=id,Index=index,Pin=pin,Limit=1,Kind="Plug",Connector=true};
        b.Pins.Add(p.Key,p);return p;
    }
    static void Circuits(){
        var b=new CircuitBook();
        var a=Pin(b,1,"=P+A4-AP7-XS10","01");a.Direction="OUT";
        var m=Pin(b,2,"=P+A4-XT01:1","a");var n=Pin(b,2,"=P+A4-XT01:1","b",1);
        var z=Pin(b,3,"=P+A3-A1-XS10","01");z.Direction="IN";
        var dup=Pin(b,4,"=Q+A4-AP7-XS10","01");
        var other=Pin(b,5,"=P+A4-AP7-XS1","01");
        var x=Pin(b,6,"=P+A4-DB1","01");x.Plug="X1";x.Caption="备用";
        var y=Pin(b,7,"=P+A4-DB1","01");y.Plug="X2";
        m.Forward.Add(n.Key);n.Forward.Add(m.Key);
        b.Add(new CircuitWire{Id=100,A=a,B=m,Signal="RUN",Potential="24V"});
        b.Add(new CircuitWire{Id=101,A=n,B=z,Signal="RUN",Cable="W4",Core="5"});
        b.Complete();
        Check(!m.Duplicate && !n.Duplicate && !x.Duplicate && !y.Duplicate && x.Reserved,"opposite sides and plugs do not conflict");
        var trace=b.Trace(a,true);
        Check(trace.Count==3 && trace.Last().To==z && trace.Last().Wire.CableCore=="W4 / 5","trace endpoints and cable core");
        Check(b.Trace(a,false).Count==1 && b.Trace(other,true).Count==0,"no jump by substring or common name");
        var index=new InterfaceIndex(b);
        var r=new InterfaceRow{Device="=P+A4-AP7-XS10",Pin="01",Peer="A3/A1/XS10",PeerPin="01",Signal="RUN",Direction="OUT"};
        Check(index.Check(r).Pass && index.Check(r).Pins.Single()==a,"verified connection via terminal");
        var two=new InterfaceTable();
        two.Append(ScheduleReader.Delimited("接口代号,针脚,信号,电位,对端接口,对端插头,对端针脚\r\n=P+A4-AP7-XS10,01,RUN,24V,A3/A1/XS10,,01",',',"IO"));
        var pair=two.Rows.Single();
        Check(index.Check(pair).Pass && index.Check(pair).Export().Length==23 && pair.Potential=="24V" && pair.Signal=="RUN","independent potential and signal columns");
        pair.Potential="0V";
        Check(index.Check(pair).Problems.Single()=="电位不一致","potential mismatch does not hide a valid signal");
        pair.PeerPlug="X4";
        Check(index.Check(pair).Problems.Contains("对端插头未找到"),"peer plug is not ignored");
        pair.PeerPlug="";pair.Potential="";pair.Pin="";
        Check(index.Check(pair).Incomplete && !index.Check(pair).Pass,"missing pin is never marked verified");
        pair.Direction="IN";Check(!index.Check(pair).Incomplete && index.Check(pair).Unknown.Count>0,
            "one primary issue category per row without losing secondary details");
        r.Device="A4/AP7/XS10";
        Check(!index.Check(r).Pass && index.Check(r).Pins.Contains(dup),"ambiguous structure identifier");
        r.Device="=P+A4-AP7-XS10";r.Direction="IN";r.Signal="STOP";r.Peer="A4/AP7/XS1";
        Check(index.Check(r).Problems.Count==3,"independent direction signal and peer diagnostics");
        r.Direction="";r.Pin="1";Check(index.Check(r).Pins.Length==0,"zeroes preserved");
        r=new InterfaceRow{Device="A4/DB1",Pin="01",Plug="X1",Note="预留"};
        Check(index.Check(r).Pass && index.Check(r).Pins.Single()==x,"specific spare contact");
        r.Plug="";Check(!index.Check(r).Pass,"same pin different plugs ambiguous");
        r.Device="DB1";r.Plug="X1";Check(!index.Check(r).Pass,"short address requires review");
        r.Device="A4/DB1";r.Plug="X5";Check(index.Check(r).Problems.Any(t=>t.Contains("插头")),"wrong plug");
        var ends=new InterfaceRow{Device="A4/XT01",Pin="1"};
        Check(index.Check(ends).Pins.SequenceEqual(new[]{m,n}),"common terminal number preserves both ordered sides");
        ends.Pin="１ / Ｂ";
        Check(index.Check(ends).Pins.Single()==n,"side key normalized independently of terminal number");
        ends.Pin="1 / a";
        Check(index.Check(ends).Pins.Single()==m,"secondary lookup remains stable across repeated searches");
        var e=Pin(b,8,x.Device,"01");e.Plug="X1";
        b.Add(new CircuitWire{Id=102,A=z,B=a});b.Add(new CircuitWire{Id=103,A=z,B=x});b.Complete();
        Check(x.Duplicate && e.Duplicate && !y.Duplicate && z.Over,"duplicates and capacity");
        trace=b.Trace(a,true);
        Check(trace.Count==5 && trace.Any(q=>q.Seen) && trace.Any(q=>q.To==x),"branch and cycle terminates once");
        Check(x.State.Contains("预留已接"),"spare now in use");
        var terminal=new CircuitBook();
        var bank=Enumerable.Range(0,4).Select(i=>Pin(terminal,200,"=P+A-X1:3",""+(i+1),i)).ToArray();
        foreach(var side in bank){
            side.Terminal=true;side.Kind="Terminal";side.Forward.AddRange(bank.Where(q=>q!=side).Select(q=>q.Key));
        }
        terminal.Add(new CircuitWire{Id=10,A=bank[0],B=Pin(terminal,101,"=P+A-H1","1")});
        terminal.Add(new CircuitWire{Id=11,A=bank[1],B=Pin(terminal,102,"=P+A-H2","1")});
        terminal.Complete();
        var steps=terminal.Trace(bank[0],true);
        Check(bank.All(q=>q.Ways==2) && bank[3].OtherSide && steps.Count==5 && steps.All(t=>!t.Seen),
            "internal opposite-pin clique is neither a branch nor a loop");
        terminal.Add(new CircuitWire{Id=12,A=bank[2],B=Pin(terminal,103,"=P+A-H3","1")});
        terminal.Complete();
        Check(bank.Where(q=>q.Ways>2).Select(q=>q.Junction).Distinct().Count()==1 && terminal.Trace(bank[1],true).Count==6,
            "third external wire is one physical branch");
    }
    static WireRun Wire(long id,params XYZ[] points){
        return new WireRun{Id=id,Source=10,Destination=11,AKey="A",BKey="B",Number="W"+id,
            A=new Port{Key="A",Direction=1,Point=points.First()},B=new Port{Key="B",Direction=-1,Point=points.Last()},
            Selected=true,Complete=true,Points=points,Diameter=4,Radius=10,Length="0.1 m",Routed=true,Routing="RoutingWithNetwork"};
    }
    static void Process(){
        Check(WireGeometry.Millimetres("4,5 mm")==4.5 && WireGeometry.Millimetres("2.5 mm²")==0 &&
            WireGeometry.Millimetres("16 AWG")==0 && WireGeometry.Millimetres("NaN")==0,"do not turn area into OD");
        Check(WireGeometry.Guess("4-20 mA")=="模拟" && WireGeometry.Guess("L2")=="动力" && WireGeometry.Guess("RS-485")=="通信" &&
            WireGeometry.Guess("光纤")=="光纤" && WireGeometry.Guess("J5")=="","conservative category hints");
        Refuse<ArgumentException>(()=>new WireLimits{Warning=90,Full=80}.Validate(),"threshold order");
        var w=Wire(1,new XYZ(0,0,0),new XYZ(20,0,0),new XYZ(20,9,0),new XYZ(20,16,0),new XYZ(40,16,0));
        WireGeometry.Bends(w);
        Check(w.Findings.Count==1 && w.Findings.Single().Issue.Contains("弯曲"),"two adjacent bends need space on a shared straight");
        w.Radius=5;w.Findings.Clear();WireGeometry.Bends(w);Check(w.Findings.Count==0,"collinear runs merged for tangent checks");
        var u=Wire(2,new XYZ(0,0,0),new XYZ(5,0,0),new XYZ(0,0,0));WireGeometry.Bends(u);
        Check(u.Findings.Any(f=>f.Issue.Contains("折返")),"U-turn");
        var a=Wire(3,new XYZ(0,-8,0),new XYZ(0,0,0),new XYZ(100,0,0),new XYZ(100,-8,0));a.Group="动力";
        var b=Wire(4,new XYZ(2,-8,0),new XYZ(2,0,0),new XYZ(100,0,0),new XYZ(100,-8,0));b.Group="模拟";b.Selected=false;
        var c=Wire(5,b.Points);b.Cable=c.Cable="W100";c.Group="模拟";
        var tube=new WireNode{Id=20,Name="U1",Duct=true,Parent=21,Area=30,Slot=5,Finger=5,Allowed="动力",A=new XYZ(-15,0,0),B=new XYZ(120,0,0)};
        var book=new WireBook();book.Nodes[20]=tube;book.Rows.AddRange(new[]{a,b,c});
        foreach(var item in book.Rows){item.Nodes.Add(tube);WireGeometry.AddSlot(item,tube,item.Points[1],true);}
        a.Nodes.Add(tube);book.Analyse();var d=book.Ducts.Single();
        Check(d.Wires.Length==3 && d.Shells==2 && d.Entries==3 && Math.Abs(d.Effective-80*Math.PI/3)<.01,"all wires in denominator, distinct cable and route");
        Check(d.Warnings==3 && a.Findings.Any(f=>f.Issue.Contains("集中")),"same side entry cluster");
        Check(a.Findings.Any(f=>f.Issue.Contains("占用上限")) && b.Findings.Any(f=>f.Issue.Contains("通道规则")),"occupancy and explicit channel");
        Check(a.Findings.Any(f=>f.Issue.Contains("共用")) && b.Findings.Any(f=>f.Issue.Contains("重合")),"mixed power shared wire paths");
        tube.Opening=3;tube.Fill=56;book.Analyse();
        Check(book.Ducts[0].Effective==56 && !a.Findings.Any(f=>f.Issue.Contains("占用上限")),"native occupancy supersedes estimate");
        Check(a.Findings.Any(f=>f.Issue.Contains("余量不足") && f.At==1) && !a.Findings.Any(f=>f.Issue.Contains("集中")),"override replaces previous findings");
        tube.Fill=-1;c.Diameter=0;book.Analyse();d=book.Ducts[0];
        Check(d.Effective<0 && d.Missing==1 && d.Calculated>0 && a.Findings.Any(f=>f.Missing && f.Kind==WireMode.Duct),"incomplete OD gives only a lower bound");
        var x=Wire(6,new XYZ(0,0,0),new XYZ(100,0,0));x.Group="动力";
        var y=Wire(7,new XYZ(20,3,0),new XYZ(80,3,0));y.Group="控制";
        var cross=Wire(8,new XYZ(90,-50,0),new XYZ(90,50,0));cross.Group="控制";
        WireGeometry.Separate(new[]{x,y,cross},new WireLimits{Parallel=5},null);
        Check(y.Findings.Count==1 && x.Findings.Count==1 && cross.Findings.Count==0,"parallel only, not perpendicular crossing");
        var diagonal=Wire(71,new XYZ(100,100,0),new XYZ(0,0,0));diagonal.Group="动力";
        var shifted=Wire(72,new XYZ(20,20,3),new XYZ(60,60,3));shifted.Group="模拟";
        var away=Wire(73,new XYZ(100,100,3),new XYZ(140,140,3));away.Group="通信";
        WireGeometry.Separate(new[]{diagonal,shifted,away},new WireLimits{Parallel=5},null);
        Check(away.Findings.Count==0 && shifted.Findings.Single().Point.Value.Equals(new XYZ(40,40,3)) &&
            diagonal.Findings.Single().Point.Value.Equals(new XYZ(40,40,0)) && diagonal.Findings.Single().Advice.Contains("56.569"),
            "reversed parallel diagonals have a physical overlap midpoint, end-to-end segments do not");
        var phase=Wire(74,new XYZ(0,0,0),new XYZ(100,0,0));phase.Group="动力";
        var logic=Wire(75,new XYZ(5,4,0),new XYZ(35,4,0),new XYZ(35,0,0),new XYZ(75,0,0));logic.Group="控制";
        WireGeometry.Separate(new[]{phase,logic},new WireLimits{Parallel=6},null);
        Check(phase.Findings.Single().Issue.Contains("重合") && logic.Findings.Single().At==2 &&
            logic.Findings[0].Point.Value.Equals(new XYZ(55,0,0)),"choose closest parallel section, not first reported pair");
        WireGeometry.Obstacles(x,new[]{new Body(20,"near",new XYZ(30,1,-4),new XYZ(40,4,4)),
            new Body(30,"far",new XYZ(70,3,-4),new XYZ(80,4,4))},0,null);
        Check(x.Findings.Count(f=>f.Kind==WireMode.Clearance)==1 && x.Findings.Last().Issue.Contains("near"),"inflated device clearance");
        var review=new WireBook{Scoped=true};review.SelectedNodes.Add(61);
        review.Nodes.Add(61,new WireNode{Id=61,Manual=true,A=new XYZ(),B=new XYZ(50,0,0)});
        review.Nodes.Add(62,new WireNode{Id=62,Manual=true,A=new XYZ(51,0,0),B=new XYZ(80,0,0)});
        x.A.Direction=-1;x.B=null;review.Rows.Add(x);WirePreflight.Run(review);
        Check(review.Rows.Count==2 && review.Rows.Last().Selected && review.Rows.Last().Id==0,"selected manual segment gap");
        Check(x.Findings.Any(f=>f.Issue.Contains("相反")) && x.Findings.Any(f=>f.Issue.Contains("连接点不可用")) && !x.Available,"direction and missing endpoint");
        review.Rows.Clear();
        review.Nodes.Add(63,new WireNode{Id=63,Manual=true,A=new XYZ(50,-10,0),B=new XYZ(50,10,0)});
        WirePreflight.Run(review);
        Check(review.Rows.Count==0,"mid-segment tee is not a gap");
    }
    static void Guard(){
        var first=new WireRun{Diameter=3,Radius=9,Group="动力",GaugeOrigin="部件外径",RadiusOrigin="部件半径"};
        first.SetParameters(5,null,"通信");first.SetParameters(null,22,null);
        Check(first.Diameter==5 && first.Radius==22 && first.ManualGroup && first.Group=="通信","blank preserves prior override");
        var next=new WireRun{Diameter=3.2,GaugeOrigin="部件外径",Group="动力"};
        next.CopyOverrides(first);
        Check(next.Diameter==5 && next.Group=="通信" && next.Radius==22,"override carried across routing");
        next.SetParameters(0,0,"");first.SetParameters(0,0,"");
        Check(next.Diameter==3.2 && next.Radius==0 && next.RadiusOrigin=="" && !next.ManualGroup && next.Group=="动力" &&
            first.Diameter==3 && first.Radius==9 && first.RadiusOrigin=="部件半径","restoration uses each capture's own article or unknown");
        var before=new WireBook{Path="P",SpaceId=33,NetworkStamp="r1"};
        var live=new WireBook{Path="P",SpaceId=33,NetworkStamp="r1"};
        foreach(var b in new[]{before,live})b.Rows.AddRange(new[]{Wire(1,new XYZ(),new XYZ(100,0,0)),Wire(2,new XYZ(),new XYZ(100,0,0))});
        var ids=new long[]{1};var set=new HashSet<long>(ids);
        Check(WireGuard.Verify(before,live,ids).Single()==live.Rows[0],"current verified object");
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,new long[0]),"no implicit select all");
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,new long[]{1,1}),"no duplicate requests");
        before.Rows[0].Selected=false;
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,ids),"out-of-scope");
        before.Rows[0].Selected=true;live.ReadOnly=true;
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,ids),"read-only protection");
        live.ReadOnly=false;live.NetworkStamp="changed";
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,ids),"stale network");
        live.NetworkStamp="r1";live.Rows[0].Locked="protected";
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,ids),"protection rechecked");
        live.Rows[0].Locked="";live.Rows[0].Length="120 mm";
        Refuse<InvalidOperationException>(()=>WireGuard.Verify(before,live,ids),"unreviewed length change");
        WireGuard.CheckResult(before.Rows,live.Rows,set);
        Check(live.Rows[0].Delta(before.Rows[0])=="+20 mm","length conversion");
        live.Rows[0].Signal="unreviewed";
        Refuse<InvalidOperationException>(()=>WireGuard.CheckResult(before.Rows,live.Rows,set),"signal change during reroute");
        live.Rows[0].Signal=before.Rows[0].Signal;live.Rows[1].Potential="changed";
        Refuse<WireSideEffect>(()=>WireGuard.CheckResult(before.Rows,live.Rows,set),"unselected potential change");
        live.Rows[1].Potential=before.Rows[1].Potential;
        live.Rows[1].RouteIds=new long[]{3};
        Check(live.Rows[1].Comparison(before.Rows[1]).Contains("仅路径对象"),"node-only change");
        Refuse<WireSideEffect>(()=>WireGuard.CheckResult(before.Rows,live.Rows,set),"unselected path metadata cannot change");
        try{WireGuard.CheckResult(before.Rows,live.Rows,set);throw new Exception("missing rollback");}
        catch(WireSideEffect changed){
            Refuse<InvalidOperationException>(()=>changed.ReviewRollback(before,live,ids),"do not resume after a failed rollback");
            var restored=new WireBook{Path="P",SpaceId=33,NetworkStamp="r1"};
            restored.Rows.AddRange(new[]{Wire(1,new XYZ(),new XYZ(100,0,0)),Wire(2,new XYZ(),new XYZ(100,0,0))});
            before.Rows[1].SetParameters(3,10,"控制");before.Limits.Gap=2;
            restored.KeepParameters(before);
            changed.ReviewRollback(before,restored,ids);
            Check(restored.PreviousPick.SetEquals(ids) && restored.Review.SetEquals(new long[]{1,2}) &&
                restored.Reverted[2]=="仅路径对象更新" && restored.Reverted.Count==1,"reverted reason separate from approved selection");
            Check(restored.Rows[1].Diameter==3 && restored.Rows[1].Radius==10 && restored.Rows[1].Group=="控制" &&
                restored.Limits.Gap==2,"temporary rules survive rollback");
            restored.NetworkStamp="new";
            Refuse<InvalidOperationException>(()=>changed.ReviewRollback(before,restored,ids),"reverted network must match");
        }
        live.Rows[1].RouteIds=new long[0];live.Rows[0].Length="0 m";
        Refuse<InvalidOperationException>(()=>WireGuard.CheckResult(before.Rows,live.Rows,set),"refuse empty length");
        live.Rows[0].Length="120 mm";live.Rows[0].BKey="L2";
        Refuse<InvalidOperationException>(()=>WireGuard.CheckResult(before.Rows,live.Rows,set),"refuse endpoint change");
        live.Rows[0].BKey="B";live.Rows[0].Material="Other";
        Refuse<InvalidOperationException>(()=>WireGuard.CheckResult(before.Rows,live.Rows,set),"refuse part replacement");
    }
    static int Main(){
        try{
            Sheets();Circuits();Process();Guard();
            Console.WriteLine("ZBPlugins electrical design and wiring tests passed: "+checks);return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
