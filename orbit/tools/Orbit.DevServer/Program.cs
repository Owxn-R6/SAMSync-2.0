// For developers: shows ORBIT's pages in an ordinary browser, with the real accounts and saving service on a throwaway data folder.
// Add an email address at the end to see the Azure version, as if Microsoft had signed that person in. The first one becomes the admin.
// Add a role and a team as well to see it next to SAMSync, as if the admin console had given them those: kim@x.example Admin "SAM Technical"
// Only this PC can reach it. Never point it at ORBIT's real data folder.
// Set ORBIT_SAMSYNC to a JSON file as well to have SAMSync's customers and Team Day's year (FileFeed below), with nothing made up. Calls booked and written up are kept until it stops (PracticeCalls.cs). Keep that file outside the repository.
//   dotnet run --project tools/Orbit.DevServer -- <web folder> <throwaway data folder> [port] [email] [role] [team]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

// SAMSync's side, as SamSyncCustomers.cs gives it in Azure, from a file: { latest: what the pages get, year: { cases, projects, withProjects, undated } }. What each one is: SamSyncFeed.cs
class FileFeed : ISamSyncFeed
{
    public Dictionary<string, object> Latest { get; }
    public Dictionary<string, object> Year { get; }
    public FileFeed(string file)
    {
        var all = (Dictionary<string, object>)Json.Read(File.ReadAllText(file)); var year = Json.Dict(all, "year");
        Func<string, List<object[]>> rows = k => year.TryGetValue(k, out var l) && l is System.Collections.IEnumerable many ? many.Cast<System.Collections.IEnumerable>().Select(x => x.Cast<object>().ToArray()).ToList() : null;
        Latest = Json.Dict(all, "latest"); Latest["v"] = 1;
        Year = new Dictionary<string, object> { { "cases", rows("cases") }, { "projects", rows("projects") }, { "orbit", null }, { "withProjects", Json.Int(year, "withProjects") ?? -1 }, { "undated", Json.Int(year, "undated") ?? 0 } };
    }
    public void Read() { }
}

static class Program
{
    static PageBundle pages; static FileFeed feed; static int ahead;
    static void Main(string[] args)
    {
        // The same service as the real app, so accounts and rules behave exactly the same. Only the window is missing
        string web = Path.GetFullPath(args[0]), data = Path.GetFullPath(args[1]), engineFolder = Path.Combine(AppContext.BaseDirectory, "engine");
        int port = args.Length > 2 ? int.Parse(args[2]) : 8795;
        string email = args.Length > 3 ? args[3] : null;
        string samsync = Environment.GetEnvironmentVariable("ORBIT_SAMSYNC"); if (!string.IsNullOrEmpty(samsync)) feed = new FileFeed(samsync);
        var store = new OrbitStore(data, email == null ? null : args.Length > 4 ? "samsync" : "microsoft", email) { AdminSite = "https://admin.example/", SamSyncSite = "http://localhost:5173/", SamSync = feed, Calls = feed == null ? null : new PracticeCalls(feed.Latest), Cases = feed != null ? null : MadeUpServiceNow.Practice(engineFolder) };   // SAMSync's own test server, for the switcher on the logo
        var visitor = email == null ? null : new Visitor { Id = "dev-" + email, Email = email, Name = email.Split('@')[0], Role = args.Length > 4 ? args[4] : null, Team = args.Length > 5 ? args[5] : null };
        // ORBIT_BUNDLE=1 serves the pages bundled, the way Azure does (PageBundle.cs). Off by default, so edits show without restarting
        if (Environment.GetEnvironmentVariable("ORBIT_BUNDLE") == "1") pages = PageBundle.Make(Path.Combine(web, "northstar"), email == null ? "" : args.Length > 4 ? "samsync" : "microsoft");
        var server = new HttpListener(); server.Prefixes.Add("http://localhost:" + port + "/"); server.Start();
        Console.WriteLine("ORBIT's pages: http://localhost:" + port + "/northstar/index.html");
        while (true)
        {
            var c = server.GetContext(); System.Threading.Tasks.Task.Run(() => Answer(c, web, store, visitor));
        }
    }

    static void Answer(HttpListenerContext c, string web, OrbitStore store, Visitor visitor)
    {
        try
        {
            string path = c.Request.Url.AbsolutePath; byte[] body;
            if (path == "/api" && c.Request.HttpMethod == "POST")
            {
                string ask; using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) ask = r.ReadToEnd();
                var q = Json.Read(ask) as System.Collections.Generic.Dictionary<string, object>;
                // There's no SAMSync here, so changing your password from the menu only checks the rules (PasswordRules.cs, the same file Azure uses) and saves nothing
                if (Json.Str(q, "op") == "samsync.password")
                {
                    string problem = string.IsNullOrEmpty(Json.Str(q, "old")) ? "Your current password isn't right." : PasswordRules.Problem(Json.Str(q, "pass"), visitor?.Name, visitor?.Email);
                    body = Encoding.UTF8.GetBytes(problem == null ? "{\"ok\":true}" : Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "ok", false }, { "code", "pass" }, { "error", problem } }));
                }
                else body = Encoding.UTF8.GetBytes(store.Handle(ask, visitor));
                c.Response.ContentType = "application/json";
            }
            // Moves the practice ServiceNow on by three days, so its cases close, then looks at them. /follow only looks
            else if (path == "/later" || path == "/follow") { if (path == "/later") { ahead += 3; store.Cases.Clock = () => DateTime.UtcNow.AddDays(ahead); } body = Encoding.UTF8.GetBytes(store.FollowCases(DateTime.UtcNow).ToString()); }
            else if (pages != null && (path == "/northstar/index.html" || path == "/northstar/" + pages.ScriptName || path == "/northstar/" + pages.StyleName))
            {
                bool html = path.EndsWith(".html"), script = path.EndsWith(".js");
                body = Encoding.UTF8.GetBytes(html ? pages.Html : script ? pages.Script : pages.Style);
                c.Response.ContentType = html ? "text/html; charset=utf-8" : script ? "text/javascript; charset=utf-8" : "text/css; charset=utf-8";
                c.Response.Headers["Cache-Control"] = html ? "no-cache" : "public, max-age=31536000, immutable";
            }
            else
            {
                string file = Path.GetFullPath(Path.Combine(web, Uri.UnescapeDataString(path).TrimStart('/')));
                if (!file.StartsWith(web + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) { c.Response.StatusCode = 404; return; }
                c.Response.Headers["Cache-Control"] = "no-store";   // always the latest edit
                body = File.ReadAllBytes(file); string kind = Path.GetExtension(file);
                if (feed != null && path == "/northstar/index.html") body = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body).Replace("</head>", "<meta name=\"orbit-signin\" content=\"samsync\">\n</head>"));   // the same line PageBundle.cs adds
                c.Response.ContentType = kind == ".html" ? "text/html; charset=utf-8" : kind == ".js" ? "text/javascript; charset=utf-8" : kind == ".css" ? "text/css; charset=utf-8" : kind == ".json" ? "application/json" : kind == ".svg" ? "image/svg+xml" : kind == ".mp4" ? "video/mp4" : "image/png";
                // Skipping about in the trailer asks for one part of it
                var part = System.Text.RegularExpressions.Regex.Match(kind == ".mp4" ? c.Request.Headers["Range"] ?? "" : "", "^bytes=([0-9]{1,10})-([0-9]{0,10})$");
                if (part.Success && long.Parse(part.Groups[1].Value) < body.Length)
                {
                    long from = long.Parse(part.Groups[1].Value), to = part.Groups[2].Value == "" ? body.Length - 1 : Math.Min(long.Parse(part.Groups[2].Value), body.Length - 1);
                    c.Response.StatusCode = 206; c.Response.Headers["Content-Range"] = "bytes " + from + "-" + to + "/" + body.Length; body = body.AsSpan((int)from, (int)(to - from + 1)).ToArray();
                }
            }
            c.Response.OutputStream.Write(body, 0, body.Length);
        }
        catch (Exception e) { Console.WriteLine(e.Message); try { c.Response.StatusCode = 500; } catch (Exception) { } }
        finally { try { c.Response.Close(); } catch (Exception) { } }
    }
}
