using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using Eplan.EplApi.Base;
using Eplan.EplApi.Scripting;
using System.Globalization;

public class MigrateEngine
{
    private static string _McpJsonEsc(string value)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append((char)34);
        foreach (char ch in value)
        {
            switch (ch)
            {
                case (char)34: sb.Append((char)92).Append((char)34); break;
                case (char)92: sb.Append((char)92).Append((char)92); break;
                case (char)8: sb.Append((char)92).Append('b'); break;
                case (char)9: sb.Append((char)92).Append('t'); break;
                case (char)10: sb.Append((char)92).Append('n'); break;
                case (char)12: sb.Append((char)92).Append('f'); break;
                case (char)13: sb.Append((char)92).Append('r'); break;
                default:
                    if (ch < 32 || ch == 0x2028 || ch == 0x2029)
                    {
                        sb.Append((char)92).Append('u');
                        sb.Append(((int)ch).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else sb.Append(ch);
                    break;
            }
        }
        sb.Append((char)34);
        return sb.ToString();
    }

    private static string _McpJson(object value)
    {
        if (value == null) return "null";
        if (value is string || value is char) return _McpJsonEsc(value.ToString());
        if (value is bool) return (bool)value ? "true" : "false";
        var dict = value as System.Collections.IDictionary;
        if (dict != null)
        {
            var items = new System.Collections.Generic.List<string>();
            foreach (System.Collections.DictionaryEntry entry in dict)
                items.Add(_McpJsonEsc(System.Convert.ToString(entry.Key)) + ":" + _McpJson(entry.Value));
            return "{" + string.Join(",", items.ToArray()) + "}";
        }
        var sequence = value as System.Collections.IEnumerable;
        if (sequence != null)
        {
            var items = new System.Collections.Generic.List<string>();
            foreach (object item in sequence) items.Add(_McpJson(item));
            return "[" + string.Join(",", items.ToArray()) + "]";
        }
        if (value is double || value is float)
        {
            double number = System.Convert.ToDouble(value);
            if (double.IsNaN(number) || double.IsInfinity(number)) return "null";
        }
        if (value is System.IFormattable && !(value is System.DateTime))
        {
            var code = System.Type.GetTypeCode(value.GetType());
            if (code >= System.TypeCode.SByte && code <= System.TypeCode.Decimal)
                return ((System.IFormattable)value).ToString(null, System.Globalization.CultureInfo.InvariantCulture);
        }
        return _McpJsonEsc(System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
    }

    static string Flatten(Exception ex)
    {
        StringBuilder sb = new StringBuilder();
        Exception e = ex;
        int depth = 0;
        while (e != null && depth < 6)
        {
            if (sb.Length > 0) sb.Append(" <- ");
            sb.Append(e.GetType().Name);
            sb.Append(": ");
            sb.Append(e.Message);
            e = e.InnerException;
            depth++;
        }
        return sb.ToString();
    }

    static bool Matches(string value, string contains)
    {
        if (string.IsNullOrEmpty(contains)) return true;
        if (value == null) return false;
        return value.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Type.GetProperty(name) is NOT safe on EPLAN types - it throws
    // AmbiguousMatchException for two independent reasons:
    //  1. A derived class re-declares a member with a narrower return type
    //     (Function.Properties returns FunctionPropertyList, the base returns
    //     PropertyList), so the name exists at two levels of the hierarchy.
    //  2. A property list declares BOTH a plain and an indexed form of the same
    //     property on the SAME type (FUNC_TEXT and FUNC_TEXT[int]).
    // So: walk from the most-derived type up, DeclaredOnly (fixes 1), and ask
    // for the non-indexed declaration via Type.EmptyTypes (fixes 2) - together
    // that is what C# member lookup would have picked.
    static PropertyInfo GetPropInfo(Type t, string name)
    {
        BindingFlags bf = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        Type cur = t;
        while (cur != null)
        {
            PropertyInfo pi = null;
            try { pi = cur.GetProperty(name, bf, null, null, Type.EmptyTypes, null); }
            catch { }
            if (pi != null) return pi;
            // No non-indexed form here; accept a unique declaration of any shape.
            try { pi = cur.GetProperty(name, bf); }
            catch { pi = null; }
            if (pi != null) return pi;
            cur = cur.BaseType;
        }
        return null;
    }

    // The indexed sibling of GetPropInfo. Some property-list members are
    // declared BOTH plain and as [int] - FUNC_CONNECTIONDESIGNATION is one -
    // and there the indexed form is the useful one: it addresses a single
    // connection point. GetPropInfo deliberately prefers the non-indexed
    // declaration, so an indexed property needs this explicit lookup.
    static PropertyInfo GetPropInfoIdx(Type t, string name)
    {
        BindingFlags bf = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        Type cur = t;
        while (cur != null)
        {
            PropertyInfo pi = null;
            try { pi = cur.GetProperty(name, bf, null, null, new Type[] { typeof(int) }, null); }
            catch { }
            if (pi != null) return pi;
            cur = cur.BaseType;
        }
        return null;
    }

    static string PropText(object o, string prop)
    {
        try
        {
            PropertyInfo pi = GetPropInfo(o.GetType(), prop);
            if (pi == null) return null;
            object v = pi.GetValue(o, null);
            if (v == null) return null;
            return v.ToString();
        }
        catch { return null; }
    }

    // Resolve an EPLAN type from the assemblies already loaded in the process.
    // Deliberately NOT Assembly.Load("Eplan.EplApi.DataModelu"): on 2027 that
    // name belongs to the mixed-mode native twin and throws
    // BadImageFormatException, while the managed object model lives in
    // Eplan.EplApi.DataModelNetu. Scanning covers both naming schemes.
    static Assembly[] _asms;
    static Type FindType(string fullName)
    {
        if (_asms == null) _asms = AppDomain.CurrentDomain.GetAssemblies();
        foreach (Assembly a in _asms)
        {
            try
            {
                Type t = a.GetType(fullName);
                if (t != null) return t;
            }
            catch { }
        }
        // Not loaded yet: try the managed assembly names, newest scheme first.
        string[] candidates = new string[] {
            "Eplan.EplApi.DataModelNetu", "Eplan.EplApi.HEServicesNetu",
            "Eplan.EplApi.DataModelu", "Eplan.EplApi.HEServicesu" };
        foreach (string c in candidates)
        {
            try
            {
                Assembly a = Assembly.Load(c);
                if (a == null) continue;
                Type t = a.GetType(fullName);
                if (t != null)
                {
                    _asms = AppDomain.CurrentDomain.GetAssemblies();
                    return t;
                }
            }
            catch { }
        }
        throw new Exception("Could not resolve type " + fullName +
            " in any loaded EPLAN assembly.");
    }

    // ------------------------------------------------------------------
    // Reflection helpers shared by every module that generates a script
    // through _script(). The rule they all enforce: a lookup that finds
    // NOTHING is an error that says what the type really declares - never a
    // silently empty result. A silent miss is how a write reports success
    // having done nothing, and the script engine gives no compiler output to
    // fall back on.
    // ------------------------------------------------------------------

    // Turn a dead end into a one-turn fix by listing what is actually there.
    static string MemberList(Type t, bool methods)
    {
        List<string> names = new List<string>();
        Type cur = t;
        BindingFlags bf = BindingFlags.Public | BindingFlags.Instance |
                          BindingFlags.Static | BindingFlags.DeclaredOnly;
        while (cur != null && names.Count < 250)
        {
            if (cur.FullName == "System.Object") break;
            try
            {
                if (methods)
                {
                    foreach (MethodInfo mi in cur.GetMethods(bf))
                        if (!names.Contains(mi.Name)) names.Add(mi.Name);
                }
                else
                {
                    foreach (PropertyInfo pi in cur.GetProperties(bf))
                        if (!names.Contains(pi.Name)) names.Add(pi.Name);
                }
            }
            catch { }
            cur = cur.BaseType;
        }
        names.Sort();
        return t.FullName + " declares " + (methods ? "methods" : "properties") +
            ": " + string.Join(", ", names.ToArray());
    }

    // GetPropInfo returns the MOST DERIVED declaration, which is right for
    // AmbiguousMatch but wrong when a derived class re-declares a member with
    // only half the accessors: SymbolReference declares
    // `public override PointD Location {set;}` while the READABLE declaration
    // is on Placement. A most-derived lookup then hands back a PropertyInfo
    // whose GetValue throws, the throw gets swallowed, and a pin OFFSET is
    // published as an absolute page coordinate. So walk PAST a declaration
    // that fails the accessor test.
    static PropertyInfo GetPropWalk(Type t, string name, bool needRead, bool needWrite)
    {
        BindingFlags bf = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        Type cur = t;
        while (cur != null)
        {
            PropertyInfo pi = null;
            try { pi = cur.GetProperty(name, bf, null, null, Type.EmptyTypes, null); }
            catch { pi = null; }
            if (pi == null)
            {
                try { pi = cur.GetProperty(name, bf); } catch { pi = null; }
            }
            if (pi != null && (!needRead || pi.CanRead) && (!needWrite || pi.CanWrite)) return pi;
            cur = cur.BaseType;
        }
        return null;
    }

    static PropertyInfo GetReadable(Type t, string name) { return GetPropWalk(t, name, true, false); }
    static PropertyInfo GetWritable(Type t, string name) { return GetPropWalk(t, name, false, true); }

    static PropertyInfo RequireReadable(Type t, string name)
    {
        PropertyInfo pi = GetReadable(t, name);
        if (pi == null)
            throw new Exception("No readable property '" + name + "'. " + MemberList(t, false));
        return pi;
    }

    static PropertyInfo RequireWritable(Type t, string name)
    {
        PropertyInfo pi = GetWritable(t, name);
        if (pi == null)
            throw new Exception("No writable property '" + name + "'. " + MemberList(t, false));
        return pi;
    }

    // Overload selection by SHAPE, matching parameter-type NAMES rather than
    // typeof(): the script engine may compile against a different
    // Eplan.EplApi.Base than the loaded object model references, and then a
    // typeof()-built Type[] silently matches nothing. "" is a wildcard.
    static MethodInfo MethodByShape(Type t, string name, string[] pTypeNames, bool wantStatic)
    {
        Type cur = t;
        while (cur != null)
        {
            BindingFlags bf = BindingFlags.Public | BindingFlags.DeclaredOnly |
                (wantStatic ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo[] all = null;
            try { all = cur.GetMethods(bf); } catch { all = null; }
            if (all != null)
            {
                foreach (MethodInfo mi in all)
                {
                    if (mi.Name != name) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != pTypeNames.Length) continue;
                    bool ok = true;
                    for (int i = 0; i < ps.Length; i++)
                    {
                        if (pTypeNames[i].Length > 0 && ps[i].ParameterType.Name != pTypeNames[i])
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (ok) return mi;
                }
            }
            cur = cur.BaseType;
        }
        return null;
    }

    static MethodInfo RequireMethod(Type t, string name, string[] pTypeNames, bool wantStatic)
    {
        MethodInfo mi = MethodByShape(t, name, pTypeNames, wantStatic);
        if (mi == null)
            throw new Exception("No " + (wantStatic ? "static " : "instance ") + name + "(" +
                string.Join(", ", pTypeNames) + ") on " + t.FullName + ". " + MemberList(t, true));
        return mi;
    }

    // Every reflective call goes through here, so no primitive can return the
    // useless "Exception has been thrown by the target of an invocation".
    static object Call(MethodInfo mi, object target, object[] args)
    {
        try { return mi.Invoke(target, args); }
        catch (TargetInvocationException tie)
        {
            throw new Exception(mi.DeclaringType.Name + "." + mi.Name + ": " +
                Flatten(tie.InnerException));
        }
    }

    // For TYPE-DEPENDENT members only (a DynamicConnectionLine has no
    // SymbolVariant). Absence is RECORDED, never silently dropped. Load-bearing
    // lookups use Require*, which throws.
    static object TryRead(object o, string name, List<string> absent)
    {
        PropertyInfo pi = GetReadable(o.GetType(), name);
        if (pi == null)
        {
            if (absent != null && !absent.Contains(name)) absent.Add(name);
            return null;
        }
        try { return pi.GetValue(o, null); }
        catch (TargetInvocationException tie)
        {
            if (absent != null) absent.Add(name + " (threw: " + Flatten(tie.InnerException) + ")");
            return null;
        }
        catch (Exception ex)
        {
            if (absent != null) absent.Add(name + " (threw: " + Flatten(ex) + ")");
            return null;
        }
    }

    // PropertyValue HAS NO PUBLIC CONSTRUCTOR - Activator.CreateInstance(pvType,
    // "P1") throws MissingMethodException. It is built through its STATIC
    // implicit conversion. Match on exact ParameterType AND
    // ReturnType == target, because the REVERSE direction
    // (PropertyValue -> String/Int32/...) shares the name op_Implicit.
    static object MakeValue(Type targetType, object raw)
    {
        if (raw == null)
            throw new Exception("Cannot build a " + targetType.FullName + " from null.");
        Type src = raw.GetType();
        MethodInfo conv = null;
        foreach (MethodInfo mi in targetType.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (mi.Name != "op_Implicit" && mi.Name != "op_Explicit") continue;
            if (mi.ReturnType != targetType) continue;
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1) continue;
            if (ps[0].ParameterType != src) continue;
            conv = mi;
            break;
        }
        if (conv == null)
            throw new Exception("Cannot build a " + targetType.FullName + " from a " +
                src.FullName + ": no public static conversion returning " + targetType.Name +
                ". (PropertyValue has no public constructor, so this is the only route.) " +
                MemberList(targetType, true));
        try { return conv.Invoke(null, new object[] { raw }); }
        catch (TargetInvocationException tie) { throw new Exception(Flatten(tie.InnerException)); }
    }

    // A CONSTRUCTED property list (e.g. a fresh PagePropertyList): its getter
    // may hand back nothing to write through, so build the value and assign.
    static string SetProp(object propList, string name, object raw)
    {
        PropertyInfo pi = GetWritable(propList.GetType(), name);
        if (pi == null)
            throw new Exception("Property list " + propList.GetType().FullName +
                " has no writable '" + name + "'. " + MemberList(propList.GetType(), false));
        object pv = MakeValue(pi.PropertyType, raw);
        try { pi.SetValue(propList, pv, null); }
        catch (TargetInvocationException tie) { throw new Exception(Flatten(tie.InnerException)); }
        return "op_Implicit+SetValue";
    }

    // A LIVE object's property list, as opposed to a freshly constructed one:
    // a PropertyValue fetched from it writes through on Set() - the route
    // live_set_function_text field-proved. Falls back to SetProp and REPORTS
    // which route fired, so the first live run settles it rather than guessing.
    static string SetLiveProp(object propList, string name, string value)
    {
        PropertyInfo pi = GetReadable(propList.GetType(), name);
        if (pi != null)
        {
            object pv = null;
            try { pv = pi.GetValue(propList, null); } catch { pv = null; }
            if (pv != null)
            {
                MethodInfo set = MethodByShape(pv.GetType(), "Set", new string[] { "String" }, false);
                if (set != null)
                {
                    Call(set, pv, new object[] { value });
                    return "getter+Set(string)";
                }
            }
        }
        return SetProp(propList, name, value);
    }

    // PointD identity: ptType ALWAYS comes from the member the point is handed
    // to, never `new PointD(..)` and never FindType("Eplan.EplApi.Base.PointD").
    static object MakePoint(Type ptType, double x, double y)
    {
        try { return Activator.CreateInstance(ptType, new object[] { x, y }); }
        catch (Exception ex)
        {
            throw new Exception("Cannot construct " + ptType.FullName + "(double,double): " +
                Flatten(ex));
        }
    }

    // PointD.ToString() returns the TYPE NAME, not coordinates - and so does
    // Page.Size. Read X/Y explicitly or every read-back says
    // "Eplan.EplApi.Base.PointD".
    static Dictionary<string, object> PtDict(object pt)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        if (pt == null) return d;
        PropertyInfo px = GetReadable(pt.GetType(), "X");
        PropertyInfo py = GetReadable(pt.GetType(), "Y");
        if (px == null || py == null)
            throw new Exception("Cannot read coordinates off " + pt.GetType().FullName +
                " (its ToString() returns the type name, not a coordinate). " +
                MemberList(pt.GetType(), false));
        d["x"] = Math.Round(Convert.ToDouble(px.GetValue(pt, null)), 4);
        d["y"] = Math.Round(Convert.ToDouble(py.GetValue(pt, null)), 4);
        return d;
    }

    // Stringify anything EPLAN hands back, safely.
    //
    // Load-bearing, and NOT obvious: reading an EPLAN property succeeds and
    // returns a PropertyValue, but calling ToString() on one whose property is
    // EMPTY throws EmptyPropertyException - measured on 2027 while reading the
    // connection-designation property of an ungenerated connection. So a
    // try/catch around the READ is not enough; the conversion throws too, and
    // separately from it.
    //
    // Anything that turns an EPLAN value into text must go through here.
    static string SafeText(object value)
    {
        if (value == null) return null;
        try
        {
            string s = value.ToString();
            return s;
        }
        catch { return null; }   // an empty property is absence, not an error
    }

    // Stable within one EPLAN session; NOT a database id that survives a
    // reopen. Callers get it back as "handle" and pass it to the next call.
    static string Handle(object o)
    {
        try
        {
            MethodInfo mi = MethodByShape(o.GetType(), "ToStringIdentifier", new string[] { }, false);
            if (mi == null) return null;
            object v = mi.Invoke(o, null);
            return v == null ? null : v.ToString();
        }
        catch { return null; }
    }

    static double Snap(double v, double grid)
    {
        if (grid <= 0.0001) return v;
        return Math.Round(Math.Floor(v / grid + 0.5) * grid, 4);
    }

    // An open project by name, full name or .elk path; "" keeps `current` (the focused
    // one). Lets a tool act on a project that does not have GUI focus - with several
    // projects open, focus is whatever the user last clicked.
    static object PickProject(object current, string want)
    {
        if (string.IsNullOrEmpty(want)) return current;
        string w = want.EndsWith(".elk", StringComparison.OrdinalIgnoreCase)
            ? want.Substring(0, want.Length - 4) : want;
        Type pmType = FindType("Eplan.EplApi.DataModel.ProjectManager");
        object pm = Activator.CreateInstance(pmType);
        IEnumerable open = (IEnumerable)RequireReadable(pmType, "OpenProjects").GetValue(pm, null);
        List<object> hits = new List<object>();
        List<string> names = new List<string>();
        foreach (object p in open)
        {
            if (p == null) continue;
            string full = PropText(p, "ProjectFullName") ?? "";
            string name = PropText(p, "ProjectName") ?? "";
            names.Add(full);
            string bare = full.EndsWith(".elk", StringComparison.OrdinalIgnoreCase)
                ? full.Substring(0, full.Length - 4) : full;
            if (string.Equals(bare, w, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, w, StringComparison.OrdinalIgnoreCase))
                hits.Add(p);
        }
        if (hits.Count == 1) return hits[0];
        throw new Exception((hits.Count == 0 ? "No open project matches '" : "Several open projects match '")
            + want + "'. Open: " + string.Join(" | ", names.ToArray()));
    }


    // Which project a script works on. An empty `wanted` keeps the historical
    // behaviour: SelectionSet.GetCurrentProject, i.e. whatever the user last
    // clicked in the GUI. A path (or project name) selects that project from
    // ProjectManager.OpenProjects instead, so the user switching projects in
    // EPLAN mid-session cannot redirect a write. Set through
    // live_set_target_project; see target.py.
    static object ResolveProject(string wanted)
    {
        if (string.IsNullOrEmpty(wanted))
        {
            Type ssType = FindType("Eplan.EplApi.HEServices.SelectionSet");
            object ss = Activator.CreateInstance(ssType);
            MethodInfo getCur = ssType.GetMethod("GetCurrentProject", new Type[] { typeof(bool) });
            object project = getCur.Invoke(ss, new object[] { false });
            if (project == null)
                throw new Exception("No project is currently open/selected in EPLAN.");
            return project;
        }
        string want = wanted.Replace("/", "\\").Trim().ToUpperInvariant();
        Type pmType = FindType("Eplan.EplApi.DataModel.ProjectManager");
        object pm = Activator.CreateInstance(pmType);
        List<string> open = new List<string>();
        try
        {
            object projects = RequireReadable(pmType, "OpenProjects").GetValue(pm, null);
            foreach (object p in (IEnumerable)projects)
            {
                if (p == null) continue;
                string link = PropText(p, "ProjectLinkFilePath") ?? "";
                string name = PropText(p, "ProjectName") ?? "";
                string norm = link.Replace("/", "\\").Trim().ToUpperInvariant();
                if (norm == want || name.ToUpperInvariant() == want) return p;
                open.Add(link.Length > 0 ? link : name);
            }
        }
        finally
        {
            try { MethodInfo d = pmType.GetMethod("Dispose", Type.EmptyTypes); if (d != null) d.Invoke(pm, null); }
            catch { }
        }
        throw new Exception("Target project is not open in EPLAN: '" + wanted + "'. Open projects: " +
            (open.Count == 0 ? "(none)" : string.Join(" | ", open.ToArray())) +
            ". Open it with eplan_open_project, or change the target with live_set_target_project.");
    }

    // The Symbol.Type values that are CONNECTION symbols rather than devices.
    // Kept beside the placement code because Function.Create's refusal of one is
    // otherwise unattributable.
    static readonly string[] ROUTING_TYPES = new string[] {
        "Routing", "DynamicRouting", "RoutingCross", "RoutingBridge",
        "TNodeUp", "TNodeDown", "TNodeLeft", "TNodeRight",
        "InterruptionPoint", "ConnectionDefinition",
        "PotentialDefinition", "PotentialTerminal",
        "Shielding", "CableDefinitionLine", "NetDefinition" };

    // ---- the scratch guard -------------------------------------------------
    // Re-checked HERE, inside the LockingStep, against the project EPLAN really
    // has focused. The Python pre-flight cannot be trusted on its own: the user
    // may have switched projects between that check and this script running.
    static void GuardScratch(object project, bool allowReal, string scratchRoot)
    {
        string path = null;
        string[] candidates = new string[] {
            "ProjectDirectoryPath", "ProjectLinkFilePath", "ProjectFullName" };
        List<string> tried = new List<string>();
        foreach (string name in candidates)
        {
            PropertyInfo pi = GetReadable(project.GetType(), name);
            tried.Add(name + (pi == null ? "(absent)" : "(present)"));
            if (pi == null) continue;
            try
            {
                object v = pi.GetValue(project, null);
                if (v != null && v.ToString().Length > 0) { path = v.ToString(); break; }
            }
            catch { }
        }
        if (path == null)
            throw new Exception("Cannot determine the open project's path, so the " +
                "scratch guard cannot run - refusing to write. Tried: " +
                string.Join(", ", tried.ToArray()) + ". " + MemberList(project.GetType(), false));

        string norm = path.Replace("/", "\\").TrimEnd('\\').ToUpperInvariant();
        string root = scratchRoot.Replace("/", "\\").TrimEnd('\\').ToUpperInvariant();
        bool inside = (norm == root) || norm.StartsWith(root + "\\", StringComparison.Ordinal);

        if (!inside && !allowReal)
            throw new Exception("REFUSING TO WRITE: the open project is '" + path +
                "', which is outside the scratch root '" + scratchRoot + "'. " +
                "Schematic writes default to scratch-only so a real project cannot " +
                "be modified by accident. Clone a disposable copy with " +
                "eplan_scratch_project_create, or pass allow_real_project=true if " +
                "you genuinely intend to write to this project.");
    }

    // ---- page lookup -------------------------------------------------------
    // Every page-taking primitive starts here, so a wrong page name fails
    // BEFORE anything is created.
    static object FindPage(object project, string wanted)
    {
        Type finderType = FindType("Eplan.EplApi.DataModel.DMObjectsFinder");
        object finder = Activator.CreateInstance(finderType, new object[] { project });
        Type filterType = FindType("Eplan.EplApi.DataModel.PagesFilter");
        object filter = Activator.CreateInstance(filterType);
        MethodInfo getPages = RequireMethod(finderType, "GetPages",
            new string[] { filterType.Name }, false);
        IEnumerable pages = (IEnumerable)Call(getPages, finder, new object[] { filter });

        List<string> names = new List<string>();
        foreach (object p in pages)
        {
            if (p == null) continue;
            string n = PropText(p, "Name");
            if (n == wanted)
            {
                // A page of a project that is not the GUI's current one is
                // not write-locked by the LockingStep alone: Function.Create
                // on it throws LockingException. When a target project is
                // pinned, take the lock explicitly (a no-op if already held;
                // harmless for a read, the step ends without changes).
                if ("C:\\Users\\szzhang\\AppData\\Local\\Temp\\eplan_mcp_scratch\\ZB26_try.elk".Length > 0)
                {
                    MethodInfo lockObj = MethodByShape(p.GetType(), "LockObject", new string[] { }, false);
                    if (lockObj != null) { try { lockObj.Invoke(p, null); } catch { } }
                }
                return p;
            }
            if (names.Count < 30 && n != null) names.Add(n);
        }
        throw new Exception("No page named '" + wanted + "' in this project. " +
            "Pages present (up to 30): " + string.Join(" | ", names.ToArray()));
    }

    // ---- placements on a page ---------------------------------------------
    static IEnumerable PagePlacements(object page)
    {
        PropertyInfo pi = GetReadable(page.GetType(), "AllPlacements");
        if (pi == null)
            throw new Exception("Page has no readable 'AllPlacements'. Note that " +
                "'Placements' does NOT exist on Page - reading it returns null and " +
                "makes a populated page look empty. " + MemberList(page.GetType(), false));
        object v = pi.GetValue(page, null);
        if (v == null)
            throw new Exception("Page.AllPlacements returned null; refusing to report " +
                "an empty page, because that is indistinguishable from a write that " +
                "did nothing.");
        return (IEnumerable)v;
    }

    // ---- THE serializer ---------------------------------------------------
    // Shared by place / connect / read / remove, so a write's page_after and a
    // later live_read_page cannot disagree about the same page.
    // Deliberately never calls GetLogicalArea(): it throws
    // NotImplementedException for anything but macro boxes, location boxes,
    // shieldings and cable definition lines.
    static Dictionary<string, object> DumpPlacement(object pl, bool withPins)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        List<string> absent = new List<string>();

        d["clrType"] = pl.GetType().Name;
        d["handle"] = Handle(pl);

        object nameVal = TryRead(pl, "Name", absent);
        if (nameVal != null) d["name"] = SafeText(nameVal);

        object loc = TryRead(pl, "Location", absent);
        if (loc != null) d["location"] = PtDict(loc);

        // A wire label (connection definition point) is only useful with what
        // it says: the duplicate-label check compares these.
        if (pl.GetType().Name == "ConnectionDefinitionPoint")
        {
            try
            {
                object cp = GetReadable(pl.GetType(), "Properties").GetValue(pl, null);
                string[] keys = new string[] { "CONNECTION_DESIGNATION", "CONNECTION_WIRENUMBER", "CONNECTION_WIRECROSSSECTION" };
                string[] names = new string[] { "designation", "wireNumber", "crossSection" };
                for (int k = 0; k < keys.Length; k++)
                {
                    object v = TryRead(cp, keys[k], null);
                    string s = v == null ? "" : SafeText(v);
                    if (!string.IsNullOrEmpty(s)) d[names[k]] = s;
                }
            }
            catch (Exception ex) { absent.Add("Properties (threw: " + Flatten(ex) + ")"); }
        }

        MethodInfo bbox = MethodByShape(pl.GetType(), "GetBoundingBox", new string[] { }, false);
        if (bbox != null)
        {
            try
            {
                object bb = bbox.Invoke(pl, null);
                if (bb is IEnumerable)
                {
                    List<object> pts = new List<object>();
                    foreach (object p in (IEnumerable)bb) if (p != null) pts.Add(PtDict(p));
                    if (pts.Count > 0) d["boundingBox"] = pts;
                }
            }
            catch (Exception ex) { absent.Add("GetBoundingBox (threw: " + Flatten(ex) + ")"); }
        }
        else absent.Add("GetBoundingBox");

        // Which symbol this is - the triple a caller needs to place another one.
        object variant = TryRead(pl, "SymbolVariant", absent);
        if (variant != null)
        {
            Dictionary<string, object> sym = new Dictionary<string, object>();
            object lib = TryRead(variant, "SymbolLibraryName", null);
            object sname = TryRead(variant, "SymbolName", null);
            object vnr = TryRead(variant, "VariantNr", null);
            if (lib != null) sym["library"] = SafeText(lib);
            if (sname != null) sym["name"] = SafeText(sname);
            if (vnr != null) sym["variantNr"] = Convert.ToInt32(vnr);
            if (sym.Count > 0) d["symbol"] = sym;
        }

        if (withPins)
        {
            object cps = TryRead(pl, "GraphicalConnectionPoints", absent);
            if (cps is IEnumerable)
            {
                List<object> pins = new List<object>();
                int idx = 0;
                foreach (object pin in (IEnumerable)cps)
                {
                    if (pin == null) { idx++; continue; }
                    Dictionary<string, object> pd = new Dictionary<string, object>();
                    object pidx = TryRead(pin, "Index", null);
                    pd["index"] = pidx == null ? idx : Convert.ToInt32(pidx);
                    object des = TryRead(pin, "Designation", null);
                    if (des != null) pd["designation"] = SafeText(des);
                    // WHICH WAY THE PIN FACES. Load-bearing for placement: two
                    // pins autoconnect only when they face each other on a
                    // shared axis, so a caller solving for where a device must
                    // sit needs this and cannot infer it from geometry - an
                    // offset of (0,+6) tells you the pin is at the top, not
                    // that it points Up.
                    object dir = TryRead(pin, "Direction", null);
                    if (dir != null) pd["direction"] = SafeText(dir);
                    object ploc = TryRead(pin, "Location", null);
                    // RAW on purpose: whether this is absolute or an offset is
                    // decided on the Python side against the bounding box.
                    // Emitting a guess here is how offsets get published as
                    // page coordinates.
                    if (ploc != null) pd["raw"] = PtDict(ploc);
                    pins.Add(pd);
                    idx++;
                }
                d["pins"] = pins;
            }
        }

        if (absent.Count > 0) d["absentMembers"] = absent;
        return d;
    }

    static Dictionary<string, object> ReadPage(object page, int limit, bool withPins,
                                               string[] onlyTypes)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["page"] = PropText(page, "Name");
        d["pageType"] = PropText(page, "PageType");

        object grid = TryRead(page, "GridSize", null);
        if (grid != null) d["gridSize"] = Convert.ToDouble(grid);
        object size = TryRead(page, "Size", null);
        if (size != null) d["size"] = PtDict(size);

        // onlyTypes matters more than it looks. A real schematic page is mostly
        // GRAPHICS: measured on a production go-by, one Circuit page held 1887
        // placements of which the first 40 were all PolyLine. An unfiltered read
        // therefore truncates before it reaches a single device, so a caller
        // looking for devices sees none and concludes the page is empty.
        List<object> items = new List<object>();
        int total = 0, matched = 0;
        foreach (object pl in PagePlacements(page))
        {
            if (pl == null) continue;
            total++;
            if (onlyTypes != null && onlyTypes.Length > 0)
            {
                bool keep = false;
                string tn = pl.GetType().Name;
                foreach (string want in onlyTypes)
                    if (string.Equals(tn, want, StringComparison.OrdinalIgnoreCase)) { keep = true; break; }
                if (!keep) continue;
            }
            matched++;
            if (items.Count < limit) items.Add(DumpPlacement(pl, withPins));
        }
        // placementCount stays the TRUE total on the page, so a filtered read is
        // never mistaken for an empty page; "matched" is what the filter kept.
        d["placementCount"] = total;
        d["matched"] = matched;
        d["returned"] = items.Count;
        d["truncated"] = matched > items.Count;
        d["placements"] = items;
        if (onlyTypes != null && onlyTypes.Length > 0) d["filteredTo"] = onlyTypes;
        return d;
    }

    // ---- handle -> object, scoped to one page -----------------------------
    // Deliberately NOT StorableObject.FromStringIdentifier: scanning the named
    // page means an object on a DIFFERENT page can never be resolved, which
    // makes the page argument a structural guard rather than a comment.
    static object ResolveOnPage(object page, string handle)
    {
        List<string> present = new List<string>();
        foreach (object pl in PagePlacements(page))
        {
            if (pl == null) continue;
            string h = Handle(pl);
            if (h == handle)
            {
                // Same as FindPage: an object of a pinned, non-current project
                // needs its write lock taken explicitly before Remove or a
                // property write (Placement.Remove throws LockingException).
                if ("C:\\Users\\szzhang\\AppData\\Local\\Temp\\eplan_mcp_scratch\\ZB26_try.elk".Length > 0)
                {
                    MethodInfo lockObj = MethodByShape(pl.GetType(), "LockObject", new string[] { }, false);
                    if (lockObj != null) { try { lockObj.Invoke(pl, null); } catch { } }
                }
                return pl;
            }
            if (present.Count < 20) present.Add(pl.GetType().Name + "=" + h);
        }
        throw new Exception("No placement with handle '" + handle + "' on page '" +
            PropText(page, "Name") + "'. Handles are stable only within one EPLAN " +
            "session - if EPLAN restarted or the project was reopened, re-read the " +
            "page to get current handles. Present (up to 20): " +
            string.Join(" | ", present.ToArray()));
    }

    static object FindPinAt(object pl, int index)
    {
        object cps = TryRead(pl, "GraphicalConnectionPoints", null);
        if (!(cps is IEnumerable))
            throw new Exception(pl.GetType().Name + " has no readable " +
                "GraphicalConnectionPoints, so it has no pins to connect. " +
                MemberList(pl.GetType(), false));
        List<string> have = new List<string>();
        int i = 0;
        foreach (object pin in (IEnumerable)cps)
        {
            if (pin == null) { i++; continue; }
            object pidx = TryRead(pin, "Index", null);
            int real = pidx == null ? i : Convert.ToInt32(pidx);
            if (real == index) return pin;
            have.Add(real.ToString());
            i++;
        }
        throw new Exception("No pin with index " + index + " on " + pl.GetType().Name +
            ". Indices present: " + string.Join(", ", have.ToArray()) +
            ". Call live_read_page(include_pins=true) to see them.");
    }

    // ---- request access ----------------------------------------------------
    static bool Has(JObject o, string k)
    {
        if (o == null) return false;
        JToken t;
        return o.TryGetValue(k, out t) && t.Type != JTokenType.Null;
    }
    static string S(JObject o, string k, string def) { return Has(o, k) ? (string)o[k] : def; }
    static double D(JObject o, string k, double def) { return Has(o, k) ? (double)o[k] : def; }
    static int I(JObject o, string k, int def) { return Has(o, k) ? (int)o[k] : def; }
    static bool B(JObject o, string k, bool def) { return Has(o, k) ? (bool)o[k] : def; }
    static string Req(JObject o, string k)
    {
        if (!Has(o, k)) throw new Exception("Missing argument '" + k + "'.");
        return (string)o[k];
    }

    static readonly Regex HANDLE_RE = new Regex(@"^\d+/\d+/\d+/\d+$");

    // Objects that can carry a device tag and a part.
    static bool IsDevice(object o)
    {
        return o != null && GetReadable(o.GetType(), "ArticleReferences") != null
            && GetWritable(o.GetType(), "Name") != null;
    }

    static string VisibleNameOf(object o)
    {
        try { object v = TryRead(o, "VisibleName", null); return v == null ? null : v.ToString(); }
        catch { return null; }
    }

    // ---- ref -> object: handle, "$label", or device tag -------------------
    static object Resolve(object page, string r, Dictionary<string, string> labels)
    {
        if (string.IsNullOrEmpty(r)) throw new Exception("'ref' is required: a handle, a device tag, or $label.");
        if (r.StartsWith("$"))
        {
            string label = r.Substring(1);
            if (!labels.ContainsKey(label))
                throw new Exception("No earlier op in this batch is labelled '" + label + "'.");
            return ResolveOnPage(page, labels[label]);
        }
        if (HANDLE_RE.IsMatch(r))
        {
            // Groups (macro containers) are first-level placements that
            // AllPlacements does not list; look there before giving up.
            PropertyInfo fl = GetReadable(page.GetType(), "AllFirstLevelPlacements");
            if (fl != null)
            {
                object v = fl.GetValue(page, null);
                if (v != null) foreach (object pl in (IEnumerable)v) if (pl != null && Handle(pl) == r) return pl;
            }
            return ResolveOnPage(page, r);
        }

        List<object> hits = new List<object>();
        foreach (object pl in PagePlacements(page))
        {
            if (pl == null) continue;
            string n = PropText(pl, "Name");
            if (n == r || VisibleNameOf(pl) == r) hits.Add(pl);
        }
        if (hits.Count == 1) return hits[0];
        if (hits.Count == 0)
            throw new Exception("No placement named '" + r + "' on page '" + PropText(page, "Name") +
                "'. Names are device tags as EPLAN stores them (e.g. =+CE-K1); use live_find_placements to list them.");
        List<string> hs = new List<string>();
        foreach (object h in hits) hs.Add(h.GetType().Name + "=" + Handle(h));
        throw new Exception(hits.Count + " placements are named '" + r + "' on this page; address one by handle: " +
            string.Join(" | ", hs.ToArray()));
    }

    // A project that is open but NOT the GUI's current one hands out objects
    // the LockingStep alone has not locked for writing: Function.Create on
    // its page throws LockingException ("object not locked for write
    // access"). LockObject() takes the write lock explicitly; it is a no-op
    // on an object already locked.
    static void Lock(object o)
    {
        if (o == null) return;
        MethodInfo lo = MethodByShape(o.GetType(), "LockObject", new string[] { }, false);
        if (lo == null) { try { lo = o.GetType().GetMethod("LockObject", Type.EmptyTypes); } catch { lo = null; } }
        if (lo == null) return;
        try { lo.Invoke(o, null); }
        catch (TargetInvocationException tie) { throw new Exception("LockObject: " + Flatten(tie.InnerException)); }
    }

    // The boxes of a placement's displayed texts (device tag, part number,
    // function text, connection designations...). PropertyPlacement
    // bounding boxes are RELATIVE to the owner's Location (measured: a rail's
    // caption at +112..127 of a rail placed at x=170 sits at x=282..297, the
    // rail's middle). Unplaced properties report a zero box and are skipped.
    static List<object> TextBoxes(object pl)
    {
        List<object> boxes = new List<object>();
        object pps = TryRead(pl, "PropertyPlacements", null);
        if (pps == null) return boxes;
        double lx = 0, ly = 0;
        object loc = TryRead(pl, "Location", null);
        if (loc != null)
        {
            Dictionary<string, object> ld = PtDict(loc);
            if (ld["x"] != null && ld["y"] != null) { lx = Convert.ToDouble(ld["x"]); ly = Convert.ToDouble(ld["y"]); }
        }
        foreach (object pp in (IEnumerable)pps)
        {
            if (pp == null) continue;
            MethodInfo bb = MethodByShape(pp.GetType(), "GetBoundingBox", new string[] { }, false);
            if (bb == null) continue;
            try
            {
                double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                foreach (object p in (IEnumerable)bb.Invoke(pp, null))
                {
                    Dictionary<string, object> d = PtDict(p);
                    if (d["x"] == null || d["y"] == null) continue;
                    double x = Convert.ToDouble(d["x"]), y = Convert.ToDouble(d["y"]);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
                if (x1 - x0 < 1e-6 || y1 - y0 < 1e-6) continue;
                boxes.Add(new double[] { lx + x0, ly + y0, lx + x1, ly + y1 });
            }
            catch { }
        }
        return boxes;
    }

    // A group moves only when every object inside it is locked too (an
    // Image inside a macro group threw LockingException on Location).
    static void LockDeep(object o)
    {
        if (o == null) return;
        try { Lock(o); } catch { }
        object subs = TryRead(o, "SubPlacements", null);
        if (subs == null) return;
        foreach (object s in (IEnumerable)subs) if (s != null) LockDeep(s);
    }

    static double[] BBoxOf(object pl)
    {
        Dictionary<string, object> d = DumpPlacement(pl, false);
        if (!d.ContainsKey("boundingBox")) return null;
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        bool any = false;
        foreach (object c in (IEnumerable)d["boundingBox"])
        {
            Dictionary<string, object> p = c as Dictionary<string, object>;
            if (p == null || p["x"] == null || p["y"] == null) continue;
            double x = Convert.ToDouble(p["x"]), y = Convert.ToDouble(p["y"]);
            if (Math.Abs(x) > 1e6 || Math.Abs(y) > 1e6) continue;
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            any = true;
        }
        return any ? new double[] { x0, y0, x1, y1 } : null;
    }

    static double[] BBoxOfAll(object[] objs)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        bool any = false;
        foreach (object o in objs)
        {
            if (o == null) continue;
            double[] b = null;
            try { b = BBoxOf(o); } catch { b = null; }
            if (b == null) continue;
            x0 = Math.Min(x0, b[0]); y0 = Math.Min(y0, b[1]); x1 = Math.Max(x1, b[2]); y1 = Math.Max(y1, b[3]);
            any = true;
        }
        return any ? new double[] { x0, y0, x1, y1 } : null;
    }

    // ---- shared post-steps: tag, part, properties, function definition ----
    static void SetTag(object page, object fn, string tag, string visibleName, bool allowMerge,
                       Dictionary<string, object> r)
    {
        if (!allowMerge)
        {
            List<string> clash = new List<string>();
            string me = Handle(fn);
            foreach (object pl in PagePlacements(page))
            {
                if (pl == null || Handle(pl) == me) continue;
                if (PropText(pl, "Name") == tag) clash.Add(pl.GetType().Name + "=" + Handle(pl));
            }
            if (clash.Count > 0)
                throw new Exception("Device tag " + tag + " is already used on this page by " +
                    string.Join(", ", clash.ToArray()) + "; EPLAN would MERGE this object into that device. " +
                    "Pass allowMerge=true if that is intended.");
        }
        GetWritable(fn.GetType(), "Name").SetValue(fn, tag, null);
        string vis = visibleName;
        if (vis == null)
        {
            int i = tag.IndexOf('-');
            vis = i >= 0 ? tag.Substring(i) : tag;
        }
        if (vis.Length > 0)
        {
            try { GetWritable(fn.GetType(), "VisibleName").SetValue(fn, vis, null); }
            catch (Exception e) { r["visibleNameError"] = Flatten(e); }
        }
        r["name"] = PropText(fn, "Name");
    }

    static void AddPart(object fn, string part, Dictionary<string, object> r)
    {
        object ars = TryRead(fn, "ArticleReferences", null);
        if (ars != null)
            foreach (object ar in (IEnumerable)ars)
                if (PropText(ar, "PartNr") == part) { r["part"] = "already present"; return; }
        MethodInfo add = RequireMethod(fn.GetType(), "AddArticleReference", new string[] { "String" }, false);
        Call(add, fn, new object[] { part });
        r["part"] = part;
    }

    static void SetProps(object fn, JObject props, Dictionary<string, object> r)
    {
        object plist = RequireReadable(fn.GetType(), "Properties").GetValue(fn, null);
        Dictionary<string, object> set = new Dictionary<string, object>();
        foreach (JProperty p in props.Properties())
        {
            string name = p.Name;
            string val = p.Value.Type == JTokenType.Null ? "" : (string)p.Value;
            int idx = -1;
            int b = name.IndexOf('[');
            if (b > 0 && name.EndsWith("]"))
            {
                idx = int.Parse(name.Substring(b + 1, name.Length - b - 2));
                name = name.Substring(0, b);
            }
            if (idx < 0) { set[p.Name] = SetLiveProp(plist, name, val); continue; }
            // "NAME[i]" addresses one slot of a property declared both plain
            // and indexed (FUNC_CONNECTIONDESIGNATION): the indexed getter
            // returns a PropertyValue whose Set(string) writes through.
            PropertyInfo pi = GetPropInfoIdx(plist.GetType(), name);
            if (pi == null)
                throw new Exception("Property list " + plist.GetType().Name + " has no indexed '" + name + "'.");
            object pv = pi.GetValue(plist, new object[] { idx });
            MethodInfo setter = pv.GetType().GetMethod("Set", new Type[] { typeof(string) });
            if (setter == null) throw new Exception("Indexed " + name + " has no Set(string).");
            Call(setter, pv, new object[] { val });
            set[p.Name] = "indexed Set(string)";
        }
        r["properties"] = set;
    }

    static void SetFunctionDefinition(object project, object fn, JObject fd, Dictionary<string, object> r)
    {
        string category = S(fd, "category", "PLCTerminal");
        int group = I(fd, "group", 0), id = I(fd, "id", 0);
        Type fdType = FindType("Eplan.EplApi.DataModel.FunctionDefinition");
        ConstructorInfo ctor = null;
        foreach (ConstructorInfo c in fdType.GetConstructors())
        {
            ParameterInfo[] ps = c.GetParameters();
            if (ps.Length == 4 && ps[1].ParameterType.Name == "FunctionCategory" && ps[2].ParameterType == typeof(short))
                ctor = c;
        }
        if (ctor == null)
            throw new Exception("FunctionDefinition has no (Project, FunctionCategory, short, short) ctor. " +
                MemberList(fdType, true));
        object cat = Enum.Parse(ctor.GetParameters()[1].ParameterType, category);
        object def = ctor.Invoke(new object[] { project, cat, (short)group, (short)id });
        GetWritable(fn.GetType(), "FunctionDefinition").SetValue(fn, def, null);
        r["functionDefinition"] = category + " " + group + "/" + id;
    }

    static void Finish(object project, object page, object fn, JObject a, Dictionary<string, object> r)
    {
        Lock(fn);   // a fresh PotentialDefinition refuses property writes until locked
        if (Has(a, "functionDefinition")) SetFunctionDefinition(project, fn, (JObject)a["functionDefinition"], r);
        if (Has(a, "tag")) SetTag(page, fn, Req(a, "tag"), S(a, "visibleName", null), B(a, "allowMerge", false), r);
        if (Has(a, "part")) AddPart(fn, Req(a, "part"), r);
        if (Has(a, "properties")) SetProps(fn, (JObject)a["properties"], r);
    }

    // ---- symbols -----------------------------------------------------------
    // A fresh SymbolLibrary + Symbol + SymbolVariant per placement: a variant
    // instance cannot be reused (ObjectAlreadyCreatedException).
    static object MakeVariant(object project, string lib, string sym, int v)
    {
        Type libType = FindType("Eplan.EplApi.DataModel.MasterData.SymbolLibrary");
        Type symType = FindType("Eplan.EplApi.DataModel.MasterData.Symbol");
        Type varType = FindType("Eplan.EplApi.DataModel.MasterData.SymbolVariant");
        ConstructorInfo libCtor = libType.GetConstructor(new Type[] { project.GetType(), typeof(string) });
        if (libCtor == null) throw new Exception("SymbolLibrary has no (Project, string) ctor. " + MemberList(libType, true));
        object library;
        try { library = libCtor.Invoke(new object[] { project, lib }); }
        catch (TargetInvocationException tie) { throw new Exception("Cannot open symbol library " + lib + ": " + Flatten(tie.InnerException)); }
        ConstructorInfo symCtor = symType.GetConstructor(new Type[] { libType, typeof(string) });
        object symbol;
        try { symbol = symCtor.Invoke(new object[] { library, sym }); }
        catch (TargetInvocationException tie) { throw new Exception("No symbol " + sym + " in library " + lib + ": " + Flatten(tie.InnerException)); }
        ConstructorInfo varCtor = varType.GetConstructor(new Type[] { symType, typeof(int) });
        try { return varCtor.Invoke(new object[] { symbol, v }); }
        catch (TargetInvocationException tie) { throw new Exception("No variant " + v + " of " + lib + "/" + sym + ": " + Flatten(tie.InnerException)); }
    }

    static string TypeName(string t)
    {
        if (string.IsNullOrEmpty(t)) return "Eplan.EplApi.DataModel.Function";
        return t.Contains(".") ? t : "Eplan.EplApi.DataModel." + t;
    }

    // ---- ops ---------------------------------------------------------------
    static void OpPlace(object project, object page, JObject a, Dictionary<string, object> r)
    {
        string lib = Req(a, "library"), sym = Req(a, "symbol");
        int v = I(a, "variant", 0);
        double x = D(a, "x", 0), y = D(a, "y", 0);
        if (B(a, "snap", true))
        {
            double grid = 0.0;
            object gv = TryRead(page, "GridSize", null);
            if (gv != null) grid = Convert.ToDouble(gv);
            if (grid > 0.0001) { x = Snap(x, grid); y = Snap(y, grid); }
        }
        double x2 = Has(a, "x2") ? D(a, "x2", x) : x, y2 = Has(a, "y2") ? D(a, "y2", y) : y;
        Type funcType = FindType(TypeName(S(a, "type", null)));
        object variant = MakeVariant(project, lib, sym, v);
        object fn = Activator.CreateInstance(funcType);
        MethodInfo create4 = MethodByShape(funcType, "Create", new string[] { "Page", "SymbolVariant", "PointD", "PointD" }, false);
        string route;
        // Terminals / PLC points / interruption points: go straight to the 2-arg Create.
        // The 4-arg attempt on a Terminal crashed EPLAN 2024 (CLR 0x80131506).
        if (B(a, "create2", funcType.Name == "Terminal" || funcType.Name == "PLC" || funcType.Name == "InterruptionPoint"))
            create4 = null;
        try
        {
            if (create4 == null) throw new NotImplementedException("no 4-arg Create on " + funcType.Name);
            Type pt = create4.GetParameters()[2].ParameterType;
            Call(create4, fn, new object[] { page, variant, MakePoint(pt, x, y), MakePoint(pt, x2, y2) });
            route = "Create(Page,SymbolVariant,PointD,PointD)";
        }
        catch (Exception ex)
        {
            if (Flatten(ex).IndexOf("NotImplemented", StringComparison.OrdinalIgnoreCase) < 0) throw;
            // Terminals and PLC connection points: only the 2-arg Create is
            // implemented; the object then lands at the origin and is moved.
            // The failed 4-arg call can leave a half-created object at the
            // origin (measured: an unnamed Terminal at 0,0 per placement);
            // remove it so it does not haunt the page.
            try { if (PropText(fn, "IsValid") == "True") RemoveObject(fn); } catch { }
            variant = MakeVariant(project, lib, sym, v);
            fn = Activator.CreateInstance(funcType);
            MethodInfo create2 = RequireMethod(funcType, "Create", new string[] { "Page", "SymbolVariant" }, false);
            Call(create2, fn, new object[] { page, variant });
            Lock(fn);   // a PotentialDefinition refuses the Location write until locked
            PropertyInfo locPi = RequireWritable(fn.GetType(), "Location");
            locPi.SetValue(fn, MakePoint(locPi.PropertyType, x, y), null);
            route = "Create(Page,SymbolVariant)+Location";
        }
        r["route"] = route;
        r["handle"] = Handle(fn);
        Finish(project, page, fn, a, r);
        r["placed"] = DumpPlacement(fn, true);
    }

    static void OpRect(object project, object page, JObject a, Dictionary<string, object> r)
    {
        string lib = S(a, "library", "SPECIAL"), sym = S(a, "symbol", "PANP");
        double x = D(a, "x", 0), y = D(a, "y", 0), w = D(a, "width", 0), h = D(a, "height", 0);
        if (w <= 0 || h <= 0) throw new Exception("'width' and 'height' must be positive (mm).");
        Type funcType = FindType("Eplan.EplApi.DataModel.Function");
        object variant = MakeVariant(project, lib, sym, I(a, "variant", 0));
        object fn = Activator.CreateInstance(funcType);
        MethodInfo create4 = RequireMethod(funcType, "Create", new string[] { "Page", "SymbolVariant", "PointD", "PointD" }, false);
        Type pt = create4.GetParameters()[2].ParameterType;
        // Corners: top-left and bottom-right of the part's outline.
        Call(create4, fn, new object[] { page, variant, MakePoint(pt, x, y), MakePoint(pt, x + w, y - h) });
        r["handle"] = Handle(fn);
        object plist = RequireReadable(fn.GetType(), "Properties").GetValue(fn, null);
        Dictionary<string, object> size = new Dictionary<string, object>();
        try { size["RECTANGLE_WIDTH"] = SetLiveProp(plist, "RECTANGLE_WIDTH", w.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception e) { size["RECTANGLE_WIDTH"] = Flatten(e); }
        try { size["RECTANGLE_HEIGHT"] = SetLiveProp(plist, "RECTANGLE_HEIGHT", h.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception e) { size["RECTANGLE_HEIGHT"] = Flatten(e); }
        if (Has(a, "mountingPlate"))
        {
            try { size["FUNC_ARTICLEPLACEMENT_MOUNTINGPLATE"] = SetLiveProp(plist, "FUNC_ARTICLEPLACEMENT_MOUNTINGPLATE", Req(a, "mountingPlate")); }
            catch (Exception e) { size["FUNC_ARTICLEPLACEMENT_MOUNTINGPLATE"] = Flatten(e); }
        }
        r["size"] = size;
        Finish(project, page, fn, a, r);
        r["placed"] = DumpPlacement(fn, false);
    }

    static object[] InsertMacro(object page, string file, string rep, int v, double x, double y)
    {
        Type insType = FindType("Eplan.EplApi.HEServices.Insert");
        object ins = Activator.CreateInstance(insType);
        MethodInfo wm = null;
        foreach (MethodInfo m in insType.GetMethods())
        {
            ParameterInfo[] ps = m.GetParameters();
            if (m.Name == "WindowMacro" && ps.Length == 6 && ps[0].ParameterType == typeof(string)) wm = m;
        }
        if (wm == null) throw new Exception("Insert has no WindowMacro(string, RepresentationType, int, Page, PointD, MoveKind). " + MemberList(insType, true));
        ParameterInfo[] wp = wm.GetParameters();
        object repVal;
        try { repVal = Enum.Parse(wp[1].ParameterType, rep); }
        catch (Exception) { throw new Exception("Unknown representation '" + rep + "'. Values: " + string.Join(", ", Enum.GetNames(wp[1].ParameterType))); }
        object move = Enum.Parse(wp[5].ParameterType, "Absolute");
        object[] objs = (object[])Call(wm, ins, new object[] { file, repVal, v, page, MakePoint(wp[4].ParameterType, x, y), move });
        if (objs == null || objs.Length == 0)
            throw new Exception("WindowMacro inserted nothing from '" + file + "' (representation " + rep + ", variant " + v + "). " +
                "Check the file exists and has that representation/variant.");
        return objs;
    }

    static void RemoveObject(object o)
    {
        if (o == null) return;
        if (PropText(o, "IsValid") == "False") return;
        // A locked Group removes itself with its contents (measured); only
        // if that fails are the sub-placements removed one by one.
        try { Lock(o); } catch { }
        try
        {
            Call(RequireMethod(o.GetType(), "Remove", new string[] { }, false), o, new object[] { });
            return;
        }
        catch (Exception e)
        {
            if (Flatten(e).IndexOf("Invalid", StringComparison.OrdinalIgnoreCase) >= 0) return;
            object subs = TryRead(o, "SubPlacements", null);
            if (subs == null) throw;
            List<object> list = new List<object>();
            foreach (object s in (IEnumerable)subs) if (s != null) list.Add(s);
            foreach (object s in list) RemoveObject(s);
            try { Lock(o); } catch { }
            Call(RequireMethod(o.GetType(), "Remove", new string[] { }, false), o, new object[] { });
        }
    }

    static void OpMacro(object project, object page, JObject a, Dictionary<string, object> r)
    {
        string file = Req(a, "file");
        if (!File.Exists(file)) throw new Exception("Macro file not found: " + file);
        string rep = S(a, "representation", "MultiLine");
        int v = I(a, "variant", 0);
        double x = D(a, "x", 0), y = D(a, "y", 0);
        string anchor = S(a, "anchor", "insertion");
        object[] objs = InsertMacro(page, file, rep, v, x, y);
        double[] bb = BBoxOfAll(objs);
        if (anchor == "top_left")
        {
            // Measure where the macro landed, remove it, insert it again
            // offset so its top-left corner is at (x, y).
            if (bb == null) throw new Exception("Cannot anchor by top-left: no inserted object reports a bounding box.");
            double dx = x - bb[0], dy = y - bb[3];
            if (Math.Abs(dx) > 1e-6 || Math.Abs(dy) > 1e-6)
            {
                // Remove only the first-level objects of the trial copy: a
                // group takes its contents with it, and removing a child whose
                // parent is already gone throws a LockingException.
                HashSet<string> top = new HashSet<string>();
                PropertyInfo flp = GetReadable(page.GetType(), "AllFirstLevelPlacements");
                if (flp != null)
                {
                    object flv = flp.GetValue(page, null);
                    if (flv != null) foreach (object pl in (IEnumerable)flv) if (pl != null) top.Add(Handle(pl));
                }
                foreach (object o in objs)
                    if (o != null && (top.Count == 0 || top.Contains(Handle(o)))) RemoveObject(o);
                objs = InsertMacro(page, file, rep, v, x + dx, y + dy);
                bb = BBoxOfAll(objs);
            }
        }
        else if (anchor != "insertion") throw new Exception("anchor must be 'insertion' or 'top_left'.");

        List<string> handles = new List<string>();
        List<object> devices = new List<object>();
        string first = null;
        foreach (object o in objs)
        {
            if (o == null) continue;
            handles.Add(Handle(o));
            if (!IsDevice(o)) continue;
            if (first == null) first = Handle(o);
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["handle"] = Handle(o);
            d["clrType"] = o.GetType().Name;
            Finish(project, page, o, a, d);
            d["name"] = PropText(o, "Name");
            object fd = TryRead(o, "FunctionDefinition", null);
            if (fd != null) d["functionDefinitionName"] = PropText(fd, "Name");
            List<string> refs = new List<string>();
            object ars = TryRead(o, "ArticleReferences", null);
            if (ars != null) foreach (object ar in (IEnumerable)ars) refs.Add(PropText(ar, "PartNr"));
            d["parts"] = refs;
            double[] ob = null;
            try { ob = BBoxOf(o); } catch { }
            if (ob != null) d["bbox"] = ob;
            devices.Add(d);
        }
        r["count"] = objs.Length;
        r["handles"] = handles;
        r["devices"] = devices;
        if (first != null) r["handle"] = first;
        if (bb != null) { r["bbox"] = bb; r["size"] = new double[] { bb[2] - bb[0], bb[3] - bb[1] }; }
    }

    static void OpUpdate(object project, object page, JObject a, Dictionary<string, string> labels, Dictionary<string, object> r)
    {
        object fn = Resolve(page, Req(a, "ref"), labels);
        Lock(fn);
        r["handle"] = Handle(fn);
        Finish(project, page, fn, a, r);
        r["placed"] = DumpPlacement(fn, false);
    }

    static void OpMove(object page, JObject a, Dictionary<string, string> labels, Dictionary<string, object> r)
    {
        object o = Resolve(page, Req(a, "ref"), labels);
        LockDeep(o);
        PropertyInfo locPi = RequireWritable(o.GetType(), "Location");
        locPi.SetValue(o, MakePoint(locPi.PropertyType, D(a, "x", 0), D(a, "y", 0)), null);
        r["handle"] = Handle(o);
        r["placed"] = DumpPlacement(o, false);
    }

    static void OpRemove(object page, JObject a, Dictionary<string, string> labels, Dictionary<string, object> r)
    {
        List<string> refs = new List<string>();
        if (Has(a, "ref")) refs.Add(Req(a, "ref"));
        if (Has(a, "refs")) foreach (JToken t in (JArray)a["refs"]) refs.Add((string)t);
        if (refs.Count == 0) throw new Exception("'ref' or 'refs' is required.");
        List<object> targets = new List<object>();
        foreach (string rf in refs) targets.Add(Resolve(page, rf, labels));
        foreach (object o in targets) { Lock(o); RemoveObject(o); }
        r["removed"] = targets.Count;
    }

    static void OpDimension(object page, JObject a, Dictionary<string, object> r)
    {
        Type dt = FindType("Eplan.EplApi.DataModel.Graphics.DimensionItem");
        MethodInfo create = null;
        foreach (MethodInfo m in dt.GetMethods())
            if (m.Name == "Create" && m.GetParameters().Length == 4) create = m;
        if (create == null) throw new Exception("DimensionItem has no 4-arg Create. " + MemberList(dt, true));
        Type pt = create.GetParameters()[1].ParameterType;
        object d = Activator.CreateInstance(dt);
        Call(create, d, new object[] { page,
            MakePoint(pt, D(a, "x1", 0), D(a, "y1", 0)),
            MakePoint(pt, D(a, "x2", 0), D(a, "y2", 0)),
            MakePoint(pt, D(a, "lineX", 0), D(a, "lineY", 0)) });
        r["handle"] = Handle(d);
        r["text"] = PropText(d, "DimensionText");
    }

    static void OpLine(object page, JObject a, Dictionary<string, object> r)
    {
        double ax = D(a, "x1", 0), ay = D(a, "y1", 0), bx = D(a, "x2", 0), by = D(a, "y2", 0);
        if (Math.Abs(ax - bx) > 1e-6 && Math.Abs(ay - by) > 1e-6)
            throw new Exception("A connection line must be horizontal or vertical; EPLAN does not treat a diagonal as a wire.");
        Type dclType = FindType("Eplan.EplApi.DataModel.DynamicConnectionLine");
        object dcl = Activator.CreateInstance(dclType);
        Call(RequireMethod(dclType, "Create", new string[] { "Page" }, false), dcl, new object[] { page });
        MethodInfo setG = RequireMethod(dclType, "SetGraphics", new string[] { "PointD", "PointD" }, false);
        Type pt = setG.GetParameters()[0].ParameterType;
        // SetGraphics is RELATIVE to Location: anchor first, then the segment.
        RequireWritable(dclType, "Location").SetValue(dcl, MakePoint(pt, ax, ay), null);
        Call(setG, dcl, new object[] { MakePoint(pt, 0.0, 0.0), MakePoint(pt, bx - ax, by - ay) });
        r["handle"] = Handle(dcl);
    }

    static void OpText(object page, JObject a, Dictionary<string, object> r)
    {
        // Free text (Graphics.Text): the notes, titles and labels a page
        // carries that belong to no device. Verified on 2026.0.3: the
        // instance Create(Page, string, double textHeight) places it, the
        // content is the MultiLangString `Contents` (so "es_ES@..;en_US@..;"
        // works like a function text), position is Location, and Height /
        // Rotation / Justification (JustificationType) are plain members.
        string content = Req(a, "text");
        double height = D(a, "height", 2.5);
        Type tt = FindType("Eplan.EplApi.DataModel.Graphics.Text");
        object t = Activator.CreateInstance(tt);
        if (content.Contains("@") && content.Contains(";"))
        {
            // "es_ES@..;en_US@..;" is EPLAN's own multilingual encoding; the
            // string overload would store it literally, so build the
            // MultiLangString and use that overload.
            MethodInfo createMl = RequireMethod(tt, "Create", new string[] { "Page", "MultiLangString", "Double" }, false);
            Type mlT = createMl.GetParameters()[1].ParameterType;
            object ml = Activator.CreateInstance(mlT);
            Call(RequireMethod(mlT, "SetAsString", new string[] { "String" }, false), ml, new object[] { content });
            Call(createMl, t, new object[] { page, ml, height });
        }
        else
            Call(RequireMethod(tt, "Create", new string[] { "Page", "String", "Double" }, false), t, new object[] { page, content, height });
        PropertyInfo locP = RequireWritable(tt, "Location");
        locP.SetValue(t, MakePoint(locP.PropertyType, D(a, "x", 0), D(a, "y", 0)), null);
        if (Has(a, "angle")) RequireWritable(tt, "Rotation").SetValue(t, D(a, "angle", 0), null);
        if (Has(a, "justification"))
        {
            PropertyInfo j = RequireWritable(tt, "Justification");
            try { j.SetValue(t, Enum.Parse(j.PropertyType, S(a, "justification", ""), true), null); }
            catch (Exception) { throw new Exception("Unknown justification '" + S(a, "justification", "") + "'. Valid: " + string.Join(", ", Enum.GetNames(j.PropertyType))); }
        }
        if (Has(a, "layer")) { PropertyInfo lp = GetWritable(tt, "Layer"); if (lp != null) { object lay = Enum.Parse(lp.PropertyType, S(a, "layer", ""), true); lp.SetValue(t, lay, null); } }
        if (Has(a, "properties")) SetProps(t, (JObject)a["properties"], r);
        r["handle"] = Handle(t);
        try { r["text"] = Call(RequireMethod(tt, "GetDisplayString", new string[] { }, false), t, null); } catch { }
        r["height"] = PropText(t, "Height");
    }

    static void OpFind(object page, JObject a, Dictionary<string, object> r)
    {
        string name = S(a, "name", null), contains = S(a, "contains", null), type = S(a, "type", null);
        int limit = I(a, "limit", 200);
        IEnumerable src = PagePlacements(page);
        if (B(a, "firstLevel", false))
        {
            PropertyInfo fl = GetReadable(page.GetType(), "AllFirstLevelPlacements");
            if (fl != null) { object v = fl.GetValue(page, null); if (v != null) src = (IEnumerable)v; }
        }
        List<object> items = new List<object>();
        int matched = 0;
        foreach (object pl in src)
        {
            if (pl == null) continue;
            string tn = pl.GetType().Name;
            if (type != null && !string.Equals(tn, type, StringComparison.OrdinalIgnoreCase)) continue;
            string n = PropText(pl, "Name");
            string vn = VisibleNameOf(pl);
            if (name != null && n != name && vn != name) continue;
            if (contains != null && !Matches(n, contains) && !Matches(vn, contains)) continue;
            matched++;
            if (items.Count >= limit) continue;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["handle"] = Handle(pl);
            d["clrType"] = tn;
            if (n != null) d["name"] = n;
            if (vn != null && vn != n) d["visibleName"] = vn;
            double[] bb = null;
            try { bb = BBoxOf(pl); } catch { }
            if (bb != null) d["bbox"] = bb;
            object loc = TryRead(pl, "Location", null);
            if (loc != null) d["location"] = PtDict(loc);
            if (IsDevice(pl))
            {
                List<string> refs = new List<string>();
                object ars = TryRead(pl, "ArticleReferences", null);
                if (ars != null) foreach (object ar in (IEnumerable)ars) refs.Add(PropText(ar, "PartNr"));
                d["parts"] = refs;
            }
            items.Add(d);
        }
        r["matched"] = matched;
        r["items"] = items;
    }

    static void OpRead(object page, JObject a, Dictionary<string, string> labels, Dictionary<string, object> r)
    {
        object o = Resolve(page, Req(a, "ref"), labels);
        r["handle"] = Handle(o);
        r["placed"] = DumpPlacement(o, B(a, "pins", true));
    }

    // inspect: read named members of every placement of a CLR type on the page (or the page itself).
    // args: clr (e.g. "Text" or "Page"), members [..], limit
    static void OpInspect(object page, JObject a, Dictionary<string, object> r)
    {
        string clr = S(a, "clr", "Text");
        List<string> members = new List<string>();
        foreach (JToken t in (JArray)a["members"]) members.Add((string)t);
        List<object> rows = new List<object>();
        List<object> targets = new List<object>();
        if (clr == "Page") targets.Add(page);
        else foreach (object pl in PagePlacements(page)) if (pl != null && pl.GetType().Name == clr) targets.Add(pl);
        int lim = I(a, "limit", 50);
        foreach (object o in targets)
        {
            if (rows.Count >= lim) break;
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["handle"] = Handle(o);
            foreach (string m in members)
            {
                try
                {
                    object v = o;
                    foreach (string part in m.Split('.'))
                    {
                        if (v == null) break;
                        v = TryRead(v, part, new List<string>());
                    }
                    if (v != null && v.GetType().Name == "AnyPropertyId")
                    {
                        object iv = null;
                        foreach (MethodInfo mi in v.GetType().GetMethods(BindingFlags.Public | BindingFlags.Static))
                            if ((mi.Name == "op_Implicit" || mi.Name == "op_Explicit") && mi.ReturnType == typeof(int)) iv = mi.Invoke(null, new object[] { v });
                        v = iv == null ? v.ToString() : iv;
                    }
                    if (v != null && v.GetType().Name == "PointD") v = PtDict(v);
                    else if (v != null && !(v is string)) v = v.ToString();
                    d[m] = v;
                }
                catch (Exception e) { d[m] = "ERR " + Flatten(e); }
            }
            rows.Add(d);
        }
        r["rows"] = rows;
    }

    // pageprop: read or write page properties by id: get [ids], set {id: value}
    static void OpPageProp(object page, JObject a, Dictionary<string, object> r)
    {
        object plist = RequireReadable(page.GetType(), "Properties").GetValue(page, null);
        MethodInfo idx = null;
        foreach (PropertyInfo pi in plist.GetType().GetProperties())
        {
            ParameterInfo[] ps = pi.GetIndexParameters();
            if (pi.Name == "Item" && ps.Length == 1 && ps[0].ParameterType.Name == "AnyPropertyId") { idx = pi.GetGetMethod(); break; }
        }
        Type anyT = FindType("Eplan.EplApi.DataModel.AnyPropertyId");
        Dictionary<string, object> got = new Dictionary<string, object>();
        if (Has(a, "get"))
            foreach (JToken t in (JArray)a["get"])
            {
                int id = (int)t;
                try
                {
                    object pid = AnyId(anyT, id);
                    object pv = idx.Invoke(plist, new object[] { pid });
                    got[id.ToString()] = pv == null ? null : pv.ToString();
                }
                catch (Exception e) { got[id.ToString()] = "ERR " + Flatten(e); }
            }
        if (Has(a, "set"))
            foreach (JProperty p in ((JObject)a["set"]).Properties())
            {
                object pid = AnyId(anyT, int.Parse(p.Name));
                object pv = idx.Invoke(plist, new object[] { pid });
                MethodInfo setter = pv.GetType().GetMethod("Set", new Type[] { typeof(string) });
                Call(setter, pv, new object[] { (string)p.Value });
                got["set " + p.Name] = (string)p.Value;
            }
        if (Has(a, "getn"))
            foreach (JToken t in (JArray)a["getn"])
            {
                string n = (string)t;
                try { got[n] = PlainPv(NamedPv(plist, n)); }
                catch (Exception e) { got[n] = "ERR " + Flatten(e); }
            }
        if (Has(a, "setn"))
            foreach (JProperty p in ((JObject)a["setn"]).Properties())
            {
                object pv = NamedPv(plist, p.Name);
                MethodInfo setter = pv.GetType().GetMethod("Set", new Type[] { typeof(string) });
                Call(setter, pv, new object[] { (string)p.Value });
                got["set " + p.Name] = PlainPv(NamedPv(plist, p.Name));
            }
        r["props"] = got;
    }

    static object AnyId(Type anyT, int id)
    {
        foreach (MethodInfo m in anyT.GetMethods(BindingFlags.Public | BindingFlags.Static))
            if (m.Name == "op_Implicit" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int))
                return m.Invoke(null, new object[] { id });
        throw new Exception("AnyPropertyId has no implicit int conversion");
    }
    static object NamedPv(object plist, string n)
    {
        foreach (PropertyInfo pi in plist.GetType().GetProperties())
            if (pi.Name == n && pi.GetIndexParameters().Length == 0) return pi.GetValue(plist, null);
        throw new Exception("no property " + n);
    }
    static string PlainPv(object pv)
    {
        if (pv == null) return null;
        try { MethodInfo m = pv.GetType().GetMethod("ToMultiLangString", Type.EmptyTypes); if (m != null) { object ml = m.Invoke(pv, null); return ml.ToString(); } } catch { }
        return pv.ToString();
    }

    // cloneText: create a free text on THIS page copying the style of a source text (by handle, any page).
    // args: src (handle), text, x, y, [rotation radians override]
    // settext: change contents of an existing text: ref (handle), text
    static object ResolveAny(object page, string handle)
    {
        Type ssT = FindType("Eplan.EplApi.DataModel.StorableObject");
        MethodInfo fromId = null;
        foreach (MethodInfo m in ssT.GetMethods(BindingFlags.Public | BindingFlags.Static))
            if (m.Name == "FromStringIdentifier" && m.GetParameters().Length == 1) fromId = m;
        if (fromId == null) throw new Exception("StorableObject.FromStringIdentifier not found");
        object o = fromId.Invoke(null, new object[] { handle });
        if (o == null) throw new Exception("handle " + handle + " does not resolve");
        return o;
    }
    static void OpCloneText(object page, JObject a, Dictionary<string, object> r)
    {
        object src = ResolveAny(page, Req(a, "src"));
        Type tt = FindType("Eplan.EplApi.DataModel.Graphics.Text");
        object t = Activator.CreateInstance(tt);
        Call(RequireMethod(tt, "Create", new string[] { "Page", "String", "Double" }, false), t, new object[] { page, Req(a, "text"), 2.5 });
        Lock(t);
        foreach (string m in new string[] { "Layer", "Font", "Height", "Justification", "Rotation", "Pen", "TextColor" })
        {
            PropertyInfo rp = GetReadable(tt, m), wp = GetWritable(tt, m);
            if (rp == null || wp == null) continue;
            try { wp.SetValue(t, rp.GetValue(src, null), null); }
            catch (Exception e) { r["copyErr_" + m] = Flatten(e); }
        }
        if (Has(a, "rotation")) RequireWritable(tt, "Rotation").SetValue(t, D(a, "rotation", 0), null);
        PropertyInfo locP = RequireWritable(tt, "Location");
        locP.SetValue(t, MakePoint(locP.PropertyType, D(a, "x", 0), D(a, "y", 0)), null);
        r["handle"] = Handle(t);
    }
    static void OpSetText(object page, JObject a, Dictionary<string, object> r)
    {
        object t = ResolveAny(page, Req(a, "ref"));
        Lock(t);
        Type tt = t.GetType();
        PropertyInfo cp = RequireWritable(tt, "Contents");
        object ml = Activator.CreateInstance(cp.PropertyType);
        Call(RequireMethod(cp.PropertyType, "SetAsString", new string[] { "String" }, false), ml, new object[] { "??_??@" + Req(a, "text") + ";" });
        r["before"] = PropText(t, "Contents");
        cp.SetValue(t, ml, null);
        r["after"] = PropText(t, "Contents");
        r["handle"] = Handle(t);
    }

    static void Dispatch(object project, object page, string kind, JObject a,
                         Dictionary<string, string> labels, Dictionary<string, object> r)
    {
        switch (kind)
        {
            case "symbols":
            {
                Type libType = FindType("Eplan.EplApi.DataModel.MasterData.SymbolLibrary");
                object lib = Activator.CreateInstance(libType, new object[] { project, Req(a, "library") });
                List<object> rows = new List<object>();
                foreach (object s in (IEnumerable)RequireReadable(libType, "Symbols").GetValue(lib, null))
                {
                    if (s == null) continue;
                    string desc = null;
                    try
                    {
                        object pl = TryRead(s, "Properties", new List<string>());
                        object pv = NamedPv(pl, "SYMB_DESC");
                        desc = PlainPv(pv);
                    }
                    catch { }
                    rows.Add(PropText(s, "Name") + " | " + PropText(s, "Type") + " | " + desc);
                }
                r["symbols"] = rows;
                break;
            }
            case "clearpage":
            {
                List<object> all = new List<object>();
                foreach (object pl in PagePlacements(page)) if (pl != null) all.Add(pl);
                int removed = 0; List<string> errs = new List<string>();
                foreach (object pl in all)
                {
                    try { Lock(pl); RemoveObject(pl); removed++; }
                    catch (Exception e) { errs.Add(pl.GetType().Name + ": " + Flatten(e)); }
                }
                r["removed"] = removed; r["errors"] = errs;
                break;
            }
            case "pagenum":
            {
                object plist = RequireReadable(page.GetType(), "Properties").GetValue(page, null);
                object pv = NamedPv(plist, Req(a, "prop"));
                object id = RequireReadable(pv.GetType(), "Id").GetValue(pv, null);
                Type cppT = FindType("Eplan.EplApi.DataModel.ContextPropertyPlacement");
                object cpp = Activator.CreateInstance(cppT);
                MethodInfo cr = RequireMethod(cppT, "CreateFromPageProperties", new string[] { "Page", "PointD", "AnyPropertyId" }, false);
                Call(cr, cpp, new object[] { page, MakePoint(cr.GetParameters()[1].ParameterType, D(a, "x", 404), D(a, "y", 9.5)), id });
                r["handle"] = Handle(cpp);
                r["contents"] = PropText(cpp, "Contents");
                break;
            }
            case "prjmsgs":
            {
                Type mcT = FindType("Eplan.EplApi.EServices.PrjMessagesCollection");
                object mc = Activator.CreateInstance(mcT, new object[] { project });
                r["count"] = PropText(mc, "Count");
                List<object> rows = new List<object>();
                int lim = I(a, "limit", 300);
                foreach (object m in (IEnumerable)mc)
                {
                    if (m == null) continue;
                    if (rows.Count >= lim) break;
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    foreach (PropertyInfo pi in m.GetType().GetProperties())
                    {
                        if (pi.GetIndexParameters().Length > 0) continue;
                        try
                        {
                            object v = pi.GetValue(m, null);
                            if (v == null) continue;
                            string t = v.ToString();
                            if (pi.Name.StartsWith("Object") && !(v is string)) t = PropText(v, "Name") ?? t;
                            d[pi.Name] = t.Length > 200 ? t.Substring(0, 200) : t;
                        }
                        catch { }
                    }
                    rows.Add(d);
                }
                r["rows"] = rows;
                break;
            }
            case "cppinfo":
            {
                List<object> rows = new List<object>();
                foreach (object pl in PagePlacements(page))
                {
                    if (pl == null || pl.GetType().Name != "ContextPropertyPlacement") continue;
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["handle"] = Handle(pl);
                    d["location"] = PtDict(TryRead(pl, "Location", new List<string>()));
                    object plist = TryRead(pl, "Properties", new List<string>());
                    List<object> ids = new List<object>();
                    object ex = plist == null ? null : TryRead(plist, "ExistingIds", new List<string>());
                    if (ex != null) foreach (object id in (IEnumerable)ex) ids.Add(id == null ? null : id.ToString());
                    d["existingIds"] = ids;
                    List<string> mem = new List<string>();
                    foreach (PropertyInfo pi in pl.GetType().GetProperties()) mem.Add(pi.Name);
                    d["members"] = mem;
                    rows.Add(d);
                }
                r["rows"] = rows;
                break;
            }
            case "funcs":
            {
                // project-wide function list: contains filter on name; props = extra named properties
                Type finderT = FindType("Eplan.EplApi.DataModel.DMObjectsFinder");
                object finder = Activator.CreateInstance(finderT, new object[] { project });
                MethodInfo gf = null;
                foreach (MethodInfo m in finderT.GetMethods())
                    if (m.Name == "GetFunctions" && m.GetParameters().Length == 1) gf = m;
                object arr = gf.Invoke(finder, new object[] { null });
                string contains = S(a, "contains", null);
                List<string> props = new List<string>();
                if (Has(a, "props")) foreach (JToken t in (JArray)a["props"]) props.Add((string)t);
                List<object> rows = new List<object>();
                int lim = I(a, "limit", 2000);
                foreach (object fn in (IEnumerable)arr)
                {
                    if (fn == null) continue;
                    string n = PropText(fn, "Name");
                    if (contains != null && (n == null || n.IndexOf(contains, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                    if (rows.Count >= lim) break;
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["n"] = n;
                    d["t"] = fn.GetType().Name;
                    object pg = TryRead(fn, "Page", null);
                    d["pg"] = pg == null ? null : PropText(pg, "Name");
                    d["h"] = Handle(fn);
                    object arsx = TryRead(fn, "ArticleReferences", null);
                    if (arsx != null) { int nar = 0; foreach (object ar in (IEnumerable)arsx) nar++; d["parts"] = nar; }
                    object pl = TryRead(fn, "Properties", null);
                    foreach (string p in props)
                    {
                        try { d[p] = PlainPv(NamedPv(pl, p)); } catch (Exception e) { d[p] = "ERR"; }
                    }
                    rows.Add(d);
                }
                r["rows"] = rows;
                break;
            }
            case "ipaudit":
            {
                List<object> rows = new List<object>();
                object pages = RequireReadable(project.GetType(), "Pages").GetValue(project, null);
                foreach (object pgx in (IEnumerable)pages)
                {
                    if (pgx == null) continue;
                    string pn = PropText(pgx, "Name");
                    foreach (object pl in PagePlacements(pgx))
                    {
                        if (pl == null || pl.GetType().Name != "InterruptionPoint") continue;
                        List<string> tx = new List<string>();
                        object pps = TryRead(pl, "PropertyPlacements", null);
                        if (pps != null) foreach (object pp in (IEnumerable)pps) { string t = PropText(pp, "Contents"); if (!string.IsNullOrEmpty(t)) tx.Add(t); }
                        object loc = TryRead(pl, "Location", null);
                        rows.Add(pn + "|" + PropText(pl, "Name") + "|" + (loc == null ? "" : PtDict(loc)["x"] + "," + PtDict(loc)["y"]) + "|" + string.Join(" ~ ", tx.ToArray()));
                    }
                }
                r["rows"] = rows;
                break;
            }
            case "cloneGfx":
            {
                // rect / line graphic with Pen + Layer copied from src (handle)
                object src = ResolveAny(page, Req(a, "src"));
                string kindG = S(a, "kind", "rect");
                Type gt = FindType(kindG == "line" ? "Eplan.EplApi.DataModel.Graphics.Line" : "Eplan.EplApi.DataModel.Graphics.Rectangle");
                object g = Activator.CreateInstance(gt);
                Call(RequireMethod(gt, "Create", new string[] { "Page" }, false), g, new object[] { page });
                Lock(g);
                if (kindG == "line")
                {
                    PropertyInfo sp = RequireWritable(gt, "StartPoint"), ep = RequireWritable(gt, "EndPoint");
                    sp.SetValue(g, MakePoint(sp.PropertyType, D(a, "x1", 0), D(a, "y1", 0)), null);
                    ep.SetValue(g, MakePoint(ep.PropertyType, D(a, "x2", 0), D(a, "y2", 0)), null);
                }
                else
                {
                    MethodInfo sa = RequireMethod(gt, "SetArea", new string[] { "PointD", "PointD" }, false);
                    Type pt = sa.GetParameters()[0].ParameterType;
                    Call(sa, g, new object[] { MakePoint(pt, D(a, "x1", 0), D(a, "y1", 0)), MakePoint(pt, D(a, "x2", 0), D(a, "y2", 0)) });
                }
                foreach (string m in new string[] { "Layer", "Pen" })
                {
                    PropertyInfo rp = GetReadable(src.GetType(), m), wp = GetWritable(gt, m);
                    if (rp == null || wp == null) { r["copyMissing_" + m] = true; continue; }
                    try { wp.SetValue(g, rp.GetValue(src, null), null); } catch (Exception e) { r["copyErr_" + m] = Flatten(e); }
                }
                r["handle"] = Handle(g);
                break;
            }
            case "mergeTwins":
            {
                // for each name: copy article references from the UNPLACED twin to the PLACED one(s), then remove the unplaced twin
                Type finderT = FindType("Eplan.EplApi.DataModel.DMObjectsFinder");
                object finder = Activator.CreateInstance(finderT, new object[] { project });
                MethodInfo gf = null;
                foreach (MethodInfo m in finderT.GetMethods())
                    if (m.Name == "GetFunctions" && m.GetParameters().Length == 1) gf = m;
                HashSet<string> names = new HashSet<string>();
                foreach (JToken t in (JArray)a["names"]) names.Add((string)t);
                Dictionary<string, List<object>> placedBy = new Dictionary<string, List<object>>(), unplBy = new Dictionary<string, List<object>>();
                foreach (object fn in (IEnumerable)gf.Invoke(finder, new object[] { null }))
                {
                    if (fn == null) continue;
                    string n = PropText(fn, "Name");
                    if (!names.Contains(n)) continue;
                    Dictionary<string, List<object>> tgt = TryRead(fn, "Page", null) != null ? placedBy : unplBy;
                    if (!tgt.ContainsKey(n)) tgt[n] = new List<object>();
                    tgt[n].Add(fn);
                }
                List<string> done = new List<string>(), errs = new List<string>();
                foreach (string n in names)
                {
                    if (!placedBy.ContainsKey(n) || !unplBy.ContainsKey(n)) continue;
                    try
                    {
                        object main = placedBy[n][0];
                        Lock(main);
                        List<string> parts = new List<string>();
                        foreach (object u in unplBy[n])
                        {
                            object ars = TryRead(u, "ArticleReferences", null);
                            if (ars != null) foreach (object ar in (IEnumerable)ars) parts.Add(PropText(ar, "PartNr"));
                        }
                        Dictionary<string, object> rr = new Dictionary<string, object>();
                        foreach (string pn in parts) if (!string.IsNullOrEmpty(pn)) AddPart(main, pn, rr);
                        foreach (object u in unplBy[n]) { Lock(u); RemoveObject(u); }
                        done.Add(n + " <- " + string.Join(",", parts.ToArray()));
                    }
                    catch (Exception e) { errs.Add(n + ": " + Flatten(e)); }
                }
                r["done"] = done; r["errors"] = errs;
                break;
            }
            case "rmUnplaced":
            {
                // remove UNPLACED functions whose Name is in names (only when no-page)
                Type finderT = FindType("Eplan.EplApi.DataModel.DMObjectsFinder");
                object finder = Activator.CreateInstance(finderT, new object[] { project });
                MethodInfo gf = null;
                foreach (MethodInfo m in finderT.GetMethods())
                    if (m.Name == "GetFunctions" && m.GetParameters().Length == 1) gf = m;
                HashSet<string> names = new HashSet<string>();
                foreach (JToken t in (JArray)a["names"]) names.Add((string)t);
                bool requirePlacedTwin = B(a, "requirePlacedTwin", true);
                List<object> all = new List<object>();
                foreach (object fn in (IEnumerable)gf.Invoke(finder, new object[] { null })) if (fn != null) all.Add(fn);
                HashSet<string> placed = new HashSet<string>();
                foreach (object fn in all) if (TryRead(fn, "Page", null) != null) placed.Add(PropText(fn, "Name"));
                List<string> removed = new List<string>(), skipped = new List<string>();
                foreach (object fn in all)
                {
                    string n = PropText(fn, "Name");
                    if (!names.Contains(n) || TryRead(fn, "Page", null) != null) continue;
                    if (requirePlacedTwin && !placed.Contains(n)) { skipped.Add(n); continue; }
                    try { Lock(fn); RemoveObject(fn); removed.Add(n); } catch (Exception e) { skipped.Add(n + " ERR " + Flatten(e)); }
                }
                r["removed"] = removed; r["skipped"] = skipped;
                break;
            }
            case "unplaced":
            {
                // create an unplaced function in the project copying the FunctionDefinition of 'like' (handle)
                object like = ResolveAny(page, Req(a, "like"));
                object fd = RequireReadable(like.GetType(), "FunctionDefinition").GetValue(like, null);
                Type ft = like.GetType();
                object fn = Activator.CreateInstance(ft);
                MethodInfo cr = null;
                foreach (MethodInfo m in ft.GetMethods())
                {
                    ParameterInfo[] ps = m.GetParameters();
                    if (m.Name == "Create" && !m.IsStatic && ps.Length == 2 && ps[0].ParameterType.Name == "Project" && ps[1].ParameterType.Name == "FunctionDefinition") cr = m;
                }
                if (cr == null) throw new Exception("no Create(Project, FunctionDefinition) on " + ft.Name);
                Call(cr, fn, new object[] { project, fd });
                Lock(fn);
                SetTag(page, fn, Req(a, "tag"), S(a, "visibleName", null), B(a, "allowMerge", true), r);
                if (Has(a, "properties")) SetProps(fn, (JObject)a["properties"], r);
                r["handle"] = Handle(fn);
                r["name"] = PropText(fn, "Name");
                break;
            }
            case "ppset":
            {
                // property placements of a symbol reference: report and optionally set named props on each
                object o = Resolve(page, Req(a, "ref"), labels);
                LockDeep(o);
                if (B(a, "local", true))
                {
                    PropertyInfo ul = GetWritable(o.GetType(), "UseLocalPropertyPlacements");
                    if (ul != null) try { ul.SetValue(o, true, null); } catch (Exception e) { r["localErr"] = Flatten(e); }
                }
                object pps = TryRead(o, "PropertyPlacements", null);
                List<object> rows = new List<object>();
                int k = 0;
                if (pps != null)
                    foreach (object pp in (IEnumerable)pps)
                    {
                        Dictionary<string, object> d = new Dictionary<string, object>();
                        d["i"] = k;
                        object dp = TryRead(pp, "DisplayedProperty", null);
                        if (dp != null)
                        {
                            object iv = null;
                            foreach (MethodInfo mi in dp.GetType().GetMethods(BindingFlags.Public | BindingFlags.Static))
                                if ((mi.Name == "op_Implicit" || mi.Name == "op_Explicit") && mi.ReturnType == typeof(int)) iv = mi.Invoke(null, new object[] { dp });
                            d["prop"] = iv;
                        }
                        d["loc"] = PtDict(TryRead(pp, "Location", null));
                        d["txt"] = PropText(pp, "Contents");
                        object pl = TryRead(pp, "Properties", null);
                        JObject setAll = Has(a, "set") ? (JObject)a["set"] : null;
                        JObject setOne = (Has(a, "per") && ((JObject)a["per"])[k.ToString()] != null) ? (JObject)((JObject)a["per"])[k.ToString()] : null;
                        foreach (JObject sj in new JObject[] { setAll, setOne })
                        {
                            if (sj == null) continue;
                            try { Lock(pp); } catch { }
                            foreach (JProperty p in sj.Properties())
                            {
                                try
                                {
                                    if (p.Name == "Location") { string[] xy = ((string)p.Value).Split(','); PropertyInfo lp = RequireWritable(pp.GetType(), "Location"); lp.SetValue(pp, MakePoint(lp.PropertyType, double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture)), null); }
                                    else { object pv = NamedPv(pl, p.Name); pv.GetType().GetMethod("Set", new Type[] { typeof(string) }).Invoke(pv, new object[] { (string)p.Value }); }
                                    d["set_" + p.Name] = "ok";
                                }
                                catch (Exception e) { d["set_" + p.Name] = Flatten(e); }
                            }
                        }
                        try { d["dir"] = PlainPv(NamedPv(pl, "INSTANCE_DIRECTION")); } catch { }
                        rows.Add(d);
                        k++;
                    }
                r["pps"] = rows;
                r["handle"] = Handle(o);
                break;
            }
            case "cloneText": OpCloneText(page, a, r); break;
            case "settext": OpSetText(page, a, r); break;
            case "inspect": OpInspect(page, a, r); break;
            case "pageprop": OpPageProp(page, a, r); break;
            case "place": OpPlace(project, page, a, r); break;
            case "rect": OpRect(project, page, a, r); break;
            case "macro": OpMacro(project, page, a, r); break;
            case "update": OpUpdate(project, page, a, labels, r); break;
            case "move": OpMove(page, a, labels, r); break;
            case "remove": OpRemove(page, a, labels, r); break;
            case "dimension": OpDimension(page, a, r); break;
            case "line": OpLine(page, a, r); break;
            case "text": OpText(page, a, r); break;
            case "find": OpFind(page, a, r); break;
            case "read": OpRead(page, a, labels, r); break;
            default: throw new Exception("Unknown op '" + kind + "'. Known: place, rect, macro, update, move, remove, dimension, line, text, find, read.");
        }
    }

    // ---- the run -----------------------------------------------------------
    static void RunOps(string opsPath, string resultPath)
    {
        if (string.IsNullOrEmpty(opsPath) || string.IsNullOrEmpty(resultPath)) return;
        Dictionary<string, object> results = new Dictionary<string, object>();
        Type lsType = null;
        object lockStep = null;
        try
        {
            JObject req = JObject.Parse(File.ReadAllText(opsPath));
            lsType = FindType("Eplan.EplApi.DataModel.LockingStep");
            lockStep = Activator.CreateInstance(lsType);
            object project = ResolveProject(S(req, "project", ""));
            results["project"] = PropText(project, "ProjectName");
            if (B(req, "write", true))
                GuardScratch(project, B(req, "allowReal", false), S(req, "scratchRoot", ""));
            object page = FindPage(project, Req(req, "page"));
            results["page"] = PropText(page, "Name");
            if (B(req, "write", true)) { Lock(project); Lock(page); }

            JArray ops = (JArray)req["ops"];
            bool stop = B(req, "stopOnError", true);
            Dictionary<string, string> labels = new Dictionary<string, string>();
            List<object> outs = new List<object>();
            int failed = 0;
            for (int i = 0; i < ops.Count; i++)
            {
                JObject op = (JObject)ops[i];
                string kind = S(op, "op", "");
                string label = S(op, "label", null);
                Dictionary<string, object> r = new Dictionary<string, object>();
                r["index"] = i;
                r["op"] = kind;
                if (label != null) r["label"] = label;
                try
                {
                    object pg = page;
                    if (Has(op, "page"))
                    {
                        pg = FindPage(project, S(op, "page", ""));
                        if (B(req, "write", true)) Lock(pg);
                        r["page"] = PropText(pg, "Name");
                    }
                    Dispatch(project, pg, kind, op, labels, r);
                    r["success"] = true;
                    if (label != null && r.ContainsKey("handle")) labels[label] = (string)r["handle"];
                }
                catch (Exception ex)
                {
                    r["success"] = false;
                    r["error"] = Flatten(ex);
                    failed++;
                }
                outs.Add(r);
                if (failed > 0 && stop) { results["stoppedAt"] = i; break; }
            }
            results["ops"] = outs;
            results["labels"] = labels;
            results["failed"] = failed;
            results["allOk"] = failed == 0;
            if (B(req, "readBack", false))
            {
                string[] types = null;
                if (Has(req, "types"))
                {
                    List<string> tl = new List<string>();
                    foreach (JToken t in (JArray)req["types"]) tl.Add((string)t);
                    types = tl.ToArray();
                }
                Dictionary<string, object> after = ReadPage(page, I(req, "limit", 1000), B(req, "pins", false), types);
                // Attach each placement's text boxes, for the overlap check.
                Dictionary<string, Dictionary<string, object>> byHandle = new Dictionary<string, Dictionary<string, object>>();
                foreach (object it in (List<object>)after["placements"])
                {
                    Dictionary<string, object> d = (Dictionary<string, object>)it;
                    byHandle[(string)d["handle"]] = d;
                }
                foreach (object pl in PagePlacements(page))
                {
                    if (pl == null) continue;
                    string h = Handle(pl);
                    if (!byHandle.ContainsKey(h)) continue;
                    List<object> tb = TextBoxes(pl);
                    if (tb.Count > 0) byHandle[h]["texts"] = tb;
                }
                results["page_after"] = after;
            }
            results["success"] = true;
        }
        catch (Exception ex)
        {
            results["success"] = false;
            results["error"] = Flatten(ex);
        }
        finally
        {
            if (lockStep != null)
            {
                try { lsType.GetMethod("Dispose").Invoke(lockStep, null); }
                catch { }
            }
        }
        File.WriteAllText(resultPath, _McpJson(results));
    }

    [Start]
    public void Run()
    {
        RunOps(@"D:\work\tmp_migrate\engine\ops.json", @"D:\work\tmp_migrate\engine\result.json");
    }
}

public enum JTokenType { Null, Object, Array, String, Number, Boolean }

public class JToken
{
    public JTokenType Type;
    public object V;
    public static explicit operator string(JToken t)
    {
        if (t == null || t.V == null) return null;
        if (t.V is double) return ((double)t.V).ToString(CultureInfo.InvariantCulture);
        if (t.V is bool) return ((bool)t.V) ? "true" : "false";
        return t.V.ToString();
    }
    public static explicit operator double(JToken t)
    {
        if (t.V is double) return (double)t.V;
        return double.Parse((string)t, CultureInfo.InvariantCulture);
    }
    public static explicit operator int(JToken t) { return (int)Math.Round((double)t); }
    public static explicit operator bool(JToken t)
    {
        if (t.V is bool) return (bool)t.V;
        return ((string)t).ToLowerInvariant() == "true";
    }
}

public class JProperty { public string Name; public JToken Value; }

public class JObject : JToken
{
    public List<JProperty> Props = new List<JProperty>();
    public JObject() { Type = JTokenType.Object; }
    public bool TryGetValue(string k, out JToken t)
    {
        foreach (JProperty p in Props) if (p.Name == k) { t = p.Value; return true; }
        t = null; return false;
    }
    public JToken this[string k] { get { JToken t; return TryGetValue(k, out t) ? t : null; } }
    public IEnumerable<JProperty> Properties() { return Props; }
    public static JObject Parse(string s) { int i = 0; return (JObject)JParser.Value(s, ref i); }
}

public class JArray : JToken, IEnumerable<JToken>
{
    public List<JToken> Items = new List<JToken>();
    public JArray() { Type = JTokenType.Array; }
    public int Count { get { return Items.Count; } }
    public JToken this[int i] { get { return Items[i]; } }
    public IEnumerator<JToken> GetEnumerator() { return Items.GetEnumerator(); }
    IEnumerator IEnumerable.GetEnumerator() { return Items.GetEnumerator(); }
}

public static class JParser
{
    static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
    public static JToken Value(string s, ref int i)
    {
        Ws(s, ref i);
        char c = s[i];
        if (c == '{')
        {
            JObject o = new JObject(); i++; Ws(s, ref i);
            if (s[i] == '}') { i++; return o; }
            while (true)
            {
                Ws(s, ref i);
                string k = Str(s, ref i); Ws(s, ref i);
                if (s[i] != ':') throw new Exception("JSON: ':' expected at " + i);
                i++;
                JProperty p = new JProperty(); p.Name = k; p.Value = Value(s, ref i); o.Props.Add(p);
                Ws(s, ref i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return o; }
                throw new Exception("JSON: ',' or '}' expected at " + i);
            }
        }
        if (c == '[')
        {
            JArray a = new JArray(); i++; Ws(s, ref i);
            if (s[i] == ']') { i++; return a; }
            while (true)
            {
                a.Items.Add(Value(s, ref i)); Ws(s, ref i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return a; }
                throw new Exception("JSON: ',' or ']' expected at " + i);
            }
        }
        JToken t = new JToken();
        if (c == '"') { t.Type = JTokenType.String; t.V = Str(s, ref i); return t; }
        if (s.Substring(i).StartsWith("true")) { i += 4; t.Type = JTokenType.Boolean; t.V = true; return t; }
        if (s.Substring(i).StartsWith("false")) { i += 5; t.Type = JTokenType.Boolean; t.V = false; return t; }
        if (s.Substring(i).StartsWith("null")) { i += 4; t.Type = JTokenType.Null; t.V = null; return t; }
        int st = i;
        while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
        t.Type = JTokenType.Number;
        t.V = double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
        return t;
    }
    static string Str(string s, ref int i)
    {
        if (s[i] != '"') throw new Exception("JSON: string expected at " + i);
        i++;
        StringBuilder b = new StringBuilder();
        while (s[i] != '"')
        {
            char c = s[i++];
            if (c != '\\') { b.Append(c); continue; }
            char e = s[i++];
            switch (e)
            {
                case 'n': b.Append('\n'); break;
                case 't': b.Append('\t'); break;
                case 'r': b.Append('\r'); break;
                case 'b': b.Append('\b'); break;
                case 'f': b.Append('\f'); break;
                case 'u': b.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                default: b.Append(e); break;
            }
        }
        i++;
        return b.ToString();
    }
}
