using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.DataModel;

// Read-only probe: DocumentType enum values, report-block API, report blocks of the target project -> s8/rbprobe_out.txt
public class RbProbe
{
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; var o = new StringBuilder(); string err = "";
        using (new LockingStep()) {
            try {
                Type dt = typeof(Project).Assembly.GetTypes().First(t=>t.FullName=="Eplan.EplApi.DataModel.DocumentTypeManager+DocumentType");
                foreach (var v in Enum.GetValues(dt)) o.Append("DT "+(int)v+" "+v+"\n");
                Type rep = AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>{ try { return a.GetTypes(); } catch { return new Type[0]; } }).First(t=>t.FullName=="Eplan.EplApi.HEServices.Reports");
                foreach (var m in rep.GetMethods()) if (m.Name.IndexOf("Block")>=0 || m.Name.StartsWith("Get")) o.Append("REP "+m+"\n");
                foreach (var p in typeof(Project).GetProperties()) if (p.Name.IndexOf("Report")>=0) o.Append("PRJ "+p+"\n");
                string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim();
                Project prj = new ProjectManager().OpenProjects.First(p=>string.Equals(p.ProjectLinkFilePath,tgt,StringComparison.OrdinalIgnoreCase));
                object r = Activator.CreateInstance(rep);
                var gm = rep.GetMethods().FirstOrDefault(m=>m.Name=="GetAllReportBlocks" || (m.Name.StartsWith("Get") && m.Name.Contains("ReportBlocks")));
                if (gm != null) {
                    var pars = gm.GetParameters(); o.Append("USING "+gm+"\n");
                    object res = pars.Length==1 ? gm.Invoke(r,new object[]{prj}) : gm.Invoke(r, pars.Select(p=>p.ParameterType==typeof(Project)?(object)prj:(p.ParameterType.IsValueType?Activator.CreateInstance(p.ParameterType):null)).ToArray());
                    foreach (var b in (System.Collections.IEnumerable)res) {
                        var bt = b.GetType(); Func<string,string> G = n => { try { var pp=bt.GetProperty(n); return pp==null?"-":(""+pp.GetValue(b,null)); } catch (Exception e) { return "!"+e.Message; } };
                        o.Append("RB type="+G("Type")+" form="+G("FormName")+" structure="+G("StructureIdentifier")+" "+G("Description")+"\n");
                    }
                }
            } catch (Exception ex) { err = (ex.InnerException??ex).Message; }
        }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\rbprobe_out.txt", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"err\":\""+err.Replace("\"","'").Replace("\\","/")+"\"}", new UTF8Encoding(false));
    }
}
