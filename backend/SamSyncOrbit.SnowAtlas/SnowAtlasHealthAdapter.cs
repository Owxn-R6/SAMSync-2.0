#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.SnowAtlasHealth;

/// <summary>Settings for the Snow Atlas connector. Bound from configuration in <see cref="SnowAtlasHealthServiceCollectionExtensions"/>.</summary>
public sealed class SnowAtlasHealthOptions
{
    /// <summary>
    /// Real Snow Atlas tenants are refused until this is switched on (SNOW_ATLAS_REAL_TENANTS=true on the automation engine).
    /// It mirrors ORBIT's RealConnections switch in OrbitStore.cs, which stays off until Softcat's security sign-off.
    /// The made-up Snow Atlas ("demo" region) always works.
    /// </summary>
    public bool AllowRealTenants { get; set; }

    /// <summary>
    /// Issue #435: read the customer's Snow Atlas platform licences from real tenants (SNOW_ATLAS_LICENCES_ENABLED=true).
    /// Off by default: Flexera documents no API for them yet, so the address in SnowAtlas.LicencesPath is a placeholder
    /// that must never be called on a real tenant until the owner has the real one. The made-up Snow Atlas always reads them.
    /// </summary>
    public bool ReadLicences { get; set; }

    /// <summary>Folder holding scenarios.json (the made-up Snow Atlas). Defaults to snow-atlas/ next to the app.</summary>
    public string DataFolder { get; set; } = Path.Combine(AppContext.BaseDirectory, "snow-atlas");

    /// <summary>A pause after each call to a real Snow Atlas, because it rate-limits. ORBIT uses 500 ms.</summary>
    public int SpacingMs { get; set; } = 500;

    /// <summary>How long one test or reading may take in all. ORBIT uses 3 minutes.</summary>
    public TimeSpan Limit { get; set; } = TimeSpan.FromMinutes(3);
}

/// <summary>
/// Snow Atlas for the connector platform, using ORBIT's own reader (orbit/src/Orbit.Core/SnowAtlas.cs).
/// Test: signs in, then checks each read permission in turn, and says which step failed and why.
/// Poll (dataset technical_health): one reading of everything the technical health score needs, as one record.
/// Read-only: it never writes to Snow Atlas.
/// </summary>
public sealed class SnowAtlasHealthAdapter : IConnectorAdapter
{
    // Flexera's public list of the newest Extender release. Nothing about a customer is sent to it. KEEP IN STEP: FlexeraExtenderList in OrbitEngine.cs
    public const string FlexeraExtenderList = "https://sasnowproducts.blob.core.windows.net/extender/Extender_version.json";

    private readonly OutboundUrlValidator _urlValidator;
    private readonly SnowAtlasHealthOptions _options;
    private readonly Lazy<MadeUpAtlas?> _madeUp;
    private readonly Func<Uri, Uri, CancellationToken, Task<HttpMessageHandler>>? _handlerOverride;

    public SnowAtlasHealthAdapter(OutboundUrlValidator urlValidator, SnowAtlasHealthOptions options)
        : this(urlValidator, options, handlerOverride: null)
    {
    }

    /// <summary>Issue #561: the "demo" region answers from this made-up Snow Atlas instead of scenarios.json (Sync's demo feed).</summary>
    public SnowAtlasHealthAdapter(OutboundUrlValidator urlValidator, SnowAtlasHealthOptions options, MadeUpAtlas madeUp)
        : this(urlValidator, options, handlerOverride: null)
    {
        _madeUp = new Lazy<MadeUpAtlas?>(madeUp);
    }

    /// <summary>For tests: handlerOverride replaces the network for real regions (after the URL checks still run).</summary>
    public SnowAtlasHealthAdapter(
        OutboundUrlValidator urlValidator,
        SnowAtlasHealthOptions options,
        Func<Uri, Uri, CancellationToken, Task<HttpMessageHandler>>? handlerOverride)
    {
        _urlValidator = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _handlerOverride = handlerOverride;
        _madeUp = new Lazy<MadeUpAtlas?>(() =>
        {
            var file = Path.Combine(_options.DataFolder, "scenarios.json");
            return File.Exists(file) ? new MadeUpAtlas(file) : null;
        });
    }

    public string PlatformType => "SnowAtlas";

    public async Task<ConnectorTestResult> TestConnectionAsync(ConnectorConnectionContext ctx, CancellationToken ct = default)
    {
        var watch = Stopwatch.StartNew();
        using var opened = await OpenAsync(ctx, ct);
        if (opened.Refusal is not null)
        {
            return new ConnectorTestResult(false, null, (int)watch.ElapsedMilliseconds, opened.Refusal, opened.BlockedBySsrf);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_options.Limit);
        using var atlas = opened.Create!(limit.Token);
        List<ConnectorTestStep> mapped;
        Dictionary<string, object>? snapshot;
        var days = SnowAtlasConnectionSettings.Read(ctx.MetadataJson).ReportingDays;
        try
        {
            (mapped, snapshot) = await Task.Run(() =>
            {
                var tested = atlas.Test().Select(ToStep).ToList();
                // Once it connects, one full read (the same one the dataset stores) so the admin can see real data come back.
                // Nothing from it is saved
                if (tested.Any(s => s.Required && s.State != "ok")) return (tested, (Dictionary<string, object>?)null);
                return (tested, atlas.Snapshot(ctx.TenantOrSiteKey!, ctx.TenantOrSiteKey!, days));
            }, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ConnectorTestResult(false, null, (int)watch.ElapsedMilliseconds, "Snow Atlas took too long to answer. Try again.");
        }

        return new ConnectorTestResult(
            Succeeded: mapped.All(s => !s.Required || s.State == "ok"),
            HttpStatusCode: null,
            LatencyMs: (int)watch.ElapsedMilliseconds,
            Message: Summarise(mapped),
            Steps: mapped,
            Preview: snapshot is null ? null : Preview(snapshot, days));
    }

    /// <summary>An Extender's RAG state (TechHealth.ExtenderState) in words, so it never relies on colour alone.
    /// KEEP IN STEP: extenderHealth in frontend/src/components/snowAtlas.ts and TH_HOST in ORBIT's technical-health.js.</summary>
    public static string HealthWords(string? state) => state switch
    {
        "green" => "Green: running",
        "amber" => "Amber: running with errors",
        "red" => "Red: not running",
        _ => "Unknown",
    };

    /// <summary>What the read found, in a few figures and short lists. Counts, Extender and connector names, and agent versions only.</summary>
    internal static ConnectorTestPreview Preview(Dictionary<string, object> snapshot, int days)
    {
        static string Number(int? n) => n is int v ? v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "not read";
        static string When(string? iso) => DateTimeOffset.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var d)
            ? d.UtcDateTime.ToString("d MMM yyyy HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture)
            : "unknown";
        const int MaxRows = 10;

        var seen = Json.Dict(snapshot, "seen");
        var figures = new List<ConnectorPreviewFigure>
        {
            new("Active devices", Number(Json.Int(snapshot, "total"))),
            new($"Scanned in the last {days} days", Number(Json.Int(seen, days.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
            new("Scanned in the last 30 days", Number(Json.Int(seen, "30"))),
            new("Not seen for 90+ days", Number(Json.Int(snapshot, "old90"))),
            new("Newest scan", When(Json.Str(snapshot, "newestScan"))),
            new("Agent versions read from", Number(Json.Int(snapshot, "agentsChecked")) + " devices"),
            new("Newest Extender release", Json.Str(snapshot, "latestExtender") is { Length: > 0 } r ? r : "unknown"),
        };

        var tables = new List<ConnectorPreviewTable>();
        var extenders = Json.List(snapshot, "extenders");
        tables.Add(new("Extenders", ["Name", "Health", "Status", "Release", "Last heartbeat"], extenders.Take(MaxRows).Select(x => (IReadOnlyList<string>)
            [Json.Str(x, "name"), HealthWords(Json.Str(x, "state")), Json.Bool(x, "disabled") ? "Switched off" : (Json.Str(x, "status") is { Length: > 0 } st ? st : "Not reporting"), Json.Str(x, "release"), When(Json.Str(x, "lastHeartbeat"))]).ToList()));
        var connectors = Json.List(snapshot, "connectors");
        tables.Add(new("Connectors", ["Name", "Kind", "Sync", "Last sync"], connectors.Take(MaxRows).Select(x => (IReadOnlyList<string>)
            [Json.Str(x, "name"), Json.Str(x, "kind"), Json.Str(x, "sync"), When(Json.Str(x, "lastSync"))]).ToList()));
        var agents = Json.Dict(snapshot, "agents") ?? new Dictionary<string, object>();
        tables.Add(new("Agent versions", ["Version", "Devices"], agents
            .Select(a => (Version: a.Key, Devices: Convert.ToInt32(a.Value, System.Globalization.CultureInfo.InvariantCulture)))
            .OrderByDescending(a => a.Devices).Take(MaxRows)
            .Select(a => (IReadOnlyList<string>)[a.Version, Number(a.Devices)]).ToList()));

        // ORBIT's own wording for a part it couldn't read (never the address, a key or Snow Atlas's reply)
        var errors = Json.Dict(snapshot, "errors") ?? new Dictionary<string, object>();
        var problems = errors.Select(e => $"{e.Key}: {Convert.ToString(e.Value, System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        if (Json.Str(snapshot, "agentsNote") is { Length: > 0 } note) problems.Add(note);
        return new ConnectorTestPreview(figures, tables, problems);
    }

    public async Task<ConnectorPollResult> PollDatasetAsync(ConnectorConnectionContext ctx, ConnectorPollRequest request, CancellationToken ct = default)
    {
        if (!string.Equals(request.DatasetKey?.Trim(), SnowAtlasDatasets.TechnicalHealth, StringComparison.OrdinalIgnoreCase))
        {
            return new ConnectorPollResult(false, [], request.Watermark, null,
                $"Snow Atlas only reads the '{SnowAtlasDatasets.TechnicalHealth}' dataset. Remove '{request.DatasetKey}' and add that one instead.");
        }

        using var opened = await OpenAsync(ctx, ct);
        if (opened.Refusal is not null)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null, opened.Refusal, opened.BlockedBySsrf);
        }

        var days = SnowAtlasConnectionSettings.Read(ctx.MetadataJson).ReportingDays;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_options.Limit);
        using var atlas = opened.Create!(limit.Token);
        Dictionary<string, object> snapshot;
        List<ConnectorTestStep> steps;
        try
        {
            (steps, snapshot) = await Task.Run(() =>
            {
                // The same order as ORBIT's engine: the test first, then the reading only if nothing essential is missing
                var tested = atlas.Test().Select(ToStep).ToList();
                if (tested.Any(s => s.Required && s.State != "ok")) return (tested, (Dictionary<string, object>)null!);
                return (tested, atlas.Snapshot(ctx.TenantOrSiteKey!, ctx.TenantOrSiteKey!, days));
            }, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null, "Snow Atlas took too long to answer. Try again.");
        }

        if (snapshot is null)
        {
            return new ConnectorPollResult(false, [], request.Watermark, null, Summarise(steps));
        }

        var errors = Json.Dict(snapshot, "errors");
        if (errors is not null && errors.ContainsKey("inventory"))
        {
            // With no device counts there's nothing worth scoring, so the last good score stays (as in ORBIT)
            return new ConnectorPollResult(false, [], request.Watermark, null, "Couldn't read the devices: " + Json.Str(errors, "inventory"));
        }

        snapshot["steps"] = steps.Select(s => new Dictionary<string, object?>
        {
            ["name"] = s.Name, ["perm"] = s.Permission, ["must"] = s.Required, ["state"] = s.State, ["text"] = s.Text,
        }).ToList();

        var checkedAt = DateTimeOffset.TryParse(Json.Str(snapshot, "checkedAt"), out var at) ? at : DateTimeOffset.UtcNow;
        var record = new ConnectorPolledRecord(ctx.TenantOrSiteKey!, JsonSerializer.Serialize(snapshot), checkedAt);
        return new ConnectorPollResult(true, [record], checkedAt.UtcDateTime.ToString("O"), 200,
            $"Read Snow Atlas for tenant {ctx.TenantOrSiteKey}: {Json.Int(snapshot, "total") ?? 0} active devices.");
    }

    public Task<ConnectorOutboundResult> PushOutboundAsync(ConnectorConnectionContext ctx, ConnectorOutboundRequest request, CancellationToken ct = default)
        => Task.FromResult(new ConnectorOutboundResult(false, null, null, null, null, "Snow Atlas is read-only. Nothing is ever written to it."));

    // ------------------------------------------------------------ opening a connection

    /// <summary>Either a refusal, or a way to make the reader. Handler: the pinned network handler to dispose afterwards (null for the made-up one).</summary>
    private sealed record Opened(string? Refusal, bool BlockedBySsrf, Func<CancellationToken, SnowAtlas>? Create, HttpMessageHandler? Handler = null) : IDisposable
    {
        public void Dispose() => Handler?.Dispose();
    }

    /// <summary>Checks everything before a single call is made: the address, the tenant, the key, and whether real tenants are allowed.</summary>
    private async Task<Opened> OpenAsync(ConnectorConnectionContext ctx, CancellationToken ct)
    {
        if (!SnowAtlasRegions.TryGetRegion(ctx.BaseUrl, out var region))
        {
            return new Opened("Choose a Snow Atlas region. Other addresses are refused.", true, null);
        }

        var tenant = ctx.TenantOrSiteKey?.Trim();
        if (!SnowAtlasRegions.IsValidTenantId(tenant))
        {
            return new Opened(string.IsNullOrEmpty(tenant) ? "Fill in the tenant ID." : "That tenant ID has characters it shouldn't.", false, null);
        }

        var client = ctx.Credentials?.ClientId?.Trim();
        var secret = ctx.Credentials?.ClientSecret?.Trim();
        if (string.IsNullOrEmpty(client) || string.IsNullOrEmpty(secret))
        {
            return new Opened("Fill in the client ID and client secret from the customer's Snow Atlas application registration.", false, null);
        }

        var baseUrl = SnowAtlasRegions.BaseUrlFor(region);
        if (region == SnowAtlasRegions.DemoRegion)
        {
            var madeUp = _madeUp.Value;
            if (madeUp is null)
            {
                return new Opened("The made-up Snow Atlas isn't installed here.", false, null);
            }

            return new Opened(null, false, stop => new SnowAtlas(baseUrl, tenant!, client, secret, baseUrl + "/extender/Extender_version.json", 0, stop, madeUp) { ReadLicences = true });
        }

        if (!_options.AllowRealTenants)
        {
            return new Opened(
                "Real Snow Atlas tenants are switched off until the security sign-off. Use the made-up Snow Atlas, or set SNOW_ATLAS_REAL_TENANTS=true on the automation engine.",
                false, null);
        }

        // Every call goes only to the validated address (pinned to the IPs checked here, no redirects, revoked certificates refused)
        HttpMessageHandler handler;
        try
        {
            var atlasHost = await _urlValidator.ValidateAsync(baseUrl, ct);
            var flexeraHost = await _urlValidator.ValidateAsync(FlexeraExtenderList, ct);
            handler = _handlerOverride is not null
                ? await _handlerOverride(atlasHost.Uri, flexeraHost.Uri, ct)
                : new PinnedHostsHandler(atlasHost, flexeraHost);
        }
        catch (ConnectorSsrfException)
        {
            return new Opened("Couldn't reach Snow Atlas safely, so nothing was sent. Check the region.", true, null);
        }

        var spacing = Math.Max(0, _options.SpacingMs);
        return new Opened(null, false, stop => new SnowAtlas(baseUrl, tenant!, client, secret, FlexeraExtenderList, spacing, stop, handler) { ReadLicences = _options.ReadLicences }, handler);
    }

    private static ConnectorTestStep ToStep(Dictionary<string, object> s)
        => new(Json.Str(s, "name"), Json.Str(s, "perm") is { Length: > 0 } p ? p : null, Json.Bool(s, "must"), Json.Str(s, "state"), Json.Str(s, "text"));

    /// <summary>One line for the test log and the connection list. KEEP IN STEP with CONN_SAY in ORBIT's snow-atlas-connection.js.</summary>
    public static string Summarise(IReadOnlyList<ConnectorTestStep> steps)
    {
        var wrong = steps.Where(s => s.State == "bad").ToList();
        if (wrong.Count == 0) return "Everything the health score needs is there.";
        var first = wrong[0].Name + ": " + wrong[0].Text;
        return steps.Any(s => s.Required && s.State != "ok")
            ? "This connection can't be used yet. " + first
            : "It connects, but something is missing, so only part of the health score can be worked out. " + first;
    }
}
