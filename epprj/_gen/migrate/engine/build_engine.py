"""Build engine.cs from the MCP's reflection-based batch script, replacing Newtonsoft with a shim.

Usage: python build_engine.py <source batch script .cs> <out engine.cs>
The engine reads ops from D:\\work\\tmp_migrate\\engine\\ops.json and writes result.json next to it.
"""
import re
import sys

src, out = sys.argv[1], sys.argv[2]
code = open(src, encoding="utf-8").read()

code = code.replace("using Newtonsoft.Json.Linq;\n", "using System.Globalization;\n")
code = re.sub(r"public class McpOps_\w+", "public class MigrateEngine", code)
code = re.sub(r'RunOps\(@"[^"]*",\s*@"[^"]*"\);',
              r'RunOps(@"D:\\work\\tmp_migrate\\engine\\ops.json", @"D:\\work\\tmp_migrate\\engine\\result.json");',
              code)

SHIM = r'''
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
'''
code = code.rstrip() + "\n" + SHIM
assert "Newtonsoft" not in code, "Newtonsoft still referenced"
open(out, "w", encoding="utf-8").write(code)
print("ok", len(code))
