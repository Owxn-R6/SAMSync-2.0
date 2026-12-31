using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

/// <summary>
/// Flexera Community support cases (community.flexera.com, a Salesforce Experience Cloud site behind a sign-in).
/// Reading them needs a real browser, so a separate scheduled job (backend/SamSync.FlexeraCases) signs in, collects the
/// site's own JSON (/s/sfsites/aura) and sends the cases to the automation engine (POST /api/connectors/ingest).
/// The poller never reads this platform. This adapter only checks that the site answers, for the Connections tab's Test.
/// </summary>
public sealed class FlexeraCommunityConnectorAdapter(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null)
    : ConnectorAdapterBase(urlValidator, httpClientFactory)
{
    public const string Platform = "FlexeraCommunity";
    public const string UserAgent = "SAMSync-ReleaseNotesSync/1.0";

    public override string PlatformType => Platform;

    public override async Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (ok, status, _, _, ssrf, err) = await SendValidatedAsync(
            ctx, HttpMethod.Get, NormalizeBaseUrl(ctx.BaseUrl), null, null, ct, accept: "text/html", userAgent: UserAgent);
        var latency = (int)sw.ElapsedMilliseconds;

        if (ssrf is not null)
        {
            return new ConnectorTestResult(false, null, latency, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true);
        }

        return ok
            ? new ConnectorTestResult(true, status, latency,
                "The Flexera Community site answers. Cases are read by the Flexera case job every 30 minutes; its last run shows on the cases dataset.")
            : new ConnectorTestResult(false, status == 0 ? null : status, latency, err ?? "The Flexera Community site did not answer.");
    }

    public override Task<ConnectorPollResult> PollDatasetAsync(
        ConnectorConnectionContext ctx,
        ConnectorPollRequest request,
        CancellationToken ct = default)
        => Task.FromResult(new ConnectorPollResult(false, [], request.Watermark, null,
            "Flexera Community cases are sent in by the Flexera case job, not read by the poller."));
}

/// <summary>One Flexera support case as it is kept (payload of the FlexeraCommunity 'cases' dataset).</summary>
public sealed record FlexeraCase(
    string CaseNumber,
    string? RecordId,
    string? Subject,
    string? Status,
    string? Priority,
    string? Severity,
    string? Product,
    string? AccountName,
    string? ContactName,
    string? Description,
    DateTimeOffset? CreatedDate,
    DateTimeOffset? LastModifiedDate,
    DateTimeOffset? ClosedDate,
    bool? IsClosed,
    IReadOnlyDictionary<string, string> Fields);

/// <summary>
/// Finds Case records in the JSON that a Salesforce Experience Cloud site sends its own pages (/s/sfsites/aura responses).
/// The exact shape depends on the site's list view and isn't documented, so this looks for the two shapes Salesforce uses:
///   - UI API records: { "apiName": "Case", "id": "...", "fields": { "CaseNumber": { "value": "...", "displayValue": ... } } }
///   - flat records:   { "attributes": { "type": "Case" }, "Id": "...", "CaseNumber": "...", "Subject": "..." }
///   - untagged Apex records, which Flexera's own case table (c:MyCaseDataTable, MyCaseFilter_Apex.getFilteredData_Apex)
///     returns: { "Id": "500...", "CaseNumber": "...", "Status_for_Portal__c": "...", "Contact": { "Name": ... } }
/// anywhere in the response. Every scalar field is kept in Fields so nothing is lost while the shape is learned.
/// </summary>
public static class FlexeraCaseExtractor
{
    public const int MaxDepth = 64;

    /// <summary>Cases found across all responses, one per case number; the most recently modified copy wins.</summary>
    public static (IReadOnlyList<FlexeraCase> Cases, bool SawCaseData) Extract(IEnumerable<string> responseBodies)
    {
        var byNumber = new Dictionary<string, FlexeraCase>(StringComparer.OrdinalIgnoreCase);
        var sawCaseData = false;

        foreach (var body in responseBodies)
        {
            var node = ParseLenient(body);
            if (node is null)
            {
                continue;
            }

            var found = new List<FlexeraCase>();
            sawCaseData |= Walk(node, found, 0);
            foreach (var c in found)
            {
                if (!byNumber.TryGetValue(c.CaseNumber, out var prior) || IsBetter(c, prior))
                {
                    byNumber[c.CaseNumber] = c;
                }
            }
        }

        return (byNumber.Values.OrderBy(c => c.CaseNumber, StringComparer.Ordinal).ToList(), sawCaseData);
    }

    /// <summary>Aura responses can start with an anti-JSON-hijacking prefix such as "while(1);"; skip to the first brace.</summary>
    internal static JsonNode? ParseLenient(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        var start = body.IndexOfAny(['{', '[']);
        if (start < 0)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(body.AsSpan(start).ToString(), documentOptions: new JsonDocumentOptions { MaxDepth = MaxDepth * 2 });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Walk(JsonNode? node, List<FlexeraCase> found, int depth)
    {
        if (node is null || depth > MaxDepth)
        {
            return false;
        }

        var saw = false;
        if (node is JsonObject obj)
        {
            if (IsCaseObject(obj))
            {
                saw = true;
                var c = FromUiApiRecord(obj) ?? FromFlatRecord(obj);
                if (c is not null)
                {
                    found.Add(c);
                }
            }

            foreach (var (_, child) in obj)
            {
                saw |= Walk(child, found, depth + 1);
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr)
            {
                saw |= Walk(child, found, depth + 1);
            }
        }

        return saw;
    }

    private static bool IsCaseObject(JsonObject obj)
    {
        if (Str(obj["apiName"]) is "Case" || Str(obj["objectApiName"]) is "Case" || Str(obj["entityName"]) is "Case")
        {
            return true;
        }

        if (obj["attributes"] is JsonObject attrs && Str(attrs["type"]) is "Case")
        {
            return true;
        }

        // Records from a custom Apex method carry no type tag: a case number plus a Case record id (prefix 500) is enough.
        return obj["CaseNumber"] is JsonValue && IsCaseId(Str(obj["Id"]));
    }

    /// <summary>Salesforce record ids are 15 or 18 characters; Case ids start with the key prefix 500.</summary>
    public static bool IsCaseId(string? id)
        => id is { Length: 15 or 18 } && id.StartsWith("500", StringComparison.Ordinal) && id.All(char.IsAsciiLetterOrDigit);

    private static FlexeraCase? FromUiApiRecord(JsonObject obj)
    {
        if (obj["fields"] is not JsonObject fields)
        {
            return null;
        }

        var flat = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, field) in fields)
        {
            if (field is not JsonObject f)
            {
                continue;
            }

            // A lookup (Account, Contact) holds a nested record; keep its Name.
            if (f["value"] is JsonObject nested && nested["fields"] is JsonObject nestedFields)
            {
                var nestedName = UiValue(nestedFields["Name"]);
                if (!string.IsNullOrWhiteSpace(nestedName))
                {
                    flat[name + ".Name"] = nestedName!;
                }
                continue;
            }

            var v = Str(f["displayValue"]) ?? Str(f["value"]);
            var raw = Str(f["value"]);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                flat[name] = raw!;
            }
            if (!string.IsNullOrWhiteSpace(v) && v != raw)
            {
                flat[name + ".Display"] = v!;
            }
        }

        return Build(Str(obj["id"]), flat);
    }

    private static FlexeraCase? FromFlatRecord(JsonObject obj)
    {
        var flat = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in obj)
        {
            if (name == "attributes")
            {
                continue;
            }

            if (value is JsonObject nested)
            {
                var nestedName = Str(nested["Name"]);
                if (!string.IsNullOrWhiteSpace(nestedName))
                {
                    flat[name + ".Name"] = nestedName!;
                }
                continue;
            }

            var s = Str(value);
            if (!string.IsNullOrWhiteSpace(s))
            {
                flat[name] = s!;
            }
        }

        return Build(Str(obj["Id"]) ?? Str(obj["id"]), flat);
    }

    private static FlexeraCase? Build(string? recordId, SortedDictionary<string, string> f)
    {
        var number = Get(f, "CaseNumber");
        if (string.IsNullOrWhiteSpace(number) || number.Length > 64)
        {
            return null;
        }

        // Flexera's portal shows its own status ("Waiting On Customer"), which says more than Status ("Waiting On").
        var status = Get(f, "Status_for_Portal__c", "Status.Display", "Status");
        var isClosed = Get(f, "IsClosed") is { } closedRaw && bool.TryParse(closedRaw, out var closed) ? closed : (bool?)null;

        return new FlexeraCase(
            CaseNumber: number.Trim(),
            RecordId: recordId,
            Subject: Get(f, "Subject"),
            Status: status,
            Priority: Get(f, "Priority.Display", "Priority"),
            Severity: Get(f, "Severity__c.Display", "Severity__c", "Severity"),
            Product: Get(f, "Product_Name__c", "Product__c.Display", "Product__c", "Product__r.Name", "Product.Name", "ProductId.Name", "Product_Group__c"),
            AccountName: Get(f, "Account.Name", "AccountId.Name", "Account_Name__c", "End_User_Company__c"),
            ContactName: Get(f, "Contact.Name", "ContactId.Name"),
            Description: Get(f, "Description"),
            CreatedDate: Date(Get(f, "CreatedDate")),
            LastModifiedDate: Date(Get(f, "LastModifiedDate", "SystemModstamp")),
            ClosedDate: Date(Get(f, "ClosedDate")),
            IsClosed: isClosed,
            Fields: f);
    }

    private static bool IsBetter(FlexeraCase candidate, FlexeraCase prior)
    {
        if (candidate.LastModifiedDate.HasValue && prior.LastModifiedDate.HasValue && candidate.LastModifiedDate != prior.LastModifiedDate)
        {
            return candidate.LastModifiedDate > prior.LastModifiedDate;
        }

        return candidate.Fields.Count > prior.Fields.Count;
    }

    private static string? Get(IReadOnlyDictionary<string, string> f, params string[] names)
    {
        foreach (var n in names)
        {
            if (f.TryGetValue(n, out var v) && !string.IsNullOrWhiteSpace(v))
            {
                return v.Trim();
            }
        }
        return null;
    }

    private static string? UiValue(JsonNode? field)
        => field is JsonObject f ? Str(f["displayValue"]) ?? Str(f["value"]) : Str(field);

    private static string? Str(JsonNode? node)
    {
        if (node is not JsonValue v)
        {
            return null;
        }

        return v.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.Number => v.ToJsonString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    private static DateTimeOffset? Date(string? raw)
        => DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? d
            : null;
}
