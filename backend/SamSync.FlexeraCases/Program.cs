using SamSync.FlexeraCases;
using SamSyncOrbit.Connectors.Adapters;

// Flexera jobs, run as Azure Container Apps Jobs from one image:
//   (no argument)    the case job, every 30 minutes: signs in to the Flexera Community with a headless browser,
//                    reads the case list's own JSON and sends the cases to the automation engine.
//   release-notes    the release notes job, once a day: reads docs.flexera.com's public release notes (no sign-in).
// Exit codes: 0 saved, 1 the run failed (and the engine was told, so the Connections tab shows it), 2 misconfigured.

if (args.Length > 0 && args[0] == "install-browsers")
{
    // Used by the Dockerfile so the browser matches this Playwright version exactly.
    return Microsoft.Playwright.Program.Main(["install", "--with-deps", "chromium"]);
}

if (args.Length > 0 && args[0] == "release-notes")
{
    return await ReleaseNotesJob.RunAsync(Environment.GetEnvironmentVariable);
}

var (signIn, signInError) = await AdminSignIn.FromEnvironmentAsync(CancellationToken.None);
if (signInError is not null)
{
    Console.Error.WriteLine(signInError);
    return 2;
}

var (settings, configError) = JobSettings.FromEnvironment(Environment.GetEnvironmentVariable, signIn);
if (signIn is null && settings is not null)
{
    Log("warning", "FLEXERA_COMMUNITY_USERNAME and FLEXERA_COMMUNITY_PASSWORD are deprecated: add the sign-in to the Support cases connection in the Admin console.", 0, 0);
}
if (settings is null)
{
    Console.Error.WriteLine(configError);
    return 2;
}

using var cts = new CancellationTokenSource(settings.Timeout);
using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
var engine = new EngineClient(http, settings);

CollectResult collected;
try
{
    collected = await new CaseCollector(settings).CollectAsync(cts.Token);
}
catch (OperationCanceledException)
{
    collected = new CollectResult(false, $"The run took longer than {settings.Timeout.TotalMinutes:0} minutes.", []);
}

var (cases, sawCaseData) = collected.Succeeded ? FlexeraCaseExtractor.Extract(collected.AuraBodies) : ([], false);
var succeeded = collected.Succeeded && sawCaseData;
var message = !collected.Succeeded
    ? collected.Message
    : sawCaseData
        ? $"Read {cases.Count} Flexera case(s)."
        : "Signed in, but the case list sent no case data. The page may have changed; run with FLEXERA_DEBUG_DIR set to see it.";

Log(succeeded ? "info" : "error", settings.Scrub(message), cases.Count, collected.AuraBodies.Count);

try
{
    using var sendCts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
    var (ok, detail) = await engine.SendAsync(settings, succeeded, message, cases, sendCts.Token);
    if (!ok)
    {
        Log("error", $"The automation engine refused the result: {settings.Scrub(detail)}", cases.Count, collected.AuraBodies.Count);
        return 1;
    }
}
catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
{
    Log("error", $"Couldn't reach the automation engine: {ex.GetType().Name}", cases.Count, collected.AuraBodies.Count);
    return 1;
}

return succeeded ? 0 : 1;

static void Log(string level, string message, int caseCount, int responseCount)
    => Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
    {
        level,
        job = "flexera-cases",
        message,
        caseCount,
        responseCount,
        at = DateTimeOffset.UtcNow,
    }));
