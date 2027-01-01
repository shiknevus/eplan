using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using ZBPlugins;
using ZBPlugins.Edz;

// No active project or parts database. The only write targets are disposable
// local directories, including the SQLite cache and the test archive outputs.
internal static class EdzTests {
    static int assertions;
    static readonly CancellationToken None=CancellationToken.None;
    static void Check(bool ok,string note){
        assertions++;if(!ok)throw new Exception("EDZ: "+note);
    }
    static void Reject<T>(Action run,string message) where T:Exception{
        try{run();}catch(T){Check(true,message);return;}
        throw new Exception("Accepted "+message);
    }
    static byte[] Text(string s){return Encoding.UTF8.GetBytes(s);}
    static byte[] Macro(int kind,string contents=""){
        string pair=" MacroFuncType=\""+kind+"\" VariantId=\"0\"";
        return Text("<EplanPxfRoot Type=\"WindowMacro\"><EplPxfDir><EplPxfDirEntry"+pair+
            "/></EplPxfDir><MacroVariant"+pair+">"+contents+"</MacroVariant></EplanPxfRoot>");
    }
    static void Safety(){
        foreach(string path in new[]{@"..\evil.xml",@"C:\tmp\m",@"\\h\m","a/../q","a//b","t.txt:evil","x\\CON",
            "$(MD_MACROS)\\a","a*.xml","file \\.","a\nb","sub\\x. ","x?.ema"})
            Reject<InvalidDataException>(()=>EdzPath.Literal(path),"locator "+path);
        Check(EdzPath.Member(@"vendor\\a%2Fb.png")==@"vendor\\a%2Fb.png","literal legacy locator");
        Reject<InvalidDataException>(()=>EdzPath.Member(@"vendor\\..\evil"),"duplicate separator traversal");
        Reject<XmlException>(()=>EdzPath.Xml(Text("<!DOCTYPE foo [<!ENTITY a 'x'>]><foo>&a;</foo>")),"DTD");
        Reject<InvalidDataException>(()=>Review.MacroTypes(Text("<other/>")),"foreign macro");
        Reject<InvalidDataException>(()=>Review.MacroTypes(Text(Encoding.UTF8.GetString(Macro(10))
            .Replace("MacroVariant MacroFuncType=\"10\"","MacroVariant MacroFuncType=\"1\""))),"directory mismatch");
        Check(Review.MacroTypes(Macro(10)).Single()=="10_0","3D");
        var shape=new string('5',5*Archive.MB);
        byte[] bytes=Macro(10,"<O229 A2983=\""+shape+"\"/>");
        string before=EdzPath.Hash(bytes);
        Check(Review.MacroTypes(bytes).Single()=="10_0" && before==EdzPath.Hash(bytes),"large shape is immutable");
        Reject<XmlException>(()=>Review.MacroTypes(Macro(10,"<O229 A2983=\""+shape+"<\"/>")),"bad CAD attribute");
        Reject<XmlException>(()=>Review.MacroTypes(Macro(10,"<O229 A2983=\""+shape+"\"/>"+"<bad>")),"truncated variant");
        using(var stream=new MacroStream(new MemoryStream(bytes)))
        using(var xml=XmlReader.Create(stream)){
            while(xml.Read())if(xml.Name=="O229")Check(xml.GetAttribute("A2983").Length<20000,"bounded CAD attribute");
        }
        Check(ToolRules.CsvCell(" =1+1").StartsWith("\"'"),"CSV formula escape");
        Reject<InvalidDataException>(()=>PinData.Parse("1,1,2,3,0,0,0"),"zero direction");
        Reject<InvalidDataException>(()=>PinData.Parse("1,1,2,NaN,1,1,1"),"non-finite coordinate");
        Reject<InvalidDataException>(()=>PinData.Parse("a,1,2,3,0,0,1\nA,1,2,3,0,1,0"),"duplicate point");
        Reject<InvalidDataException>(()=>PinData.Parse("A,1,2"),"short point");
        var pin=PinData.Parse("端子\tX\tY\tZ\tU\tV\tW\n1\t0\t0\t1\t3\t4\t0").Single();
        Check(Math.Abs(pin.U-.6)<1e-9 && Math.Abs(pin.V-.8)<1e-9,"normalised direction");
        var pattern=new XElement("terminal",pin.Xml(0));var alternate=new XElement(pattern);
        alternate.Elements().First().SetAttributeValue("pos",1);
        Check(PatternShape.Geometry(pattern)==PatternShape.Geometry(alternate),"ignore EPLAN row renumbering");
        alternate.Elements().First().SetAttributeValue("name","01");
        Check(PatternShape.Geometry(pattern)!=PatternShape.Geometry(alternate),"preserve leading zero in point names");
        alternate.Elements().First().SetAttributeValue("name","1");alternate.Elements().First().SetAttributeValue("xdir",-.6);
        Check(PatternShape.Geometry(pattern)!=PatternShape.Geometry(alternate),"changed direction");
        var hole=XElement.Parse("<construction><drillingPosition dimension1='8' xpos='1'/></construction>");
        alternate=new XElement(hole);alternate.Elements().First().SetAttributeValue("dimension1",8.5);
        Check(PatternShape.Geometry(hole)!=PatternShape.Geometry(alternate),"hole size changed");
        using(var cancelled=new CancellationTokenSource()){
            cancelled.Cancel();
            Reject<OperationCanceledException>(()=>Catalogue.Scan(new[]{"."},null,cancelled.Token),"cancelled scan");
        }
    }
    static Package Sample(EdzWork work,string id){
        var model=work.At("test_"+id+".ema");
        EdzPath.NewFile(model,Macro(10));
        var spec=new StepSpec{Number=id,Model="Model "+id,Order="ORDER_"+id,Description="测量件",
            Pins=PinData.Parse("A\t1\t2\t3\t0\t1\t0"),Folder="Test",Maker="Maker"+id};
        var p=spec.Assemble(model,null,10,20,30,work);
        p.Article.SetAttributeValue("P_ARTICLE_DESCR1","en_US@Test;zh_CN@测量件;");
        p.Article.Add(new XElement("variant",new XAttribute("P_ARTICLE_VARIANT","2")));
        return p;
    }
    static void Standards(EdzWork work){
        using(var p=Sample(work,"UNIT")) {
            var row=new PartRow{Number=p.Number};Parts.LoadFields(row,p.Article);
            var edit=new Standard(row){Number="B-007",Order="007",Model="updated",Description="中文",Group="组一",Folder=@"ZB\Parts"};
            edit.Apply(p);
            Check(p.Number=="B-007" && p.Field("P_ARTICLE_PARTNR")==p.Number && p.Variants.Length==2,"rekey all variants");
            Check(p.Field("P_ARTICLE_DESCR1")=="zh_CN@中文;en_US@Test;","preserve translations");
            Check(p.Field("P_ARTICLE_ORDERNR")=="007" && p.Field("P_ARTICLE_GROUPNUMBER")=="组一","update fields");
            Check(p.Field("P_ARTICLE_MACRO")==@"$(MD_MACROS)\ZB\Parts\007_3D.ema","macro variable");
            Check(p.Contents().ContainsKey(@"items\macro\ZB\Parts\007_3D.ema"),"manifest remap");
            Check(Review.Check(p).All(f=>!f.Blocking),"valid repack");
            var other=new Standard(new PartRow{Number="NEW"}){Order="007",Folder=edit.Folder};
            Reject<InvalidDataException>(()=>Standard.Validate(new[]{edit,other}),"same order file conflict");
            other.Stem="007-R";Standard.Validate(new[]{edit,other});
            other.Number="b-007";Reject<InvalidDataException>(()=>Standard.Validate(new[]{edit,other}),"repeated number");
            p.Article.SetAttributeValue("P_ARTICLE_REF_CONSTRUCTION_NAME","Hole001");
            var add=work.At("supplement.xml");
            EdzPath.NewFile(add,Text("<patterns><construction P_PART_CONSTRUCTION_NAME=\"Hole001\"/>"+
                "<terminal P_PART_TERMINAL_NAME=\"UNIT_CP\"><terminalPosition name=\"B\"/></terminal></patterns>"));
            var extra=new Supplement(add);extra.Apply(p,false);extra.Apply(p,true);
            Check(p.Groups.Count()==2 && p.Points.Single().Attribute("name").Value=="A","supplement preserves previous terminal");
            Check(p.Contents().Keys.Any(x=>x.EndsWith(".construction.xml")),"drilling entry");
            var macro=p.Files.Keys.Single();p.Files[macro]=new Payload(Macro(1));
            Check(Review.Check(p).Any(x=>x.Blocking && x.Group=="3D 宏"),"broken 3D type");
            p.Files.Remove(macro);
            Check(Review.Check(p).Any(x=>x.Blocking),"missing macro");
            Reject<InvalidDataException>(()=>p.Contents(),"incomplete archive");
        }
    }
    static void Select(){
        var a=new PartRow{Number="A",Order="007",Maker="Eplan",Flags=Resources.Schematic};
        var b=new PartRow{Number="a",Order="008",Type="Motor",Flags=Resources.Model};
        a.Source=b.Source=new SourceFile(typeof(EdzTests).Assembly.Location);
        var c=new Catalogue();c.Rows.AddRange(new[]{a,b});c.ByNumber=c.Rows.ToLookup(r=>r.Number,EdzPath.Names);
        var list=new PartSelection();list.Set(b,true);list.Set(a,true);list.Set(b,true);
        Check(list.Selected().SequenceEqual(new[]{b,a}),"A and B order");
        Check(PartSelection.Filter(c,c.Rows,new[]{"007","PLAN"},1,2,false,None).Single()==a,"words and duplicate");
        Check(PartSelection.Filter(c,c.Rows,new string[0],3,2,true,None).Single()==b,"3D filter");
        Check(PartSelection.Filter(c,c.Rows,new string[0],0,2,true,None).First()==b,"sort");
        list.Set(b,false);Check(list.Count==1 && list.Has(a),"mark hidden");
    }
    static void WriteZip(string path,Dictionary<string,Payload> data){
        using(var file=File.Open(path,FileMode.CreateNew))
        using(var zip=new ZipArchive(file,ZipArchiveMode.Create)){
            foreach(var pair in data){
                using(var writer=zip.CreateEntry(pair.Key.Replace('\\','/')).Open())
                using(var src=pair.Value.Open())src.CopyTo(writer);
            }
        }
    }
    static void Archives(EdzWork work) {
        var file=work.At("来源 一.edz");var legacy=work.At("old.edz");var cache=work.At("cache");
        using(var p=Sample(work,"A"))
        using(var b=Sample(work,"B"))
        using(var extra=Sample(work,"C"))
        using(var spare=Sample(work,"D")){
            p.Article.Add(new XElement("partposition",new XAttribute("partnr","B")),
                new XElement("accessoryposition",new XAttribute("partnr","C"),new XAttribute("necessary","0")));
            foreach(var other in new[]{b,extra,spare}){
                p.Main.Parent.Add(new XElement(other.Main));
                foreach(var m in other.Metadata)p.Metadata.Add(m.Key,m.Value);
                foreach(var entry in other.Files)p.Files.Add(entry.Key,entry.Value);
            }
            Archive.Save(file,p.Contents());
            Reject<IOException>(()=>p.Save(file),"no overwrite");
            WriteZip(legacy,p.Contents());
        }
        string digest=EdzArchive.Digest(file);
        LastSources.Save(cache,new[]{file});
        LastSources.Save(cache,new[]{legacy,file});
        Check(LastSources.Load(cache).SequenceEqual(new[]{legacy,file}),"reopen last sources in order");
        Check(!ArchiveCompare.Difference(file,legacy,None).Any(),"same catalogue in two archive formats");
        Reject<InvalidDataException>(()=>ArchiveCompare.Difference(file,file,None),"compare file with itself");
        var first=Catalogue.Scan(new[]{file,file,legacy},cache,None);
        Check(first.Rows.Count==8 && first.Files==2 && first.Issues.Count==0 && first.Rows.All(x=>x.Error==""),"7z + zip "+String.Join(" ",first.Issues));
        var selected=first.Rows.First(x=>x.Source.Path==file && x.Number=="A");
        var v=first.Rows.First(x=>x.Source.Path==legacy && x.Number=="A");
        var selection=new PartSelection();selection.Set(selected,true);selection.Set(v,true);
        var cached=Catalogue.Scan(new[]{file,legacy},cache,None);selection.Restore(cached);
        Check(cached.Cached==2 && selection.Count==2 && selection.Selected()[0].Source.Path==file,"cache selection");
        Check(cached.Rows.All(r=>r.Pattern==r.Number+"_CP" && r.Variants=="1 / 2"),"cache fields");
        using(var pack=PackageReader.Open(selected))
        using(var compare=PackageReader.Open(v))
        using(var withExtras=PackageReader.Open(selected,true)){
            Check(pack.Articles.Count()==2 && withExtras.Articles.Count()==3,"mandatory vs optional references");
            Check(!pack.Contents().Keys.Any(k=>k.Contains("ORDER_D") || k.Contains("ORDER_C")),"remove unrelated assets");
            Check(Compare.Difference(pack,compare).Count==0,"zip and 7z equal");
            compare.Article.SetAttributeValue("P_ARTICLE_TYPENR","Changed");
            compare.Points.Single().SetAttributeValue("xpos",2);
            var key=compare.Files.Keys.First();compare.Files[key]=new Payload(Macro(10,"<changed/>"));
            var changes=Compare.Difference(pack,compare);
            Check(changes.Any(r=>r.Item.Contains("xpos")) && changes.Any(r=>r.Item.Contains("SHA-256")) &&
                changes.Any(r=>r.Item.Contains("TYPENR")),"attribute, pin and asset comparison");
            Reject<InvalidDataException>(()=>new Standard(selected){Number="X"}.Apply(pack),"linked component rekey");
            var target=Destination.Local(work.At("trial.alk"));
            target.CheckIndependent(work.At("other.alk"));
            Reject<InvalidOperationException>(()=>target.CheckIndependent(target.File.ToUpperInvariant()),"active database as independent");
            Reject<InvalidOperationException>(()=>target.CheckIndependent(Path.Combine(work.Folder,".","trial.alk")+"|x"),"aliased active database");
            using(var staged=new ImportPlan(target)){
                var line=staged.Add(selected,pack,true);
                Check(line.Prepared && line.Part==null && line.Related.Single()=="B","large import keeps row summary only");
                line.Restore();
                Check(line.Part.Attribute("P_ARTICLE_PARTNR").Value=="A" && line.Variants.Length==2 &&
                    line.Dependencies.Count>0,"restore reviewed XML");
                line.Release();
                File.AppendAllText(Directory.GetFiles(staged.Work.Folder,"*.stage").Single(),"changed");
                Reject<IOException>(line.Restore,"spool tampering");
            }
            using(var plan=new ImportPlan(target)){
                var line=plan.Add(selected,pack);var other=plan.Add(v,compare);
                Check(!File.Exists(target.File) && line.Assets.Count==2 && !Directory.Exists(target.MacroRoot),"stage only");
                Check(line.Assets.All(x=>File.Exists(x.Temp)) && line.Part.Attribute("P_ARTICLE_MACRO").Value.StartsWith(target.MacroRoot),
                    "absolute isolated references");
                plan.Conflicts();Check(line.Error!="" && other.Error!="","import conflicts");
                var asset=line.Assets[0];asset.Install();Check(asset.Check(),"asset write");
                File.WriteAllText(asset.Path,"different");
                Reject<IOException>(()=>asset.Install(),"no file replacement");
                Directory.CreateDirectory(Path.ChangeExtension(target.File,".adb"));
                Reject<IOException>(plan.CheckTarget,"orphan database directory");
                Directory.Delete(Path.ChangeExtension(target.File,".adb"),false);
                EdzPath.NewFile(target.File,new byte[]{1});Reject<IOException>(plan.CheckTarget,"new database appeared");
            }
        }
        var result=Batch.Execute(new[]{selected,v},work.Folder,false,null,None);
        Check(result.Done==2 && result.Failed==0 && File.Exists(result.Log),"batch and log "+result.Summary(2));
        var paths=Directory.GetFiles(result.Directory,"*.edz");
        Check(paths.Length==2 && File.Exists(Path.Combine(result.Directory,"A_2.edz")),"parallel naming");
        var changeset=ArchiveCompare.Difference(file,paths[0],None);
        Check(changeset.Any(r=>r[0]=="移除" && r[1]=="部件" && r[2]=="C"),"whole archive tracks removed parts");
        Check(changeset.Any(r=>r[0]=="移除" && r[2].Contains("ORDER_D")),"whole archive tracks deleted resources");
        foreach(string path in paths){
            var one=Catalogue.Scan(new[]{path},null,None);
            Check(one.Rows.Count==2,"associated record in output");
            using(var lhs=PackageReader.Open(selected))
            using(var rhs=PackageReader.Open(one.ByNumber["A"].Single()))
                Check(!Compare.Difference(lhs,rhs).Any(),"round trip");
        }
        var solo=first.Rows.First(x=>x.Number=="D");
        var map=new Dictionary<PartRow,Standard>{{solo,new Standard(solo){Number="STANDARD-01",Order="CUSTOM"}}};
        var copied=Batch.Execute(new[]{solo},work.Folder,false,map,None);
        Check(Catalogue.Scan(new[]{copied.Directory},null,None).Rows.Single().Order=="CUSTOM","standard batch");
        Check(EdzArchive.Digest(file)==digest,"immutable source");
        using(var cts=new CancellationTokenSource()){
            var stopped=Batch.Execute(first.Rows,work.Folder,false,null,cts.Token,(m,n)=>cts.Cancel());
            Check(stopped.Canceled && stopped.Done==0 && File.Exists(stopped.Log),"cancel and partial log");
        }
        File.SetLastWriteTimeUtc(file,File.GetLastWriteTimeUtc(file).AddMinutes(-2));
        Reject<IOException>(()=>selected.Source.Check(true),"source replaced");
        Check(Catalogue.Scan(new[]{file,legacy},cache,None).Cached==1,"incremental refresh");
        var damaged=work.At("damaged.edz");File.WriteAllText(damaged,"broken");
        var mixed=Catalogue.Scan(new[]{file,damaged},cache,None);
        Check(mixed.Rows.Count==4 && mixed.Issues.Count==1,"one malformed file doesn't abort directory");
    }
    public static int Main(){
        try{
            Safety();Select();
            using(var work=new EdzWork()){
                Standards(work);
                if(EdzArchive.Executable!=null)Archives(work);
                else Console.WriteLine("7-Zip not installed, archive integration tests skipped.");
            }
            Console.WriteLine("EDZ management tests passed: "+assertions);return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
