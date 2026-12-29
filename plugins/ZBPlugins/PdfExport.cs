using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;

namespace ZBPlugins {
    internal static class PageBooks {
        static string Designation(PagePropertyList properties, bool location) {
            try {
                // Main identifiers only, so +Prod.Cover and +Prod.Layout stay in one book.
                return location ? properties.DESIGNATION_LOCATION.ToString()
                                : properties.DESIGNATION_PLANT.ToString();
            } catch (EmptyPropertyException) { return ""; }
              catch (PropertyNotFoundException) { return ""; }
        }

        internal static BookKey Key(Page page) {
            var properties = page.Properties;
            return new BookKey(Designation(properties, false), Designation(properties, true));
        }
    }

    internal static class PdfExport {
        internal static string Write(Project project, string folder, Action<string> show) {
            var pages = project.Pages;
            if (pages.Length == 0) throw new InvalidOperationException("当前工程没有可导出的页面。");
            var time = DateTime.Now;
            var groups = pages.GroupBy(PageBooks.Key).ToArray();
            var files = new List<string>();
            var exporter = new Export();
            foreach (var group in groups) {
                var key = group.Key;
                string code = key.Code == "" ? Path.GetFileNameWithoutExtension(project.ProjectLinkFilePath) : key.Code;
                string label = key.Code == "" ? "无代号，使用工程名" : key.ToString();
                var book = new ArrayList(group.ToArray());
                show(String.Format("正在导出 {0}/{1}　{2}（{3} 页）", files.Count + 1, groups.Length, label, book.Count));
                try {
                    string name = PdfOutput.Save(folder, code, time, path =>
                        exporter.PdfPages(book, "", path, Export.DegreeOfColor.Color, false, "", false));
                    files.Add(name + "　" + book.Count + " 页（" + label + "）");
                    Module.Log("PDF " + label + " " + book.Count + " pages " + Path.Combine(folder, name));
                } catch (Exception ex) {
                    throw new InvalidOperationException(String.Format(
                        "导出 {0} 失败，已完成 {1}/{2} 份。\r\n{3}\r\n{4}", label, files.Count, groups.Length, folder, ex.Message), ex);
                }
            }
            return String.Format("已导出 {0} 份 PDF，共 {1} 页。\r\n{2}\r\n\r\n{3}",
                files.Count, pages.Length, folder,
                String.Join("\r\n", files.Take(12))) + (files.Count > 12 ? "\r\n其余文件请在输出目录查看。" : "");
        }

        internal static bool Execute(ActionCallingContext ctx) {
            string silent = "";
            try {
                ctx.GetParameter("SILENT", ref silent);
                var selection = new SelectionSet { LockProjectByDefault = false, LockSelectionByDefault = false };
                var project = selection.GetCurrentProject(false);
                if (project == null) throw new InvalidOperationException("请先在页导航器中激活要导出的工程。");
                string folder = PdfOutput.DirectoryFor(project.ProjectLinkFilePath);
                if (silent == "1") {
                    ctx.AddParameter("RESULT", Write(project, folder, s => {}));
                    return true;
                }
                string result;
                using (var progress = new Eplan.EplApi.Base.Progress("SimpleProgress")) {
                    progress.SetAllowCancel(false);
                    progress.BeginPart(100, Module.PdfTitle);
                    try {
                        progress.ShowImmediately();
                        result = Write(project, folder, s => progress.SetActionText(s));
                    } finally { progress.EndPart(true); }
                }
                MessageBox.Show(result, Module.PdfTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            } catch (Exception ex) {
                Module.Log(ex.ToString());
                if (silent != "1") MessageBox.Show(ex.Message, Module.PdfTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
    }

    public class PdfAction : IEplAction {
        public bool OnRegister(ref string name, ref int n) { name = Module.Pdf; n = 25; return true; }
        public bool Execute(ActionCallingContext ctx) { return PdfExport.Execute(ctx); }
        public void GetActionProperties(ref ActionProperties p) {}
    }
}
