// JSON text in and out, and safe ways to read a value that might be missing or the wrong kind.
// This is the only file that knows which JSON library is used.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public static class Json
{
    // Anything nested deeper than this is refused, so a hostile message can't tie ORBIT up
    const int Depth = 60;

    // Objects become Dictionary<string, object>, lists become object[], whole numbers int (or long), other numbers decimal (or double)
    public static object Read(string text)
    {
        using (var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = Depth })) return Plain(doc.RootElement);
    }
    public static string Write(object value) { return JsonSerializer.Serialize(value); }

    static object Plain(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var d = new Dictionary<string, object>();
                foreach (var p in e.EnumerateObject()) d[p.Name] = Plain(p.Value);
                return d;
            case JsonValueKind.Array: return e.EnumerateArray().Select(Plain).ToArray();
            case JsonValueKind.String: return e.GetString();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number:
                int i; long l; decimal m;
                if (e.TryGetInt32(out i)) return i;
                if (e.TryGetInt64(out l)) return l;
                return e.TryGetDecimal(out m) ? m : (object)e.GetDouble();
            default: return null;
        }
    }

    // These never fail. A missing value gives "", false, null or an empty list. Use them for anything that came from outside
    static object At(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v : null; }

    public static string Str(Dictionary<string, object> d, string k) { return Convert.ToString(At(d, k), CultureInfo.InvariantCulture) ?? ""; }
    public static bool Bool(Dictionary<string, object> d, string k) { object v = At(d, k); return v is bool ? (bool)v : string.Equals(v as string, "true", StringComparison.OrdinalIgnoreCase); }
    public static int? Int(Dictionary<string, object> d, string k) { int n; return int.TryParse(Str(d, k), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : (int?)null; }
    public static Dictionary<string, object> Dict(Dictionary<string, object> d, string k) { return At(d, k) as Dictionary<string, object>; }
    public static List<Dictionary<string, object>> List(Dictionary<string, object> d, string k) { return List(At(d, k)); }
    public static List<Dictionary<string, object>> List(object v)
    {
        return v is IEnumerable && !(v is string) ? ((IEnumerable)v).OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
    }
}