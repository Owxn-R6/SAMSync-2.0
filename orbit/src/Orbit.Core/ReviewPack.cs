// A customer's review pack: Present's slides as a document to send or print (18 Dec 2026). The page works the numbers out from their reading
// (review-pack.js). This checks what it sent, and turns it into the finished document. OrbitStore keeps it, and PostgresWork files a copy for SAMSync.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

public static class ReviewPack
{
    const int MaxRows = 40, MaxText = 240;
    static readonly string[] States = { "done", "open", "unknown" };

    // Keeps only what a pack is made of, each the right kind and a sensible size. Null when it isn't a pack: a page can be tampered with
    public static Dictionary<string, object> Clean(Dictionary<string, object> sent)
    {
        int? score = Percent(sent, "score"), to = Percent(sent, "to"), target = Percent(sent, "target");
        if (score == null || to == null || target == null || to < score) return null;
        var parts = Rows(sent, "parts", p => { int? now = Percent(p, "now"), then = Percent(p, "then"); return now == null || then == null || Text(p, "name") == "" ? null : new Dictionary<string, object> { { "name", Text(p, "name") }, { "note", Text(p, "note") }, { "now", now }, { "then", then } }; });
        var plan = Rows(sent, "plan", p => { int? at = Percent(p, "at"); return at == null || Text(p, "what") == "" ? null : new Dictionary<string, object> { { "key", Text(p, "key") }, { "part", Text(p, "part") }, { "what", Text(p, "what") }, { "why", Text(p, "why") }, { "at", at } }; });
        var facts = Rows(sent, "facts", p => Text(p, "label") == "" ? null : new Dictionary<string, object> { { "label", Text(p, "label") }, { "now", Text(p, "now") }, { "then", Text(p, "then") } });
        if (parts == null || parts.Count == 0 || plan == null || facts == null) return null;
        var pack = new Dictionary<string, object> { { "score", score }, { "to", to }, { "target", target }, { "parts", parts }, { "plan", plan }, { "facts", facts } };
        var last = Json.Dict(sent, "since");
        if (last != null)
        {
            DateTime at; int? was = Percent(last, "was");
            var items = Rows(last, "items", p => Text(p, "what") == "" || !States.Contains(Text(p, "state")) ? null : new Dictionary<string, object> { { "what", Text(p, "what") }, { "state", Text(p, "state") } });
            if (was == null || items == null || !When(Text(last, "at"), out at)) return null;
            pack["since"] = new Dictionary<string, object> { { "at", at.ToString("o", CultureInfo.InvariantCulture) }, { "was", was }, { "items", items } };
        }
        return pack;
    }

    // What every page is told about a saved pack: enough for the list, and for the next review to say what got done. The rest is fetched when one is opened
    public static Dictionary<string, object> Short(Dictionary<string, object> pack)
    {
        return new Dictionary<string, object> { { "id", Json.Str(pack, "id") }, { "at", Json.Str(pack, "at") }, { "by", Json.Str(pack, "by") }, { "score", Json.Int(pack, "score") }, { "to", Json.Int(pack, "to") },
            { "plan", Json.List(pack, "plan").Select(p => new Dictionary<string, object> { { "key", Json.Str(p, "key") }, { "part", Json.Str(p, "part") }, { "what", Json.Str(p, "what") } }).ToList() } };
    }

    static int? Percent(Dictionary<string, object> d, string k) { int? n = Json.Int(d, k); return n >= 0 && n <= 100 ? n : null; }
    static string Text(Dictionary<string, object> d, string k) { string s = Regex.Replace(Json.Str(d, k), @"\s+", " ").Trim(); return s.Length > MaxText ? s.Substring(0, MaxText) : s; }
    static bool When(string s, out DateTime at) { return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at); }
    // Null when there are too many, or any one of them is wrong
    static List<Dictionary<string, object>> Rows(Dictionary<string, object> d, string k, Func<Dictionary<string, object>, Dictionary<string, object>> one)
    {
        var sent = Json.List(d, k); if (sent.Count > MaxRows) return null;
        var rows = sent.Select(one).ToList(); return rows.Contains(null) ? null : rows;
    }

    // ------------------------------------------------------------ the document
    static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }   // CAREFUL: everything that came from outside goes through this
    static string Day(string iso) { DateTime at; return When(iso, out at) ? at.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("en-GB")) : ""; }
    // KEEP IN STEP: the bands in TechHealth.cs
    static string Band(int v) { return v >= 75 ? "g" : v >= 50 ? "a" : "r"; }
    static string Word(int v) { return v >= 75 ? "Healthy" : v >= 50 ? "Needs attention" : "Critical"; }

    static string Ring(int v, string label)
    {
        const double round = 2 * Math.PI * 52;
        return "<div class=\"score " + Band(v) + "\"><svg viewBox=\"0 0 120 120\" aria-hidden=\"true\"><circle cx=\"60\" cy=\"60\" r=\"52\"/><circle class=\"on\" cx=\"60\" cy=\"60\" r=\"52\" stroke-dasharray=\"" + round.ToString("0.0", CultureInfo.InvariantCulture)
            + "\" stroke-dashoffset=\"" + (round * (1 - v / 100.0)).ToString("0.0", CultureInfo.InvariantCulture) + "\"/></svg><b>" + v + "</b><span>" + label + "</span><em>" + Word(v) + "</em></div>";
    }

    // The pack on its own, with its own look, so it's the same on screen, on paper and in SAMSync. ORBIT shows it apart from its own page (review-pack.js)
    public static string Inside(string customer, Dictionary<string, object> pack)
    {
        int score = Json.Int(pack, "score") ?? 0, to = Json.Int(pack, "to") ?? 0; string who = E(customer);
        var b = new StringBuilder("<style>" + Look + "</style><article class=\"pack\">");
        b.Append("<header><div class=\"brand\">Softcat<i>Technical health review</i></div><h1>" + who + "</h1><p>" + Day(Json.Str(pack, "at")) + " &middot; Prepared by " + E(Json.Str(pack, "by")) + "</p></header>");

        b.Append("<section><h2>Where " + who + " are now</h2><div class=\"top\">" + Ring(score, "technical health today") + "<div class=\"bars\">");
        foreach (var p in Json.List(pack, "parts")) b.Append("<div><b>" + E(Json.Str(p, "name")) + "</b><small>" + E(Json.Str(p, "note")) + "</small><i class=\"bar\"><i class=\"" + Band(Json.Int(p, "now") ?? 0) + "\" style=\"width:" + (Json.Int(p, "now") ?? 0) + "%\"></i></i></div>");
        b.Append("</div></div></section>");

        var since = Json.Dict(pack, "since");
        if (since != null)
        {
            int was = Json.Int(since, "was") ?? 0; var items = Json.List(since, "items"); int done = items.Count(x => Json.Str(x, "state") == "done");
            b.Append("<section><h2>Since the last review</h2><p class=\"lead\">On " + Day(Json.Str(since, "at")) + " the score was <b>" + was + "</b>. Today it's <b>" + score + "</b>" + (items.Count > 0 ? ", with <b>" + done + " of " + items.Count + "</b> agreed jobs done" : "") + ".</p>");
            if (items.Count > 0) b.Append("<ul class=\"did\">" + string.Concat(items.Select(x => { string s = Json.Str(x, "state"); return "<li class=\"" + E(s) + "\"><span>" + E(Json.Str(x, "what")) + "</span><em>" + (s == "done" ? "Done" : s == "open" ? "Still to do" : "Couldn't check this time") + "</em></li>"; })) + "</ul>");
            b.Append("</section>");
        }

        var plan = Json.List(pack, "plan");
        b.Append("<section><h2>With Softcat's help</h2>");
        if (plan.Count == 0) b.Append("<p class=\"lead\">Nothing needs fixing. We'll keep watching, and tell you the moment something slips.</p>");
        else
        {
            b.Append("<table><thead><tr><th></th><th>What we'll do</th><th>Score after</th></tr></thead><tbody>"); int n = 0;
            foreach (var p in plan) b.Append("<tr><td class=\"n\">" + ++n + "</td><td><b>" + E(Json.Str(p, "what")) + "</b><small>" + E(Json.Str(p, "why")) + "</small></td><td class=\"at " + Band(Json.Int(p, "at") ?? 0) + "\">" + (Json.Int(p, "at") ?? 0) + "</td></tr>");
            b.Append("</tbody></table>");
        }
        b.Append("</section>");

        b.Append("<section class=\"keep\"><h2>Where " + who + " could be</h2><div class=\"top\">" + Ring(to, to > score ? "with all of it done" : "technical health") + "<div class=\"facts\">");
        foreach (var f in Json.List(pack, "facts")) { string now = Json.Str(f, "now"), then = Json.Str(f, "then"); b.Append("<div><span>" + E(Json.Str(f, "label")) + "</span><b>" + (now == then ? "" : "<s>" + E(now) + "</s> &rarr; ") + E(then) + "</b></div>"); }
        b.Append("</div></div></section><footer>Worked out from the latest reading, with every fix we've found put right and devices reporting at the " + (Json.Int(pack, "target") ?? 0) + "% target. It's what's possible, not a guarantee.</footer></article>");
        return b.ToString();
    }

    // Issue #533: the headline points for the customer's Sync activity log. Plain text: Sync shows it as it is. Only what the pack already says
    public static string Points(Dictionary<string, object> pack)
    {
        int score = Json.Int(pack, "score") ?? 0, to = Json.Int(pack, "to") ?? 0;
        var b = new StringBuilder("Technical health " + score + " (" + Word(score) + ")" + (to > score ? ", " + to + " with the plan done" : "") + ". Target " + (Json.Int(pack, "target") ?? 0) + "% of devices reporting.");
        var since = Json.Dict(pack, "since"); var items = since == null ? new List<Dictionary<string, object>>() : Json.List(since, "items");
        if (items.Count > 0) b.Append(" " + items.Count(x => Json.Str(x, "state") == "done") + " of " + items.Count + " agreed jobs done since the last review.");
        var top = Json.List(pack, "plan").Take(3).Select(p => Json.Str(p, "what")).ToList();
        b.Append(top.Count == 0 ? " Nothing needs fixing." : " Top actions: " + string.Join("; ", top) + ".");
        return b.ToString();
    }

    // A whole page, for the copy SAMSync can show. Nothing in it runs, and it loads nothing from anywhere
    public static string Page(string customer, Dictionary<string, object> pack)
    {
        return "<!DOCTYPE html><html lang=\"en-GB\"><head><meta charset=\"utf-8\"><title>" + E(customer) + ": technical health review</title></head><body style=\"margin:0\">" + Inside(customer, pack) + "</body></html>";
    }

    const string Look = "@page{size:A4;margin:12mm}"
        + ".pack{box-sizing:border-box;max-width:820px;margin:0 auto;padding:36px 44px;background:#fff;color:#1d1830;font:14px/1.5 'Segoe UI',Arial,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}.pack *{box-sizing:border-box}"
        + ".pack .g{--c:#1f8f5a}.pack .a{--c:#c97a12}.pack .r{--c:#d23b40}"
        + ".pack header{padding:26px 30px;border-radius:16px;color:#fff;background:linear-gradient(120deg,#5b2a86,#b23a8e 70%,#e2559f)}.pack .brand{font-size:19px;font-weight:800;letter-spacing:-.01em}.pack .brand i{margin-left:12px;padding-left:12px;border-left:1px solid rgba(255,255,255,.45);font-size:13px;font-weight:500;font-style:normal;letter-spacing:0}"
        + ".pack h1{margin:26px 0 2px;font-size:34px;line-height:1.15;overflow-wrap:anywhere}.pack header p{margin:0;opacity:.88}"
        + ".pack section{margin-top:30px}.pack .keep{break-inside:avoid}.pack h2{margin:0 0 14px;font-size:20px;break-after:avoid}.pack .lead{margin:0 0 12px}"
        + ".pack .top{display:grid;grid-template-columns:170px 1fr;gap:34px;align-items:center;break-inside:avoid}"
        + ".pack .score{position:relative;text-align:center}.pack .score svg{display:block;width:150px;margin:0 auto 8px;transform:rotate(-90deg)}.pack .score circle{fill:none;stroke:#ebe8f1;stroke-width:9}.pack .score .on{stroke:var(--c);stroke-linecap:round}"
        + ".pack .score b{position:absolute;top:0;left:0;right:0;line-height:150px;font-size:46px}.pack .score span{display:block;color:#6a637c;font-size:12.5px}.pack .score em{font-style:normal;font-weight:700;color:var(--c)}"
        + ".pack .bars>div{margin-bottom:12px}.pack small{display:block;color:#6a637c;font-size:12.5px}.pack .bar{display:block;height:8px;margin-top:5px;border-radius:9px;background:#ebe8f1}.pack .bar i{display:block;height:8px;border-radius:9px;background:var(--c)}"
        + ".pack table{width:100%;border-collapse:collapse}.pack th{padding:0 0 8px;text-align:left;font-size:12px;color:#6a637c}.pack th:last-child,.pack .at{text-align:right;white-space:nowrap}.pack td{padding:10px 0;border-top:1px solid #e6e2ee;vertical-align:top}.pack tr{break-inside:avoid}.pack .n{width:32px;color:#8a3f9e;font-weight:700}.pack .at{font-size:18px;font-weight:700;color:var(--c)}"
        + ".pack .did{margin:0;padding:0;list-style:none}.pack .did li{display:flex;justify-content:space-between;gap:20px;padding:9px 0;border-top:1px solid #e6e2ee;break-inside:avoid}.pack .did em{flex:none;font-style:normal;font-weight:700;color:#6a637c}.pack .did .done em{color:#1f8f5a}.pack .did .open em{color:#c97a12}"
        + ".pack .facts{display:grid;grid-template-columns:1fr 1fr;gap:12px}.pack .facts>div{padding:14px 16px;border:1px solid #e6e2ee;border-radius:12px}.pack .facts span{display:block;color:#6a637c;font-size:12.5px}.pack .facts b{font-size:22px;color:#1f8f5a}.pack .facts s{color:#8b849b;font-size:15px;font-weight:500;text-decoration:none}"
        + ".pack footer{margin-top:30px;padding-top:14px;border-top:1px solid #e6e2ee;color:#6a637c;font-size:12px}@media print{.pack{max-width:none;padding:0}}";
}
