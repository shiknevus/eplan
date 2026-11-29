using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using Eplan.EplApi.Scripting;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.Graphics;
using Eplan.EplApi.HEServices;

// READ-ONLY probe: free-text style on PLC page =A01+B02/20 of the scratch clone.
public class ProbeText
{
    static string Esc(string s)
    {
        if (s == null) return "null";
        StringBuilder b = new StringBuilder("\"");
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') b.Append('\\').Append(c);
            else if (c < 32) b.Append(' ');
            else b.Append(c);
        }
        return b.Append('"').ToString();
    }

    [Start]
    public void Run()
    {
        StringBuilder o = new StringBuilder("{\"texts\":[");
        try
        {
            SelectionSet ss = new SelectionSet();
            Project prj = ss.GetCurrentProject(true);
            DMObjectsFinder f = new DMObjectsFinder(prj);
            PagesFilter pf = new PagesFilter();
            Page page = null;
            foreach (Page p in f.GetPages(pf)) if (p.Name == "=A01+B02/20") page = p;
            int n = 0;
            foreach (Placement pl in page.AllFirstLevelPlacements)
            {
                Text t = pl as Text;
                if (t == null) continue;
                if (n++ > 0) o.Append(',');
                o.Append("{\"x\":" + t.Location.X + ",\"y\":" + t.Location.Y +
                         ",\"h\":" + t.Height + ",\"angle\":" + t.Angle +
                         ",\"just\":" + Esc(t.Justification.ToString()) +
                         ",\"layer\":" + Esc(t.Layer.Name) +
                         ",\"color\":" + t.Pen.ColorId +
                         ",\"txt\":" + Esc(t.Contents.GetStringToDisplay(ISOCode.Language.L___)) + "}");
            }
            o.Append("],\"project\":" + Esc(prj.ProjectName) + "}");
        }
        catch (Exception e)
        {
            o.Append("],\"error\":" + Esc(e.ToString()) + "}");
        }
        File.WriteAllText(@"{{RESULT_PATH}}", o.ToString(), Encoding.UTF8);
    }
}
