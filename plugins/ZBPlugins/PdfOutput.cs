using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZBPlugins {
    // Group on both raw fields. Joined or sanitized file names need not be unique.
    internal struct BookKey {
        internal readonly string Plant, Location;
        internal BookKey(string plant, string location) {
            Plant = (plant ?? "").Trim();
            Location = (location ?? "").Trim();
        }
        internal string Code {
            get { return Plant == "" ? Location : Location == "" ? Plant : Plant + "_" + Location; }
        }
        public override string ToString() {
            return (Plant == "" ? "" : "=" + Plant) + (Location == "" ? "" : "+" + Location);
        }
    }

    internal enum PdfRange { Whole, Books, Selected }
    internal enum PdfColor { Color, Gray, Black }
    internal sealed class PdfPage {
        internal int Index;
        internal BookKey Key;
        internal string Name,Description;
        internal bool Selected,Current;
    }
    internal sealed class PdfFile {
        internal PdfPage[] Pages;
        internal string Label,Code;
    }
    // Operate on the original project order. A filtered view is never an
    // implicit page selection and cannot change the order of a PDF.
    internal sealed class PdfPlan {
        internal readonly string Project;
        internal readonly PdfPage[] All;
        internal readonly IGrouping<BookKey,PdfPage>[] Groups;
        internal readonly HashSet<BookKey> Books;
        internal readonly HashSet<int> Pages;
        internal PdfRange Range=PdfRange.Books;
        internal PdfColor Color=PdfColor.Color;
        internal string Folder,Template="{分册}";
        internal bool Timestamp=true;
        internal DateTime Time=DateTime.Now;

        internal PdfPlan(string project,string folder,PdfPage[] pages) {
            if(pages.Length==0)throw new InvalidOperationException("当前工程没有可导出的页面。");
            Project=project;Folder=folder;All=pages;
            Groups=pages.GroupBy(p=>p.Key).ToArray();
            Books=new HashSet<BookKey>(Groups.Select(g=>g.Key));
            Pages=new HashSet<int>(pages.Where(p=>p.Selected).Select(p=>p.Index));
            if(Pages.Count==0)Pages.UnionWith(pages.Where(p=>p.Current).Select(p=>p.Index));
        }
        internal static string BookLabel(BookKey key){return key.Code==""?"无代号，使用工程名":key.ToString();}
        internal PdfFile[] Files() {
            var result=Range==PdfRange.Books?
                Groups.Where(g=>Books.Contains(g.Key)).Select(g=>new PdfFile{Pages=g.ToArray(),Label=BookLabel(g.Key)}).ToArray():
                new[]{new PdfFile{Label=Range==PdfRange.Whole?"全工程":"所选页",
                    Pages=Range==PdfRange.Whole?All:All.Where(p=>Pages.Contains(p.Index)).ToArray()}};
            if(result.Length==0 || result[0].Pages.Length==0)
                throw new InvalidOperationException(Range==PdfRange.Books?"请至少勾选一册。":"请至少勾选一页。");
            var name=(Template??"").Trim();
            if(name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-4).TrimEnd();
            if(name.TrimEnd('.',' ').Length==0 || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new ArgumentException("请填写有效的文件名，路径请填在输出目录中。");
            const string pattern=@"\{(工程|分册|序号)\}";
            if(Regex.Replace(name,pattern,"").IndexOfAny(new[]{'{','}'})>=0)
                throw new ArgumentException("文件名仅支持 {工程}、{分册} 和 {序号}。");
            if(result.Length>1 && !name.Contains("{分册}") && !name.Contains("{序号}"))name+="_{分册}";
            for(int i=0;i<result.Length;i++) {
                var file=result[i];
                string code=file.Pages[0].Key.Code;
                if(code=="" || Range!=PdfRange.Books)code=Project;
                file.Code=PdfOutput.FileStem(Regex.Replace(name,pattern,m=>m.Value=="{工程}"?Project:
                    m.Value=="{分册}"?code:(i+1).ToString("00",CultureInfo.InvariantCulture)));
            }
            return result;
        }
        internal string Preview(PdfFile file) {
            return file.Code+(Timestamp?Time.ToString("_yyyyMMdd_HHmmss",CultureInfo.InvariantCulture):"")+".pdf";
        }
    }

    internal static class PdfOutput {
        internal static string DirectoryFor(string link) {
            if (String.IsNullOrWhiteSpace(link) || !Path.IsPathRooted(link))
                throw new InvalidOperationException("无法确定当前工程的文件夹。");
            var folder = new DirectoryInfo(Path.GetDirectoryName(link));
            if (folder.Name.Equals("EPLAN", StringComparison.OrdinalIgnoreCase) && folder.Parent != null)
                folder = folder.Parent;
            return Path.Combine(folder.FullName, "doc", "output");
        }

        internal static string FileStem(string code) {
            var invalid = Path.GetInvalidFileNameChars();
            var stem = new string(code.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
            if (stem.Length == 0) return "未命名";
            // Windows also treats names such as CON.1.pdf as device names.
            if (Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]) *(\.|$)", RegexOptions.IgnoreCase))
                stem = "_" + stem;
            return stem;
        }

        static void CheckPdf(string path) {
            using (var file = File.OpenRead(path)) {
                var buffer = new byte[1024];
                if (file.Read(buffer, 0, 5) != 5 || Encoding.ASCII.GetString(buffer, 0, 5) != "%PDF-")
                    throw new InvalidDataException("EPLAN 没有生成有效的 PDF。");
                file.Position = Math.Max(0, file.Length - buffer.Length);
                int count = file.Read(buffer, 0, buffer.Length);
                if (!Encoding.ASCII.GetString(buffer, 0, count).TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal))
                    throw new InvalidDataException("EPLAN 导出的 PDF 不完整。");
            }
        }

        static string Publish(string temp,string folder,string code,string suffix) {
            string stem = FileStem(code);
            for (int i = 1; ; i++) {
                string tail = (i == 1 ? "" : "_" + i) + suffix;
                int limit = Math.Min(255 - tail.Length, 259 - Path.Combine(folder, tail).Length);
                if (limit <= 0) throw new PathTooLongException("输出目录路径过长。");
                if (stem.Length > limit && Char.IsHighSurrogate(stem[limit - 1])) limit--;
                if (limit==0)throw new PathTooLongException("输出目录路径过长。");
                string name = (stem.Length > limit ? stem.Substring(0, limit) : stem) + tail;
                string path = Path.Combine(folder, name);
                try {
                    File.Move(temp, path);
                    return name;
                } catch (IOException) {
                    if (!File.Exists(path) && !Directory.Exists(path)) throw;
                }
            }
        }

        internal static string Save(string folder, string code, DateTime time, Action<string> export,bool timestamp=true) {
            string suffix = (timestamp?time.ToString("_yyyyMMdd_HHmmss", CultureInfo.InvariantCulture):"") + ".pdf";
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pdf");
            try {
                export(temp);
                // PdfPages returns void. Check the framing before publishing with a no-overwrite move.
                CheckPdf(temp);
                return Publish(temp,folder,code,suffix);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        static void CheckStep(string path) {
            using(var file=File.OpenRead(path)) {
                var buffer=new byte[16384];
                string head=Encoding.ASCII.GetString(buffer,0,file.Read(buffer,0,buffer.Length));
                file.Position=Math.Max(0,file.Length-1024);
                string tail=Encoding.ASCII.GetString(buffer,0,file.Read(buffer,0,1024));
                if(!head.StartsWith("ISO-10303-21;",StringComparison.Ordinal) ||
                   !head.Contains("FILE_SCHEMA") || !Regex.IsMatch(head,@"\bDATA;\s*#\d+\s*=") ||
                   !Regex.IsMatch(tail,@"ENDSEC;\s*END-ISO-10303-21;\s*\z"))
                    throw new InvalidDataException("STP 文件缺少数据或未完整导出。");
            }
        }
        // EPLAN chooses the native file name. Isolate each export so duplicate
        // and sanitized space names cannot overwrite each other's geometry.
        internal static string SaveStep(string folder,string code,DateTime time,Action<string> export) {
            var stage=Path.Combine(folder,".zb_"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try {
                export(stage);
                var files=Directory.GetFiles(stage).Where(IsStep).ToArray();
                if(files.Length!=1)throw new InvalidDataException("当前布局空间生成了 "+files.Length+" 个 STP 文件，请核对空间与导出设置。");
                CheckStep(files[0]);
                return Publish(files[0],folder,code,time.ToString("_yyyyMMdd_HHmmss",CultureInfo.InvariantCulture)+".stp");
            }finally{
                if(Directory.Exists(stage)) {
                    foreach(var file in Directory.GetFiles(stage).Where(IsStep))File.Delete(file);
                    if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
                }
            }
        }
        static bool IsStep(string path) {
            string ext=Path.GetExtension(path);
            return String.Equals(ext,".stp",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(ext,".step",StringComparison.OrdinalIgnoreCase);
        }
    }
}
