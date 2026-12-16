using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

/// <summary>The <c>release-notes</c> run: read docs.flexera.com, send the pages to the engine in batches, then report how it went.</summary>
public static class ReleaseNotesJob
{
    public const string TriggeredBy = "FlexeraReleaseNotesJob";

    public static async Task<int> RunAsync(Func<string, string?> env, string? executablePath = null)
    {
        var (settings, error) = ReleaseNotesSettings.FromEnvironment(env);
        if (settings is null)
        {
            Console.Error.WriteLine(error);
            return 2;
        }

        using var cts = new CancellationTokenSource(settings.Timeout);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        var engine = new EngineClient(http, settings.EngineUrl, settings.InternalKey);
        var sent = 0;
        string? sendError = null;

        async Task SendBatch(ReleaseNotesBatch batch)
        {
            if (sendError is not null) return;
            var (ok, detail) = await engine.PostAsync(Request(settings, true, $"Saving release notes pages {sent + 1}-{sent + batch.Records.Count}.", batch.Records), cts.Token);
            if (ok) sent += batch.Records.Count;
            else sendError = detail;
        }

        ReleaseNotesResult result;
        try
        {
            result = await new ReleaseNotesCollector(settings, executablePath).CollectAsync(SendBatch, cts.Token);
        }
        catch (OperationCanceledException)
        {
            result = new ReleaseNotesResult(false, false, $"The run took longer than {settings.Timeout.TotalMinutes:0} minutes.", 0, sent);
        }
        catch (HttpRequestException ex)
        {
            result = new ReleaseNotesResult(false, false, $"Couldn't reach the automation engine: {ex.GetType().Name}", 0, sent);
        }

        if (sendError is not null)
        {
            Log("error", $"The automation engine refused the pages: {sendError}", result, sent);
            return 1;
        }

        Log(result.Succeeded ? "info" : "error", result.Message, result, sent);

        // The last call records how the run went on the dataset (the Connections tab shows it). Pages already saved stay saved.
        try
        {
            using var finalCts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var (ok, detail) = await engine.PostAsync(Request(settings, result.Succeeded, result.Message, []), finalCts.Token);
            if (!ok)
            {
                Log("error", $"The automation engine refused the result: {detail}", result, sent);
                return 1;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Log("error", $"Couldn't reach the automation engine: {ex.GetType().Name}", result, sent);
            return 1;
        }

        return result.Succeeded ? 0 : 1;
    }

    internal static object Request(ReleaseNotesSettings settings, bool succeeded, string message, IReadOnlyList<PushedRecord> records)
        => EngineClient.BuildRequest(
            FlexeraDocsConnectorAdapter.Platform,
            FlexeraDatasets.ReleaseNotes,
            settings.ConnectionId,
            succeeded,
            message,
            TriggeredBy,
            records);

    private static void Log(string level, string message, ReleaseNotesResult result, int saved)
        => Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
        {
            level,
            job = "flexera-release-notes",
            message,
            blocked = result.Blocked,
            pagesListed = result.PagesListed,
            pagesRead = result.PagesRead,
            pagesSaved = saved,
            at = DateTimeOffset.UtcNow,
        }));
}
