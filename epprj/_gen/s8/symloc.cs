using System;
using System.IO;
using System.Linq;
using System.Text;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.DataModel;

// Read-only: plain symbol references (corners, T nodes) with location on the pages in s8/symloc_pages.txt -> s8/symloc_out.tsv
public class SymLoc
{
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; var o = new StringBuilder(); string err = "";
        using (new LockingStep()) {
            try {
                string tgt = File.ReadAllText(@"D:\work\epprj\_gen\s7\target.txt").Trim();
                Project prj = new ProjectManager().OpenProjects.First(p=>string.Equals(p.ProjectLinkFilePath,tgt,StringComparison.OrdinalIgnoreCase));
                var want = File.ReadAllLines(@"D:\work\epprj\_gen\s8\symloc_pages.txt", Encoding.UTF8);
                foreach (Page pg in prj.Pages.Where(p=>want.Contains(p.Name)))
                    foreach (var s in pg.AllPlacements.OfType<SymbolReference>().Where(s=>s.GetType()==typeof(SymbolReference)))
                        o.Append(pg.Name+"\t"+s.SymbolVariant.SymbolName+"\t"+s.SymbolVariant.VariantNr+"\t"+Math.Round(s.Location.X,2)+"\t"+Math.Round(s.Location.Y,2)+"\t"+s.GraphicalConnections.Length+"\n");
            } catch (Exception ex) { err = (ex.InnerException??ex).Message; }
        }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\symloc_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"err\":\""+err.Replace("\"","'")+"\"}", new UTF8Encoding(false));
    }
}
