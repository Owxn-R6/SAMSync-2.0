// ORBIT's checks. Every one uses a throwaway folder and made-up people, never ORBIT's real saved file.
//   dotnet run --project tests/Orbit.Tests                 (stops with an error code if any check fails, so GitHub can use it too)
//   dotnet run --project tests/Orbit.Tests Journey Web     (only those files, while you work on them)
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

static class Program
{
    static int count, failed;

    static int Main(string[] only)
    {
        var all = new Dictionary<string, Action> { { "Store", StoreTests.Run }, { "AutoRaise", AutoRaiseTests.Run }, { "Engine", EngineTests.Run }, { "Web", WebTests.Run }, { "SamSync", SamSyncTests.Run }, { "Journey", JourneyTests.Run }, { "Postgres", PostgresTests.Run } };
        if (only.Any(n => !all.ContainsKey(n))) { Console.WriteLine("Pick from: " + string.Join(" ", all.Keys)); return 2; }
        foreach (var t in all) if (only.Length == 0 || only.Contains(t.Key)) t.Value();
        Console.WriteLine("\n" + (count - failed) + " of " + count + " passed");
        return failed == 0 ? 0 : 1;
    }

    // TO ADD A CHECK: Check("what should be true, in plain words", the test itself). Put it in StoreTests.cs for accounts and saving, , EngineTests.cs for Snow Atlas, or WebTests.cs for the Azure version
    public static void Section(string name) { Console.WriteLine(name); }
    public static void Check(string what, bool pass) { count++; if (!pass) failed++; Console.WriteLine((pass ? "  ok    " : "  FAIL  ") + what); }
    public static string TempFolder() { return Path.Combine(Path.GetTempPath(), "orbit-test-" + Guid.NewGuid().ToString("N")); }

    // With("op", "login", "user", "kim") makes a request
    public static Dictionary<string, object> With(params object[] pairs)
    {
        var d = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
        return d;
    }
}

// An answer from ORBIT, read by path: a["data", "am", "X Ltd"]. Missing anywhere along the way gives null
class Answer
{
    readonly object root;
    public Answer(string json) { root = Json.Read(json); }
    public object this[params string[] path]
    {
        get
        {
            object at = root;
            foreach (string k in path)
            {
                var d = at as Dictionary<string, object>; object next;
                at = d != null && d.TryGetValue(k, out next) ? next : null;
            }
            return at;
        }
    }
    public string Text(params string[] path) { return this[path] as string ?? ""; }
    public bool Yes(params string[] path) { return true.Equals(this[path]); }
    public int Number(params string[] path) { return this[path] is int ? (int)this[path] : -1; }
    public int Size(params string[] path) { var c = this[path] as ICollection; return c == null ? 0 : c.Count; }
    public string Code { get { return Text("code"); } }
    public bool Ok { get { return Yes("ok"); } }
    public string Joined(params string[] path) { var l = this[path] as IEnumerable; return l == null ? "" : string.Join(",", l.Cast<object>().OrderBy(x => x.ToString(), StringComparer.Ordinal)); }
}
