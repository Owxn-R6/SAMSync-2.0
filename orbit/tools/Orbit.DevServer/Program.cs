// For developers: shows ORBIT's pages in an ordinary browser, with the real accounts and saving service on a throwaway data folder.
// Add an email address at the end to see the Azure version, as if Microsoft had signed that person in. The first one becomes the admin.
// Add a role and a team as well to see it next to SAMSync, as if the admin console had given them those: rob@x.example Admin "SAM Technical"
// Only this PC can reach it. Never point it at ORBIT's real data folder.
//   dotnet run --project tools/Orbit.DevServer -- <web folder> <throwaway data folder> [port] [email] [role] [team]
using System;
using System.IO;
using System.Net;
using System.Text;

static class Program
{
    static void Main(string[] args)
    {
        // The same service as the real app, so accounts and rules behave exactly the same. Only the window is missing
        string web = Path.GetFullPath(args[0]), data = Path.GetFullPath(args[1]), engineFolder = Path.Combine(AppContext.BaseDirectory, "engine");
        int port = args.Length > 2 ? int.Parse(args[2]) : 8795;
        string email = args.Length > 3 ? args[3] : null;
        var engine = new OrbitEngine(engineFolder, Path.Combine(web, "data", "tech-health.json"));
        var store = new OrbitStore(data, engine.Run, Path.Combine(engineFolder, "customers.demo.json"), new WindowsKeyLocker(), email == null ? null : args.Length > 4 ? "samsync" : "microsoft", email) { AdminSite = "https://admin.example/" };
        var visitor = email == null ? null : new Visitor { Id = "dev-" + email, Email = email, Name = email.Split('@')[0], Role = args.Length > 4 ? args[4] : null, Team = args.Length > 5 ? args[5] : null };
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
                using (var r = new StreamReader(c.Request.InputStream, Encoding.UTF8)) body = Encoding.UTF8.GetBytes(store.Handle(r.ReadToEnd(), visitor));
                c.Response.ContentType = "application/json";
            }
            // Runs the daily reading now, without waiting for 7am
            else if (path == "/morning") body = Encoding.UTF8.GetBytes(store.MorningRead(DateTime.UtcNow).ToString());   // what the app's timer does
            else
            {
                string file = Path.GetFullPath(Path.Combine(web, Uri.UnescapeDataString(path).TrimStart('/')));
                if (!file.StartsWith(web + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) { c.Response.StatusCode = 404; return; }
                c.Response.Headers["Cache-Control"] = "no-store";   // always the latest edit
                body = File.ReadAllBytes(file); string kind = Path.GetExtension(file);
                c.Response.ContentType = kind == ".html" ? "text/html; charset=utf-8" : kind == ".js" ? "text/javascript; charset=utf-8" : kind == ".css" ? "text/css; charset=utf-8" : kind == ".json" ? "application/json" : kind == ".svg" ? "image/svg+xml" : "image/png";
            }
            c.Response.OutputStream.Write(body, 0, body.Length);
        }
        catch (Exception e) { Console.WriteLine(e.Message); try { c.Response.StatusCode = 500; } catch (Exception) { } }
        finally { try { c.Response.Close(); } catch (Exception) { } }
    }
}
