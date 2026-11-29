using System;
using System.IO;
using System.Text;
using System.Reflection;
using Eplan.EplApi.Scripting;
// property id -> internal name, for ids in propname_ids.txt ("13000-13110" ranges, one per line)
public class PropName
{
    static Type T(string n){ foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()){ Type t=a.GetType(n,false); if(t!=null) return t; } throw new Exception("type "+n); }
    [Start]
    public void Run()
    {
        string rp = @"{{RESULT_PATH}}"; StringBuilder o = new StringBuilder(); string err="";
        try {
            Type idT = T("Eplan.EplApi.DataModel.AnyPropertyId"); Type pdT = T("Eplan.EplApi.DataModel.PropertyDefinition");
            MethodInfo conv = null; foreach (MethodInfo mi in idT.GetMethods(BindingFlags.Static|BindingFlags.Public)) if ((mi.Name=="op_Implicit"||mi.Name=="op_Explicit") && mi.GetParameters().Length==1 && mi.GetParameters()[0].ParameterType==typeof(int) && mi.ReturnType==idT) conv=mi;
            if (conv==null) { foreach (MethodInfo mi in idT.GetMethods(BindingFlags.Static|BindingFlags.Public)) o.Append("M "+mi.Name+"("+(mi.GetParameters().Length>0?mi.GetParameters()[0].ParameterType.Name:"")+")->"+mi.ReturnType.Name+"\n"); }
            else foreach (string l in File.ReadAllLines(@"D:\work\epprj\_gen\s8\propname_ids.txt")) {
                string[] r = l.Trim().Split('-'); if (r[0].Length==0) continue;
                int a = int.Parse(r[0]), b = r.Length>1 ? int.Parse(r[1]) : a;
                for (int i=a;i<=b;i++) { try {
                    object id = conv.Invoke(null,new object[]{i});
                    object pd = Activator.CreateInstance(pdT, new object[]{id});
                    string nm = pdT.GetProperty("Name").GetValue(pd,null).ToString();
                    if (nm.Length>0) o.Append(i+"\t"+nm+"\t"+pdT.GetProperty("Type").GetValue(pd,null)+"\n");
                } catch (Exception e2) { } }
            }
        } catch (Exception ex) { err=(ex.InnerException??ex).Message; }
        File.WriteAllText(@"D:\work\epprj\_gen\s8\propname_out.tsv", o.ToString(), new UTF8Encoding(false));
        File.WriteAllText(rp, "{\"err\":\""+err.Replace("\\","/").Replace("\"","'")+"\"}", new UTF8Encoding(false));
    }
}
