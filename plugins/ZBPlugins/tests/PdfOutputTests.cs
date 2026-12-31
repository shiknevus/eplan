using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ZBPlugins {
    internal static class PdfOutputTests {
        static void Check(bool ok, string description) {
            if (!ok) throw new Exception(description);
        }

        static void Main() {
            Check(PdfOutput.DirectoryFor(@"D:\Panel7\EPLAN\Panel7.elk") == @"D:\Panel7\doc\output", "EPLAN directory");
            Check(PdfOutput.DirectoryFor(@"D:\Drawings\2026\LineB\EPLAN\LineB.elk") ==
                  @"D:\Drawings\2026\LineB\doc\output", "project under year folder");
            Check(PdfOutput.DirectoryFor(@"D:\Drawings\2026\Parts\EPLAN\Workshop.elk") ==
                  @"D:\Drawings\2026\Parts\doc\output", "project folder differs from link name");
            Check(PdfOutput.DirectoryFor(@"D:\图纸\测试.elk") == @"D:\图纸\doc\output", "standalone project");
            Check(new BookKey("Panel7", " Cabinet ").Code == "Panel7_Cabinet", "plant and location");
            Check(new BookKey("A", " ").Code == "A", "missing location");
            Check(new BookKey(null, "A").Code == "A", "missing plant");
            Check(new BookKey(null, "").Code == "", "both missing");
            var mixed = new[] { new BookKey("A", "B"), new BookKey("B", "B"), new BookKey("A", "B"),
                                new BookKey("A", "C"), new BookKey("", "A"), new BookKey("A", "") };
            Check(mixed.GroupBy(x => x).Select(g => g.Count()).SequenceEqual(new[] { 2, 1, 1, 1, 1 }), "mixed designations");

            // Exercise the build folder, which can have different permissions from %TEMP%.
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ZBPlugins-" + Guid.NewGuid().ToString("N"));
            var time = new DateTime(2026, 1, 2, 3, 4, 5);
            var specs=mixed.Select((key,i)=>new PdfPage{Index=i,Name="Page "+i,Description="",Selected=i==2 || i==5,
                Current=i==0,Key=key}).ToArray();
            var plan=new PdfPlan("工程",folder,specs){Time=time,Color=PdfColor.Gray};
            Check(plan.Files().Length==5 && plan.Preview(plan.Files()[0])=="A_B_20260102_030405.pdf","default split and time");
            plan.Books.Clear();plan.Books.Add(mixed[0]);plan.Template="图_{分册}_{序号}.pdf";
            var group=plan.Files().Single();
            Check(group.Code=="图_A_B_01" && group.Pages.Select(p=>p.Index).SequenceEqual(new[]{0,2}),"specified book maintains order");
            plan.Range=PdfRange.Selected;plan.Timestamp=false;plan.Template="自定义_{工程}";
            Check(plan.Preview(plan.Files().Single())=="自定义_工程.pdf" && plan.Files().Single().Pages.Select(p=>p.Index)
                .SequenceEqual(new[]{2,5}),"navigator pages only");
            plan.Pages.Clear();
            try{plan.Files();throw new Exception("silently expanded empty selection");}catch(InvalidOperationException){}
            plan.Range=PdfRange.Whole;
            Check(plan.Files().Single().Pages.SequenceEqual(specs),"whole project");
            plan.Template=@"..\outside";
            try{plan.Files();throw new Exception("accepted path as file name");}catch(ArgumentException){}
            plan.Template="{未知}";
            try{plan.Files();throw new Exception("accepted unknown token");}catch(ArgumentException){}
            const string suffix = "_20260102_030405.pdf";
            const string sample = "%PDF-1.7\n%%EOF\n";
            Action<string> write = path => File.WriteAllText(path, sample, Encoding.ASCII);
            try {
                string name = PdfOutput.Save(folder, "柜A:01. ", time, write);
                Check(name == "柜A_01" + suffix, "timestamp and invalid characters");
                File.AppendAllText(Path.Combine(folder, name), "existing");
                Check(PdfOutput.Save(folder, "柜a/01", time, write) == "柜a_01_2" + suffix, "collision");
                Check(File.ReadAllText(Path.Combine(folder, name)) == sample + "existing", "no overwrite");
                Check(PdfOutput.Save(folder, "CON.1", time, write) == "_CON.1" + suffix, "reserved name");
                string longName = PdfOutput.Save(folder, new string('X', 300), time, write);
                Check(longName.EndsWith(suffix) && Path.Combine(folder, longName).Length < 260, "long code");
                try {
                    PdfOutput.Save(folder, "Bad", time, path => File.WriteAllText(path, "%PDF-1.7\n"));
                    throw new Exception("accepted truncated export");
                } catch (InvalidDataException) {}
                try {
                    PdfOutput.Save(folder, "Abort", time, path => { write(path); throw new OperationCanceledException(); });
                    throw new Exception("swallowed export exception");
                } catch (OperationCanceledException) {}
                Check(PdfOutput.Save(folder, new BookKey("Panel7", "Cabinet").Code, time, write) ==
                      "Panel7_Cabinet_20260102_030405.pdf", "complete file name");
                Check(Directory.GetFiles(folder).Length == 5, "temporary files left over");
                Check(PdfOutput.Save(folder,"CON",time,write,false)=="_CON.pdf","reserved file name without timestamp");
                Check(PdfOutput.Save(folder,"CON",time,write,false)=="_CON_2.pdf","collision without timestamp");
                const string stp="ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('CONFIG_CONTROL_DESIGN'));\nENDSEC;\nDATA;\n#1 = CARTESIAN_POINT('',(0.,0.,0.));\nENDSEC;\nEND-ISO-10303-21;";
                Action<string> step=path=>File.WriteAllText(Path.Combine(path,"native.step"),stp,Encoding.ASCII);
                Check(PdfOutput.SaveStep(folder,"Cab_A3/A1",time,step)=="Cab_A3_A1_20260102_030405.stp","safe STEP name");
                Check(PdfOutput.SaveStep(folder,"Cab_A3_A1",time,step)=="Cab_A3_A1_2_20260102_030405.stp","safe STEP collision");
                try{PdfOutput.SaveStep(folder,"Bad",time,path=>File.WriteAllText(Path.Combine(path,"a.stp"),"ISO-10303-21;"));
                    throw new Exception("accepted truncated STEP");}catch(InvalidDataException){}
                try{PdfOutput.SaveStep(folder,"Abort",time,path=>{step(path);throw new OperationCanceledException();});
                    throw new Exception("ignored STEP cancel");}catch(OperationCanceledException){}
                Check(Directory.GetDirectories(folder).Length==0 && Directory.GetFiles(folder).Length==9,"STEP staging cleanup");
                Console.WriteLine("PDF and STP output tests passed.");
            } finally {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
