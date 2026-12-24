using System.Text.RegularExpressions;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// SAMSync has been called Sync since 23 Dec 2026, everywhere people can read it: Sync, ORBIT, the admin console, emails and
/// messages. Code names, web addresses, headers and saved values keep the old name, so nothing that uses them breaks. This reads
/// the code of all three apps and fails if the old name is in words again.
/// </summary>
public class CalledSyncTests
{
    private static readonly string[] Apps = ["frontend", "admin-frontend", "backend", "orbit/web", "orbit/src"];
    private static readonly string[] Kinds = [".cs", ".ts", ".tsx", ".js", ".html"];
    private static readonly Regex Skipped = new(@"[\\/](node_modules|bin|obj|dist)[\\/]|Tests[\\/]|\.test\.");

    // The old name doing a job, or being explained: signed headers, who we say we are to a website, the tag ServiceNow sends back,
    // the value saved on a case, the address of the repository, the one line each What's New has about the new name, and the line that puts
    // the new name in old database scripts' descriptions (db-scripts-plugin.ts)
    private static readonly Regex Allowed = new(
        @"X-SAMSync-(Signature|Timestamp)|SAMSync-ReleaseNotesSync|SAMSyncOrbit|const string SamSync = ""SAMSync""|SAMSync: 'Sync'|Owxn-R6/SAMSync-2\.0|'SAMSync is now called Sync'|text\.replace\(/\\bSAMSync");

    [Fact]
    public void People_never_read_the_old_name()
    {
        var root = Root();
        var read = 0;
        var found = new List<string>();
        foreach (var file in Apps.SelectMany(a => Directory.EnumerateFiles(Path.Combine(root, a), "*", SearchOption.AllDirectories))
                     .Where(f => Kinds.Contains(Path.GetExtension(f)) && !Skipped.IsMatch(Path.GetRelativePath(root, f))))
        {
            read++;
            var lines = Allowed.Replace(WithoutComments(File.ReadAllText(file)), "").Split('\n');
            found.AddRange(lines.Select((line, i) => (line, i)).Where(x => x.line.Contains("SAMSync"))
                .Select(x => $"{Path.GetRelativePath(root, file)}:{x.i + 1} {x.line.Trim()}"));
        }

        Assert.True(read > 300, $"Only {read} files were read, so this isn't looking in the right place.");
        Assert.True(found.Count == 0, "Write Sync, not SAMSync, in words people read:\n" + string.Join('\n', found));
    }

    [Theory]
    [InlineData("title=\"Open SAMSync\"", true)]
    [InlineData("<p>Saved in SAMSync</p>", true)]
    [InlineData("accept=\"image/*\" title=\"SAMSync\" /* note */", true)]
    [InlineData("var url = \"https://example.com\"; var words = \"SAMSync\";", true)]
    [InlineData("Save(); // SAMSync reads this", false)]
    [InlineData("/* SAMSync\n   reads this */ Save();", false)]
    [InlineData("<!-- SAMSync --><b>Sync</b>", false)]
    public void It_can_tell_words_from_notes(string code, bool words) =>
        Assert.Equal(words, WithoutComments(code).Contains("SAMSync"));

    /// <summary>The code with its comments taken out and its line numbers kept.</summary>
    private static string WithoutComments(string code)
    {
        code = Regex.Replace(code, @"(?<![\w*])/\*[\s\S]*?\*/|<!--[\s\S]*?-->", m => new string('\n', m.Value.Count(c => c == '\n')));
        return Regex.Replace(code, @"(^|\s)//.*$", "$1", RegexOptions.Multiline);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("SamSync.sln wasn't found above the tests.");
    }
}
