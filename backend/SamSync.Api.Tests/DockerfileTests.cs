using System.Text.RegularExpressions;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Some of Sync's projects use files from ORBIT, and each Dockerfile copies those in by name. A file added to the project but not
/// to the Dockerfile builds on a PC and then fails as an image, so this checks every one is there.
/// </summary>
public class DockerfileTests
{
    [Fact]
    public void Every_ORBIT_file_a_project_uses_is_copied_into_its_image()
    {
        var root = Root();
        var read = 0;
        var missing = new List<string>();
        foreach (var dockerfile in Directory.EnumerateDirectories(Path.Combine(root, "backend")).Select(d => Path.Combine(d, "Dockerfile")).Where(File.Exists))
        {
            var text = File.ReadAllText(dockerfile);
            foreach (Match project in Regex.Matches(text, @"^COPY (?:backend/)?(\S+\.csproj) ", RegexOptions.Multiline))
            {
                var code = File.ReadAllText(Path.Combine(root, "backend", project.Groups[1].Value));
                foreach (Match used in Regex.Matches(code, @"Include=""\.\.[\\/]\.\.[\\/](orbit[^""]+)"""))
                {
                    read++;
                    var file = used.Groups[1].Value.Replace('\\', '/');
                    if (!Regex.IsMatch(text, $@"^COPY .*(?<=\s){Regex.Escape(file)}\s", RegexOptions.Multiline))
                        missing.Add($"{Path.GetRelativePath(root, dockerfile)} doesn't copy {file}, which {project.Groups[1].Value} uses");
                }
            }
        }

        Assert.True(read >= 9, $"Only {read} files were found, so this isn't looking in the right place.");
        Assert.True(missing.Count == 0, string.Join('\n', missing));
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("SamSync.sln wasn't found above the tests.");
    }
}