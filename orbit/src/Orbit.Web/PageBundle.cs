// ORBIT's pages as one script and one stylesheet, for Azure. Without it a browser asks for 70-odd files and checks every one again on each visit,
// which is why switching from SAMSync to ORBIT felt slow. SAMSync's pages are built the same way.
// Made once when ORBIT starts, from northstar/index.html and in its order, so index.html stays the one list of files.
// Both names carry a fingerprint of what's inside (orbit-<12 letters>.js), so an update gets new names: a browser can keep them for a year and still never
// mix old and new, because only index.html is checked every time. The desktop app and the developers' server read the separate files, so edits show at once.
// CAREFUL: the files must work joined together. That's already true of the scripts (they share one page), and the stylesheets have no url() of their own files
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

public sealed class PageBundle
{
    public string Html { get; private set; }
    public string Script { get; private set; }
    public string Style { get; private set; }
    public string ScriptName { get; private set; }
    public string StyleName { get; private set; }
    public string Tag { get; private set; }   // index.html's ETag, so a browser that has it gets a quick "not changed"

    // Only plain local files: nothing with a colon, so never another website's
    static readonly Regex Sheets = new Regex("<link rel=\"stylesheet\" href=\"([^\":?#]+\\.css)\">\\r?\\n?");
    static readonly Regex Scripts = new Regex("<script src=\"([^\":?#]+\\.js)\"></script>\\r?\\n?");

    // northstar: the folder with index.html. signIn: samsync or microsoft, told to the page so it can check whether they're
    // signed in straight away, rather than asking which sign-in ORBIT uses first
    public static PageBundle Make(string northstar, string signIn)
    {
        string root = Path.GetFullPath(northstar) + Path.DirectorySeparatorChar, page = File.ReadAllText(Path.Combine(root, "index.html"), Encoding.UTF8);
        Func<string, string> read = name =>
        {
            string file = Path.GetFullPath(Path.Combine(root, name));
            if (!file.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("index.html names a file outside northstar: " + name);
            return File.ReadAllText(file, Encoding.UTF8);
        };
        var css = new StringBuilder(); var js = new StringBuilder();
        var sheets = Sheets.Matches(page); var scripts = Scripts.Matches(page);
        if (sheets.Count == 0 || scripts.Count == 0) throw new InvalidDataException("index.html lists no stylesheets or no scripts");
        foreach (Match m in sheets) css.Append("/* ").Append(m.Groups[1].Value).Append(" */\n").Append(read(m.Groups[1].Value)).Append('\n');
        // Each file starts on a new line after a ; so one that ends without one can't run into the next
        foreach (Match m in scripts) js.Append("// ").Append(m.Groups[1].Value).Append('\n').Append(read(m.Groups[1].Value)).Append("\n;\n");

        var b = new PageBundle { Script = js.ToString(), Style = css.ToString() };
        string print = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(b.Script + "\0" + b.Style))).Substring(0, 12).ToLowerInvariant();
        b.ScriptName = "orbit-" + print + ".js"; b.StyleName = "orbit-" + print + ".css";
        // The first of each becomes the bundle, the rest go
        int n = 0; page = Sheets.Replace(page, m => n++ == 0 ? "<link rel=\"stylesheet\" href=\"" + b.StyleName + "\">\n" : "");
        n = 0; page = Scripts.Replace(page, m => n++ == 0 ? "<script src=\"" + b.ScriptName + "\"></script>\n" : "");
        string mode = signIn == "samsync" || signIn == "microsoft" ? signIn : "";
        if (mode != "") page = page.Replace("</head>", "<meta name=\"orbit-signin\" content=\"" + mode + "\">\n</head>");
        b.Html = page; b.Tag = "\"" + print + "-" + mode + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(page))).Substring(0, 8).ToLowerInvariant() + "\"";
        return b;
    }
}
