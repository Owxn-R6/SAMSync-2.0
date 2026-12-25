// For developers: Customer Journey's calls, renewals and promises, saved in the made-up feed so every button can be tried without Sync's database.
// Nothing is written to disk: stop the server and they're gone. The real one is JourneyWork.cs, and the checks in front of both are Journey.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
class PracticeCalls : IJourney
{
    readonly Dictionary<string, object> all;
    public PracticeCalls(Dictionary<string, object> latest) { all = latest; }

    public void Do(string what, Dictionary<string, object> ask, string who)
    {
        lock (all)
        {
            string id = Json.Str(ask, "id"), now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture); if (id == "" && what != "kept") id = Guid.NewGuid().ToString();
            if (what == "services") { Service(id, ask); all["v"] = (Json.Int(all, "v") ?? 0) + 1; return; }
            var c = Json.List(all, "customers").First(x => Json.Str(x, "id") == Json.Str(ask, "account"));
            if (what == "book")
            {
                Put(c, "meets", id, new Dictionary<string, object> { { "id", id }, { "title", ask["title"] }, { "kind", ask["kind"] }, { "status", "Confirmed" }, { "day", ask["day"] }, { "time", ask["time"] }, { "mins", ask["mins"] }, { "who", "You" }, { "people", ask["people"] }, { "note", ask["note"] }, { "join", "" }, { "at", now } });
            }
            else if (what == "cancel") Put(c, "meets", id, null);
            else if (what == "wrote")
            {
                var m = Json.List(c, "meets").FirstOrDefault(x => Json.Str(x, "id") == id); if (m != null) m["status"] = "Completed";
                id = Guid.NewGuid().ToString();
                Put(c, "spoke", id, new Dictionary<string, object> { { "id", id }, { "kind", ask["kind"] }, { "day", ask["day"] }, { "people", ask["people"] }, { "summary", ask["summary"] }, { "outcome", ask["outcome"] }, { "next", ask["next"] }, { "nextWho", ask["nextWho"] }, { "done", false }, { "who", "You" } });
            }
            else if (what == "follow") Json.List(c, "spoke").First(x => Json.Str(x, "id") == id)["done"] = ask["done"];
            else if (what == "renewal")
            {
                var d = Json.List(c, "deals").First(x => Json.Str(x, "id") == id); d["svc"] = ask["service"]; d["told"] = ask["told"]; d["answer"] = ask["answer"]; d["at"] = now;
                var s = Json.List(all, "services").FirstOrDefault(x => Json.Str(x, "id") == Json.Str(d, "svc")); var last = s == null ? null : NoticeDays.LastDay(Day(Json.Str(d, "end")), Json.Int(s, "amount"), Json.Str(s, "unit"));
                d["by"] = last == null ? "" : last.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            else if (what == "kept") { var k = Json.Dict(c, "kept") ?? new Dictionary<string, object>(); if ((bool)ask["done"]) k[Json.Str(ask, "promise")] = ask["day"]; else k.Remove(Json.Str(ask, "promise")); c["kept"] = k; }
            all["v"] = (Json.Int(all, "v") ?? 0) + 1;
        }
    }

    void Service(string id, Dictionary<string, object> ask)
    {
        if (ask.ContainsKey("off")) { Put(all, "services", id, null); return; }
        foreach (var p in (List<Dictionary<string, object>>)ask["promises"]) if (Json.Str(p, "id") == "") p["id"] = Guid.NewGuid().ToString();
        Put(all, "services", id, new Dictionary<string, object>(ask) { ["id"] = id });
    }
    // Swaps one row for another, adds it when it's new, or takes it out when there's nothing to put there
    static void Put(Dictionary<string, object> where, string list, string id, Dictionary<string, object> row)
    {
        var l = Json.List(where, list).Where(x => Json.Str(x, "id") != id).ToList(); if (row != null) l.Insert(0, row); where[list] = l;
    }
    static DateTime Day(string d) { return DateTime.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture); }

    // Made-up numbers that still add up: closed less opened is always the change in how many are open
    public Dictionary<string, object> Report(string account, string from, string to)
    {
        int days = (Day(to) - Day(from)).Days + 1, seed = Math.Abs(account.Aggregate(7, (n, ch) => (n * 31 + ch) % 9973)), opened = days * (4 + seed % 5) / 30, closed = opened + seed % 4, start = 5 + seed % 6;
        var c = Json.List(all, "customers").First(x => Json.Str(x, "id") == account); int team = opened / 3, them = opened - team;
        Func<int, int, int, Dictionary<string, object>> t = (o, z, open) => new Dictionary<string, object> { { "opened", o }, { "closed", z }, { "openStart", open }, { "openEnd", open + o - z }, { "byOrbit", 0 }, { "byCustomer", them }, { "byTeam", team }, { "notKnown", 0 }, { "timed", z }, { "mean", 4.2 }, { "median", 3 }, { "age", 6.5 } };
        return new Dictionary<string, object> { { "from", from }, { "to", to }, { "tickets", t(opened, closed, start) }, { "before", t(opened + 2, opened, start - 2) },
            { "spoke", Json.List(c, "spoke").Where(s => string.CompareOrdinal(Json.Str(s, "day"), from) >= 0 && string.CompareOrdinal(Json.Str(s, "day"), to) <= 0).ToList() } };
    }
}
