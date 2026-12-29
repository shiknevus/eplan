using System;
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

    internal static class PdfOutput {
        internal static string DirectoryFor(string link) {
            if (String.IsNullOrWhiteSpace(link) || !Path.IsPathRooted(link))
                throw new InvalidOperationException("无法确定当前工程的文件夹。");
            var folder = new DirectoryInfo(Path.GetDirectoryName(link));
            if (folder.Name.Equals("EPLAN", StringComparison.OrdinalIgnoreCase) && folder.Parent != null)
                folder = folder.Parent;
            return Path.Combine(folder.FullName, "doc", "output");
        }

        static string FileStem(string code) {
            var invalid = Path.GetInvalidFileNameChars();
            var stem = new string(code.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
            if (stem.Length == 0) return "未命名";
            // Windows also treats names such as CON.1.pdf as device names.
            if (Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9]) *\.", RegexOptions.IgnoreCase))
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

        internal static string Save(string folder, string code, DateTime time, Action<string> export) {
            string stem = FileStem(code);
            string suffix = time.ToString("_yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".pdf";
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pdf");
            try {
                export(temp);
                // PdfPages returns void. Check the framing before publishing with a no-overwrite move.
                CheckPdf(temp);
                for (int i = 1; ; i++) {
                    string tail = (i == 1 ? "" : "_" + i) + suffix;
                    int limit = Math.Min(255 - tail.Length, 259 - Path.Combine(folder, tail).Length);
                    if (limit <= 0) throw new PathTooLongException("PDF 输出目录路径过长。");
                    if (stem.Length > limit && Char.IsHighSurrogate(stem[limit - 1])) limit--;
                    string name = (stem.Length > limit ? stem.Substring(0, limit) : stem) + tail;
                    string path = Path.Combine(folder, name);
                    try {
                        File.Move(temp, path);
                        return name;
                    } catch (IOException) {
                        if (!File.Exists(path) && !Directory.Exists(path)) throw;
                    }
                }
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
