using Xunit;
using System.Text.RegularExpressions;
using SamSyncOrbit.SharedData.Auth;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #350: every scope SAMSync.Api checks must be grantable from the Admin console, which saves through the same
/// catalog. Scans the source so a new policy or inline HasClaim check with an ungrantable scope fails here.
/// </summary>
public sealed class ApiPermissionCatalogDriftTests
{
    [Fact]
    public void Every_scope_the_api_checks_can_be_granted_from_the_catalog()
    {
        var grantable = UnifiedApiPermissionCatalog.ExpandScopes(
            UnifiedApiPermissionCatalog.NormalizePermissions(
                UnifiedApiPermissionCatalog.Resources.ToDictionary(r => r.Key, _ => UnifiedApiPermissionCatalog.LevelAdmin)))
            .ToHashSet();

        var apiDir = Path.Combine(RepositoryRoot(), "backend", "SamSync.Api");
        var scopeLiteral = new Regex("\"([a-z_]+:[a-z_]+)\"");
        var checkedScopes = Directory.EnumerateFiles(apiDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(File.ReadLines)
            .Where(line => line.Contains("RequireRoleOrScope(options") || line.Contains("ScopeClaim,"))
            .SelectMany(line => scopeLiteral.Matches(line).Select(m => m.Groups[1].Value))
            .ToHashSet();

        // Guards the scan itself: these come from a policy and from an inline controller check.
        Assert.Contains("releases:write", checkedScopes);
        Assert.Contains("consultancy:finance", checkedScopes);
        Assert.Empty(checkedScopes.Except(grantable).Order());
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
