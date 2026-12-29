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
            Check(PdfOutput.DirectoryFor(@"D:\Y044\EPLAN\Y044.elk") == @"D:\Y044\doc\output", "EPLAN directory");
            Check(PdfOutput.DirectoryFor(@"D:\.eplanprj\2026\Y042\EPLAN\Y042.elk") ==
                  @"D:\.eplanprj\2026\Y042\doc\output", "project under year folder");
            Check(PdfOutput.DirectoryFor(@"D:\.eplanprj\2026\Yedz\EPLAN\edz_edit_cd.elk") ==
                  @"D:\.eplanprj\2026\Yedz\doc\output", "project folder differs from link name");
            Check(PdfOutput.DirectoryFor(@"D:\图纸\测试.elk") == @"D:\图纸\doc\output", "standalone project");
            Check(new BookKey("Y044", " Prod ").Code == "Y044_Prod", "plant and location");
            Check(new BookKey("A", " ").Code == "A", "missing location");
            Check(new BookKey(null, "A").Code == "A", "missing plant");
            Check(new BookKey(null, "").Code == "", "both missing");
            var mixed = new[] { new BookKey("A", "B"), new BookKey("B", "B"), new BookKey("A", "B"),
                                new BookKey("A", "C"), new BookKey("", "A"), new BookKey("A", "") };
            Check(mixed.GroupBy(x => x).Select(g => g.Count()).SequenceEqual(new[] { 2, 1, 1, 1, 1 }), "mixed designations");

            // Exercise the build folder, which can have different permissions from %TEMP%.
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ZBPlugins-" + Guid.NewGuid().ToString("N"));
            var time = new DateTime(2026, 1, 2, 3, 4, 5);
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
                Check(PdfOutput.Save(folder, new BookKey("Y044", "Prod").Code, time, write) ==
                      "Y044_Prod_20260102_030405.pdf", "complete file name");
                Check(Directory.GetFiles(folder).Length == 5, "temporary files left over");
                Console.WriteLine("PDF output tests passed.");
            } finally {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
