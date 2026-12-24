global using SamSync.TestSupport;

namespace SamSync.TestSupport;

/// <summary>
/// What some tests need from outside and can't make themselves. Linked into each test project that needs it. A missing one
/// fails the test with how to provide it, so a test never passes without having checked anything. CI sets them all.
/// </summary>
internal static class TestEnvironment
{
    private const string Fix = "Run ./scripts/test-env.ps1 from the repository root to start one and set it (see docs/testing.md).";

    /// <summary>A throwaway PostgreSQL 16 server with citext and pgcrypto. Tests make and drop their own databases on it.</summary>
    public static string Postgres => Required("SAMSYNC_TEST_PG", "a throwaway PostgreSQL 16 server's connection string, e.g. Host=localhost;Port=5433;Username=postgres");

    /// <summary>A Chrome or Edge executable for the tests that drive the real browser code against a fake site.</summary>
    public static string Chromium =>
        Required("FLEXERA_TEST_CHROMIUM", "the path to a Chrome or Edge executable") is var path && File.Exists(path)
            ? path
            : throw new InvalidOperationException($"FLEXERA_TEST_CHROMIUM names {path}, which doesn't exist. {Fix}");

    private static string Required(string name, string what) =>
        Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"{name} is not set. This test needs {what}. {Fix}");
}
