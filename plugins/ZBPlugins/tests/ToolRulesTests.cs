using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using System.Collections.Generic;
using ZBPlugins;

internal static class ToolRulesTests {
    static int checks=0;
    static void Test(bool ok,string message) {
        checks++;
        if(!ok) throw new Exception(message);
    }
    static void Reject(string leaf) {
        bool bad=false;
        try{EdzArchive.SafeLeaf(leaf);}catch(InvalidDataException){bad=true;}catch(ArgumentException){bad=true;}
        Test(bad,"非法文件名 "+leaf);
    }
    static void RejectValue(Action action,string message) {
        bool rejected=false;
        try{action();}catch(ArgumentException){rejected=true;}catch(InvalidDataException){rejected=true;}
        catch(InvalidOperationException){rejected=true;}catch(DirectoryNotFoundException){rejected=true;}
        Test(rejected,message);
    }
    static void AuditDisplay() {
        var report=new AuditReport("Demo","Demo.elk") {Pages=13,Books=2,Views=4,Pairs=61,PlainText="完整文本"};
        var first=report.Review("布局图","模型视图已过期","=P+R/7","个","请更新视图。","编号","方向");
        first.Add(1001,"正视");
        report.Review("布局图","模型视图已过期","=P+R/7","个","请更新视图。","编号","方向").Add(1002,"后视");
        report.Review("布局图","模型视图已过期","=P+R/8","个","请更新视图。","编号","方向").Add(1003,"左视");
        Test(report.Groups.Count==2 && first.Rows.Count==2 && first.CountText=="2 个","按页合并过期视图");
        Test(first.Match("1002").Single()[1]=="后视","只列出匹配的明细");
        Test(first.Match(" =p+r/7 ").Count()==2 && first.Match("1003").Count()==0,"范围匹配且隔离不同页");
        Test(first.Match("").Count()==2 && first.Match("方向").Count()==2,"清除筛选和列名匹配");
        report.Limited("报表","用量","分组","18 行","缺少单位。","请确认表格。");
        report.Summary("报表","用量","分组","22 行","计数。","数据","数量").Add("供料",22);
        Test(report.Groups.Count==4 && report.Groups.Count(g=>g.Section==AuditSection.Review)==2,"汇总和未比对与问题分离");
        Test(report.Groups[2].CountText=="18 行" && report.Groups[3].CountText=="22 行" && report.PlainText=="完整文本","报表结果与静默输出");
        Test(AuditReport.LengthDelta("1.21 m","1264 mm")=="+0.054 m","线长正差值");
        Test(AuditReport.LengthDelta("64 cm","530 mm")=="-0.11 m","线长负差值");
        Test(AuditReport.LengthDelta("20","1.2 m")=="—" && AuditReport.LengthDelta("","1.2 m")=="—","无单位或无长度不推断差值");
        Test(AuditReport.LengthDelta("0.001 m","1 mm")=="0 m","等长异单位");
        RejectValue(()=>first.Add(1),"核查行列数检查");
        RejectValue(()=>report.Review("布局图","模型视图已过期","=P+R/7","个","请更新视图。","编号"),"分组列定义检查");
        var wires=report.Review("连接","线长不一致","多线与三维","对","请核对线长。","线号","来源");
        wires.Add("12","对象 345").Add("X12","对象 112");
        Test(report.ExactIdentifier(AuditSection.Review," 12 ") && !report.ExactIdentifier(AuditSection.Summary,"12"),"完整编号仅在当前分类内优先匹配");
        Test(wires.Match("12",true).Single()[0]=="12" && wires.Match("12").Count()==2,"线号精确搜索和部分匹配");
        Test(!first.Match("12",true).Any() && wires.Match("x12",true).Count()==1,"完整线号不误匹配其他字段");
        var skipped=ToolRules.LabelSkips("Q2（同名位号）,B3（投影重叠）,Q2（同名位号）");
        Test(skipped.Contains("同名位号，跳过 2 项") && skipped.Contains("Q2 ×2") && skipped.Contains("投影重叠，跳过 1 项"),"跳过原因合并与数量");
        Test(ToolRules.LabelSkips("")=="" && ToolRules.LabelSkips("AB5").Contains("AB5"),"空列表或旧版引擎提示");
    }

    static void NativeDesignations() {
        Test(Math.Abs(ToolRules.PaperHeight(4.05,10,12.5)-0.405)<1e-6,"标注明确的字高优先");
        Test(ToolRules.PaperHeight(-1,10,12.5)==1.25,"按图层继承字高");
        Test(ToolRules.PaperHeight(0,5,0)==0 && ToolRules.PaperHeight(2,0,0)==0 &&
            ToolRules.PaperHeight(2,double.NaN,0)==0 && ToolRules.PaperHeight(double.PositiveInfinity,1,0)==0,
            "未知字高或视图比例不可猜测");
        Test(!ToolRules.SmallLabel(0) && !ToolRules.SmallLabel(1.5) && ToolRules.SmallLabel(1.49),"只调整已知且低于阈值的纸面文字");
        foreach(double scale in new[]{0.5,1,2,5,10,20,50}) {
            double h=ToolRules.PaperHeight(4.05,scale,0);
            Test(ToolRules.SmallLabel(h)==(scale>=5),"相同模型字高随比例变化 "+scale);
            double adjusted=ToolRules.PaperHeight(ToolRules.LabelHeight*scale,scale,0);
            Test(!ToolRules.SmallLabel(adjusted) && Math.Abs(adjusted-2.2)<1e-6,"调整后可重复检查 "+scale);
        }
        Test(!ToolRules.OutsideBody(10,10,2,2.2,5,5,15,15),"器件内部不画指引线");
        Test(!ToolRules.OutsideBody(10,17,2,2.2,5,5,15,15),"位号与轮廓没有足够箭头间距");
        Test(ToolRules.OutsideBody(10,18,2,2.2,5,5,15,15) &&
            ToolRules.OutsideBody(10,2,2,2.2,5,5,15,15),"自动识别上方和下方位号");
        Test(ToolRules.OutsideBody(19,10,2.5,2.2,5,5,15,15) &&
            !ToolRules.OutsideBody(19,10,4,2.2,5,5,15,15),"侧方按实际字宽避让");
        Test(!ToolRules.OutsideBody(19,10,2,2.2,5,5,4,15),"失效投影不可添加引线");
        Test(ToolRules.BareLeaderGap(0.09,3.5,1.9) && ToolRules.BareLeaderGap(-0.08,2.7,1.9),"同行居中的手工位号");
        Test(!ToolRules.BareLeaderGap(0.3,4,2) && !ToolRules.BareLeaderGap(0,7,2) &&
            !ToolRules.BareLeaderGap(0,1.6,2) && !ToolRules.BareLeaderGap(0,3,1.1),"跳过偏置、距离过长、箭头空间不足和小字");
        const string key="=区域+柜-主机3-XT01";
        foreach(string value in new[]{"XT01","-XT01"," 主机3-XT01 ","-主机3-XT01",key})
            Test(ToolRules.MatchesDevice(key,value),"按完整设备名或同一后缀匹配 "+value);
        foreach(string value in new[]{null,"","-","01","XT1","-其他-XT01","-XT01:L","=区域+其他-主机3-XT01","XT01\n备注"})
            Test(!ToolRules.MatchesDevice(key,value),"不把自定义文字当成设备名 "+value);
    }

    static void Paths() {
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Library-"+Guid.NewGuid().ToString("N"));
        string folder=Path.Combine(root,"厂商","Model"),other=Path.Combine(root,"Other");
        Directory.CreateDirectory(folder);Directory.CreateDirectory(other);
        string first=Path.Combine(folder,"Common.ema"),second=Path.Combine(other,"Common.ema");
        string map=Path.Combine(root,"rules.tsv");
        try {
            File.WriteAllText(first,"<EplanPxfRoot Type='WindowMacro'><EplPxfDir><EplPxfDirEntry MacroFuncType='7' VariantId='2'/><EplPxfDirEntry MacroFuncType='3' VariantId='0'/></EplPxfDir></EplanPxfRoot>");
            File.WriteAllText(second,"<EplanPxfRoot Type='WindowMacro'><MacroVariant MacroFuncType='6' VariantId='1'/></EplanPxfRoot>");
            Test(EdzArchive.Variants(first)=="3_0,7_2" && EdzArchive.Variants(second)=="6_1","新旧窗口宏结构");
            Test(LibraryPaths.MacroReference(@"$(MD_MACROS)\厂商\Model\Common.ema",root)==@"厂商\Model\Common.ema","EPLAN 宏变量");
            Test(LibraryPaths.Under(root,"厂商/Model/Common.ema")==first,"多层相对路径");
            Test(LibraryPaths.WindowName("Main.EMA")=="Main.EMA","无固定后缀");
            Test(LibraryPaths.MacroReference(first,root)==@"厂商\Model\Common.ema","库内绝对路径转相对");
            foreach(string path in new[]{@"..\Outside.ema",@"tmp\..\Outside.ema",@"\root.ema","C:local.ema",
                @"C:\other.ema",@"\\server\share\test.ema",@"lib\\name.ema",@"x\CON.ema",@"$(MD_MACROS)\test.ema",
                "bad.ema:stream","sub/./file.ema","sub./file.ema","100%.ema","macro.emp",".ema","  "})
                RejectValue(()=>LibraryPaths.WindowName(path),"应拒绝路径 "+path);
            RejectValue(()=>LibraryPaths.FromRoot(root,root+"-other\\x.ema"),"相似根目录");
            string issue;
            var lib=new MacroLibrary(root,root);
            Test(lib.Find(@"Archived\Common.ema",null,out issue)==null&&issue.Contains("不唯一"),"同名冲突");
            Test(lib.Find(@"Other\COMMON.EMA",null,out issue)==@"Other\Common.ema","优先原相对路径");
            var narrowed=new MacroLibrary(root,folder);
            Test(narrowed.Find(@"C:\old\Common.ema",null,out issue)==@"厂商\Model\Common.ema","按子目录匹配唯一文件");
            Test(narrowed.Find(@"C:\old\Common.ema",@"Other\Common.ema",out issue)==null,"不越过所选目录");
            Test(narrowed.Find("old.ema",@"厂商\Model\Common.ema",out issue)!=null,"重命名清单");
            Test(MacroMapping.Load("")==null,"未指定清单时可正常工作");
            string one="Article\tP1\t22145\told.ema\t$(MD_MACROS)\\Other\\Common.ema\tOrder\t";
            File.WriteAllLines(map,new[]{one+"1",one+"2","Space\t7\tRack\told.ema\tOther\\Common.ema",
                "Box\t7\t/12\told.ema\tOther\\Common.ema\tDefinition\tGraphics\t1\t7"});
            var mappings=MacroMapping.Load(map);
            Test(mappings.Count==4,"对象类型、部件变型分开核对");
            string draft=Path.Combine(root,"draft.tsv");
            try {
                MacroMapping.WriteDraft(draft,mappings.Values);
                var saved=File.ReadAllLines(draft);
                Test(saved.All(s=>s.StartsWith("#")),"改名草稿默认全部停用");
                File.WriteAllLines(draft,saved.Where(s=>s.IndexOf('\t')>=0).Select(s=>s.Substring(1)));
                Test(MacroMapping.Load(draft).Values.Select(s=>s.Draft()).OrderBy(v=>v).SequenceEqual(
                    mappings.Values.Select(s=>s.Draft()).OrderBy(v=>v)),"校准清单导出再导入");
            } finally {if(File.Exists(draft))File.Delete(draft);}
            File.WriteAllLines(map,new[]{one+"1",one+"1"});
            RejectValue(()=>MacroMapping.Load(map),"重复清单记录");
            File.WriteAllText(map,"Article\tP1\t22009\ta\tb\t\t1");
            RejectValue(()=>MacroMapping.Load(map),"未授权的部件属性");
            string recipe="PN\tV\tOrder\tcommon.ema\t\t\tA.edz\t"+new String('a',64)+"\tPN.part.xml\t6_0\t\t-";
            File.WriteAllText(map,recipe);
            Test(EdzArchive.Catalog(map).Single().Part=="PN","可选清单中没有固定部件和数量");
            File.WriteAllText(map,recipe.Replace("A.edz",@"..\A.edz"));
            RejectValue(()=>EdzArchive.Catalog(map),"源包路径穿越");
            File.WriteAllText(map,recipe.Replace(new String('a',64),"invalid"));
            RejectValue(()=>EdzArchive.Catalog(map),"无效的版本摘要");
            File.WriteAllText(map,"<patterns><terminal P_PART_TERMINAL_NAME='p'><terminalPosition/></terminal></patterns>");
            Test(EdzArchive.Patterns(map).ContainsKey("p"),"自选连接点文件");
            Test(EdzArchive.Patterns("").Count==0,"无需补充图样");
        } finally {
            foreach(string f in new[]{first,second,map})if(File.Exists(f))File.Delete(f);
            foreach(string dir in new[]{folder,Path.GetDirectoryName(folder),other,root})Directory.Delete(dir,false);
        }
    }
    static void Reports() {
        Test(ToolRules.NextPage("&Log/001","&Log/002"),"前导零");
        Test(ToolRules.NextPage("/5","/5.1") && ToolRules.NextPage("/5.2","/6"),"数字子页");
        Test(!ToolRules.NextPage("/4","/6") && !ToolRules.NextPage("+A/4","+B/5"),"不跨结构、跳号合并");
        Test(!ToolRules.NextPage("/1","/1.0") && !ToolRules.NextPage("/1.2","/2.3"),"不猜测页码");
        Test(!ToolRules.NextPage("/4.note","/5"),"不从非数字子页推断连续范围");
        Test(ToolRules.PageParent("07")=="" && ToolRules.PageNumber("07")=="07","无结构页号");
        string block="[20000<11064,0,0,0,0,0,0,0,0,%%_%%,0,0,0,0,0>]";
        Test(ToolRules.ReportField(11901,1,"hello") && ToolRules.ReportField(11901,1000,"test"),"补充字段可用范围");
        Test(!ToolRules.ReportField(11901,0,"test") && !ToolRules.ReportField(11901,1001,"a"),"限制无效字段");
        Test(ToolRules.ReportField(11091,2,block+"/"+block) && ToolRules.ReportField(11091,100,block),"不同块属性及索引");
        Test(!ToolRules.ReportField(11091,101,block) && !ToolRules.ReportField(11091,1,"Action") &&
             !ToolRules.ReportField(11091,1,block+"[x]") && !ToolRules.ReportField(22003,1,"a"),"拒绝非页属性和未知格式");
        var rules=new AuditRules();
        Test(rules.Resolve("Custom","r","P","&Log/1",true).Role=="wires","自由表名");
        Test(rules.Resolve("Any","","","&Log/1",false).Role=="parts","未指定对应表时不猜测");
        Test(rules.Resolve("One","Cab_MX","P","/1",false).Group==rules.Resolve("Two","Cab_DL","P","/9",false).Group,"同筛选分组");
        Test(rules.Resolve("One","Cab_MX","P","/1",false).Group!=rules.Resolve("Two","Cab_DL","Q","/9",false).Group,"不同高层分开");
        var configured=AuditRules.Parse(XElement.Parse("<audit strictBooks='true'><book location='West'/><group name='R'/>"+
            "<address from='+OLD-' to='+NEW-'/><form name='Vendor A' role='wires' group='R' lengthUnit='mm'>"+
            "<column field='length' x='4.25'/><column field='code' property='20001'/></form></audit>"));
        var form=configured.Resolve("Vendor A","","","/3",true);
        Test(form.Group=="R" && form.Columns["length"].X==4.25 && form.Columns["code"].Property==20001,"自定义列映射");
        Test(configured.RequiredBooks.Single()=="West" && configured.StrictBooks && configured.RequiredGroups.Single()=="R","按需严格检查");
        Test(configured.NormalizeAddress("+OLD-X1")=="+NEW-X1" && rules.NormalizeAddress("+OLD-X1")=="+OLD-X1","地址规则仅按需应用");
        var split=AuditRules.Parse(XElement.Parse("<audit><form name='F' role='parts'/>"+
          "<form name='F' filter='Input' role='materials' group='Bay'/>"+
          "<form name='F' filter='Output' role='supply' group='Bay'/></audit>"));
        Test(split.Resolve("F","Input","A","/1",false).Role=="materials" &&
          split.Resolve("F","Output","A","/1",false).Role=="supply","同一张表不同筛选分别配对");
        Test(split.Resolve("F","All","B","/2",false).Role=="parts","其他筛选回到表格默认规则");
        RejectValue(()=>configured.Resolve("Vendor A","","","/1",false),"规则类型冲突");
        RejectValue(()=>AuditRules.Parse(XElement.Parse("<audit><form name='X'><column field='qty'/></form></audit>")),"无效列");
        Test(AuditRules.Metres("1,2 m","")==1.2m&&AuditRules.Metres("250毫米","")==.25m&&AuditRules.Metres("25","cm")==.25m,"长度换算");
        Test(!AuditRules.Metres("250","").HasValue&&!AuditRules.Metres("2pcs","m").HasValue,"未识别的单位不累计");
        Test(AuditRules.DifferentColor("BN","Wire（红）") && AuditRules.DifferentColor("BU","K(绿色)") &&
            !AuditRules.DifferentColor("RD","Wire(红)") && !AuditRules.DifferentColor("NA","K(红)"),"多个颜色代码与未知值");
    }
    static void Grids() {
        var grid=DetailGrid.Create(10,21,new[]{18.6,27.3,54.1},4.8,2);
        var lines=grid.X.Select(x=>new[]{x,grid.Y[0],x,grid.Y.Last()}).Concat(
            grid.Y.Select(y=>new[]{grid.X[3],y,grid.X[0],y})).ToList();
        var found=DetailGrid.Detect(lines).Single();
        Test(found.Count==2 && found.Contains(2,2,found.MidX(2),found.MidY(2)),"自定义三列表格");
        Test(!DetailGrid.Detect(lines.Skip(1)).Any(),"缺失竖线");
        Test(!DetailGrid.Detect(lines.Concat(lines.Take(1))).Any(),"重复竖线");
        Test(!DetailGrid.Detect(lines.Concat(lines.Skip(4).Take(1))).Any(),"重复横线");
        Test(DetailGrid.HeaderFields(new[]{"Description","Location","Device tag"}).SequenceEqual(new[]{DetailGrid.Field.Description,DetailGrid.Field.Location,DetailGrid.Field.Tag}),"表头换序");
        Test(DetailGrid.HeaderFields(new[]{"位号","安装位置","位号"})==null,"重复表头");
        RejectValue(()=>DetailGrid.Create(0,0,new[]{0.0,20,30},5,2),"零列宽");
        Test(DetailGrid.HeaderFields(new[]{"数量","部件编号"}).First()==DetailGrid.Field.Quantity,"两列明细");
        Test(DetailGrid.HeaderFields(new[]{"Location","订货号","位号","变体","Part no.","Qty","描述","备注"}).Last()==DetailGrid.Field.Unknown,"保留自定义列");
        Test(DetailGrid.HeaderFields(new[]{"部件号","Part","Qty"})==null,"相同含义的列不混用");
        Test(DetailGrid.HeaderFields(new[]{"Alpha","Beta"})==null && DetailGrid.HeaderFields(new[]{"Alpha","Beta"},true)!=null,"手动指定陌生表头");
        foreach(var n in new[]{2,4,5,7,9}) {
            var wide=DetailGrid.Create(17,5,Enumerable.Range(0,n).Select(i=>18.0+i).ToArray(),4.0,4);
            var ws=wide.X.Select(x=>new[]{x,wide.Y[0],x,wide.Y.Last()}).Concat(
                wide.Y.Select(y=>new[]{wide.X.Last(),y,wide.X[0],y})).ToList();
            var result=DetailGrid.Detect(ws).Single();
            Test(result.Columns==n && result.Count==4 && result.X.SequenceEqual(wide.X),"多列表格识别 "+n);
        }
    }
    static void Main() {
        string why;
        var options=new ToolRules.DirectionOptions{First="1",Second="2"};
        Test(ToolRules.Direction("1;2","",0,-25,4,options,out why)=="(上);(下)","优先判断 Z");
        Test(ToolRules.Direction("2;1","",0,9,3,options,out why)=="(下);(上)","反向顺序和 Y 判断");
        Test(ToolRules.Direction("1;2","（上）;（下）",0,10,-5,options,out why)=="(下);(上)","全角标记");
        Test(ToolRules.Direction("1; 3; 2;4",";注释;;备用",0,-8,0,options,out why)=="(下);注释;(上);备用","保留其余槽位");
        Test(ToolRules.Direction("1;2","现场;备用",0,0,5,options,out why)==null&&why.Contains("人工"),"保留人工说明");
        Test(ToolRules.Direction("1;2","",0,3.0,-3.0,options,out why)==null,"等于阈值");
        Test(ToolRules.Direction("2;1;2","",0,10,0,options,out why)==null,"重复连接点");
        Test(ToolRules.Direction("1;3","",0,0,5,options,out why)==null,"缺少连接点");
        Test(ToolRules.Direction("2;1","",0,double.NaN,5,options,out why)==null,"非有限坐标");
        Test(ToolRules.Direction("1;2","(上);(下)",0,0,5,options,out why)=="(上);(下)","重复执行");
        var auto=new ToolRules.DirectionOptions{Threshold=1.5,Upper="T",Lower="B"};
        Test(ToolRules.Direction("b;a","",0,0,2,auto,out why)=="T;B","按任意点名配对");
        Test(ToolRules.Direction("L;R;X","",0,5,0,auto,out why)==null,"多点端子不猜测");
        Test(ToolRules.Direction("L;R","",0,1.5,0,auto,out why)==null,"自定义间距");
        Test(ToolRules.Direction("L;R",";;;",0,5,0,auto,out why)=="T;B;;","保留尾部槽位");
        var axis=new ToolRules.DirectionOptions{Upper="U",Lower="D"};
        foreach(string s in new[]{"+X","-X","+Y","-Y","+Z","-Z"}) {
            axis.Axis=s;
            Test(ToolRules.Direction("A;B","",7,-8,9,axis,out why)==(new[]{"+X","-Y","+Z"}.Contains(s)?"U;D":"D;U"),"安装方向 "+s);
        }
        axis.Axis="-X";
        Test(ToolRules.Direction("A;B","",0,8,10,axis,out why)==null,"仅按指定轴判断");
        axis.Axis="other";
        RejectValue(()=>axis.Validate(),"无效坐标轴");
        Test(ToolRules.DeviceTag("=B+Z-1T_02.A",false)=="1T_02.A" && ToolRules.DeviceTag("-K19",false)=="K19","设备不限前缀");
        Test(ToolRules.DeviceTag("=A+X-23",false)==null && ToolRules.DeviceTag("=A+X-23",true)=="23","显式指定纯数字设备");
        Test(ToolRules.DeviceTag("-PE",true)=="PE" && ToolRules.DeviceTag("-X\t5",true)==null,"选中未编号设备与无效字符");
        Test(ToolRules.FileName("A:B/1. ")=="A_B_1","文件名");
        Test(ToolRules.FileName("con.edz")=="_con.edz","系统保留名");
        foreach(string name in new[]{@"..\a.edz",@"C:\a.edz","NUL.edz","x.","@list","-so","bad:name"," "})Reject(name);
        Test(EdzArchive.SafeLeaf("红色_200A-1.edz")=="红色_200A-1.edz","中文文件名");
        Test(ToolRules.CsvCell("a\"b\nc")=="\"a\"\"b c\"","CSV 引号和换行");
        foreach(char c in "=+-@")Test(ToolRules.CsvCell("\t"+c+"A").StartsWith("\"'"),"CSV 公式");
        // A native EDZ can carry a main article, several related articles and definitions.
        var manifest=XDocument.Parse("<manifest><packages><package type='part' key='A'><items>"+
            "<item name='part' locator='A.part.xml'/></items></package><package type='part' key='B'><items>"+
            "<item name='part' locator='B.part.xml'/></items></package><package type='propertydefinition' key='Q'/>"+
            "</packages></manifest>");
        Func<string,XDocument> lookup=file=>XDocument.Parse("<partsmanagement><part P_ARTICLE_PARTNR='"+
            file.Substring(0,1)+"'><variant P_ARTICLE_VARIANT='1'/></part></partsmanagement>");
        EdzArchive.ValidateManifest(manifest,"A","1",lookup);
        EdzArchive.ValidateManifest(manifest,"B","1",lookup);
        bool rejected=false;
        try{EdzArchive.ValidateManifest(manifest,"C","1",lookup);}catch(InvalidDataException){rejected=true;}
        Test(rejected,"缺少主件");
        rejected=false;
        try{EdzArchive.ValidateManifest(manifest,"A","2",lookup);}catch(InvalidDataException){rejected=true;}
        Test(rejected,"错误变型");
        rejected=false;
        try{EdzArchive.ValidateManifest(manifest,"B","1",f=>lookup("B.part.xml"));}catch(InvalidDataException){rejected=true;}
        Test(rejected,"关联件身份不一致");
        var parent=manifest.Root.Element("packages");
        parent.Add(new XElement(parent.Element("package")));
        rejected=false;
        try{EdzArchive.ValidateManifest(manifest,"A","1",lookup);}catch(InvalidDataException){rejected=true;}
        Test(rejected,"多条主件记录");
        Paths();
        Reports();
        AuditDisplay();
        NativeDesignations();
        Grids();
        Test(typeof(ToolRules).Assembly.GetManifestResourceNames().SequenceEqual(new[]{"ZBPlugins.ReportDefaults.xml"}),"不内嵌工程清单");
        using(var stream=ToolRules.Resource("ReportDefaults.xml")){
            var defaults=XElement.Load(stream).Elements("Setting").ToDictionary(n=>(string)n.Attribute("name"));
            Test(defaults["Action"].Value==""&&defaults["StartPage"].Value==""&&defaults["FormName"].Value=="","空模板");
        }
        Console.WriteLine("ZBPlugins general rules tests passed: "+checks);
    }
}
