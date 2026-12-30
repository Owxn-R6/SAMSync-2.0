using System.Globalization;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Services;

/// <summary>
/// Issue #403 and #487: reads a CSV or .xlsx file of customers, contacts, consultancy projects or tasks, renewals, account products or (issue #553) survey answers, matches each row to an
/// existing record, checks it with SAMSync's own rules (AccountFieldOptions, AccountItemValidation) and writes it.
/// A blank cell leaves the field as it is.
/// </summary>
public static class BulkImport
{
    public const long MaxFileBytes = 5_000_000;
    public const int MaxRows = 5_000;
    private const int MaxColumns = 100;
    private const int MaxTextLength = 2_000;
    private const string DefaultRetiredReason = "Inactive in Power Platform";
    // KEEP IN STEP with AccountsController.MaxRetireReasonLength in SamSync.Api
    private const int MaxRetireReasonLength = 500;
    // numeric(12,2) in samsync.consultancy_projects
    private const decimal MaxMoney = 9_999_999_999.99m;
    public const string MappingsSettingKey = "bulk_import.mappings";

    public sealed class ImportFileException(string message) : Exception(message);

    public sealed record Sheet(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows);

    /// <summary>Property is the entity property the field writes, or null for the customer a row belongs to. Lookup says what
    /// the cell names instead of the value itself: a Sync user (<see cref="UserLookup"/>), a catalogue product, a project
    /// of the row's customer, a comma list, or else a samsync.lookup_catalog category. Profile fields are in samsync.account_profiles.</summary>
    /// <param name="List">Issue #488: an admin-edited dropdown list (OptionLists); a value not on it is added when the import is applied.</param>
    /// <param name="Help">Shown on the Import page when a column is mapped to the field.</param>
    public sealed record ImportField(string Key, string Label, string? Property, string[] Aliases, bool Hidden = false, string? Lookup = null, bool Profile = false, string? List = null, string? Help = null);

    public const string UserLookup = "user";
    private const string ProductLookup = "product";
    private const string ProjectLookup = "project";
    private const string CsvLookup = "csv";
    private const string ContactLookup = "contact";

    public sealed record RecordType(string Key, string Label, Type Entity, string Schema, string Table, ImportField[] Fields, string[] Required);

    /// <summary>A customer's platforms besides the main one, to save after the profiles (db/161).</summary>
    public sealed record PlatformRows(Guid AccountId, IReadOnlyCollection<(string Platform, string Location)> Extras);

    public sealed record FieldChange(string? From, string? To);

    public sealed record RowResult(int Row, string Action, string Key, IReadOnlyList<string> Errors, IReadOnlyDictionary<string, FieldChange> Changes);

    /// <summary>One record a batch created or changed. Before holds the old values of the changed fields; empty for a created record.
    /// UpdatedAt is the stamp the batch gave it, UpdatedAtBefore the one it had (null when created).</summary>
    public sealed record BatchChange(Guid Id, string Action, string Key, Dictionary<string, string?> Before, Dictionary<string, string?> After,
        DateTimeOffset UpdatedAt, DateTimeOffset? UpdatedAtBefore);

    /// <summary>Later holds new customer profiles: no relationship ties them to their account, so EF can't order the inserts
    /// and they are saved after the accounts.</summary>
    /// <param name="NewListValues">Values the import adds to a dropdown list, as "List: value" (issue #488).</param>
    public sealed record Plan(IReadOnlyList<RowResult> Rows, IReadOnlyList<BatchChange> Changes, IReadOnlyList<object> Later, IReadOnlyList<string> NewListValues,
        IReadOnlyList<PlatformRows> Platforms)
    {
        public bool HasErrors => Rows.Any(r => r.Errors.Count > 0);
        public int Count(string action) => Rows.Count(r => r.Action == action);
    }

    /// <summary>The kind of work each person column gives (see TeamWork).</summary>
    private static string WorkKindOf(string key) => key switch
    {
        "samSupport" => TeamWork.SamSupport,
        "intelligenceAnalyst" => TeamWork.IntelAnalyst,
        "l3Escalation" => TeamWork.L3,
        "cjtContact" => TeamWork.CjtContact,
        "consultant" => TeamWork.Projects,
        "cjt" => TeamWork.ProjectCjt,
        "assignedTo" => TeamWork.Tasks,
        "owner" => TeamWork.Renewals,
        _ => throw new InvalidOperationException($"No kind of work for the '{key}' column.")
    };

    private static ImportField F(string key, string label, string? property, params string[] aliases) => new(key, label, property, aliases);

    private static readonly ImportField CustomerName = F("customer", "Customer", null, "customer name", "account", "account name", "company");
    private static readonly ImportField CustomerSnowId = F("customerServiceNowId", "Customer ServiceNow ID", null, "account servicenow id", "servicenow account id", "account sys id");

    private static ImportField P(string key, string label, string property, params string[] aliases) => new(key, label, property, aliases, Profile: true);

    /// <summary>The ck_account_profiles_customer_type check (db/002).</summary>
    private static readonly string[] CustomerTypes = ["Platform", "Intelligence", "Consultancy only"];

    /// <summary>KEEP IN STEP with ConsultancyTask in frontend/src/types.ts.</summary>
    private static readonly string[] TaskStatuses = ["New", "In Progress", "Completed"];

    public static readonly IReadOnlyList<RecordType> RecordTypes =
    [
        new("customers", "Customers", typeof(SharedAccount), "shared", "accounts",
        [
            F("serviceNowId", "ServiceNow account ID", nameof(SharedAccount.ServicenowAccountId), "servicenow id", "sys id", "account id", "snow id"),
            F("name", "Name", nameof(SharedAccount.Name), "customer", "customer name", "account name", "account", "company name"),
            F("accountManager", "Account manager", nameof(SharedAccount.AccountManager), "am", "owner"),
            F("billingSchedule", "Billing schedule", nameof(SharedAccount.BillingSchedule)) with { List = OptionLists.BillingSchedule },
            P("customerType", "Customer type", nameof(SamAccountProfile.CustomerType), "relationship type"),
            P("platform", "Platform", nameof(SamAccountProfile.PlatformLookupId)) with { Lookup = "Platform" },
            P("platformLocation", "Platform location", nameof(SamAccountProfile.PlatformLocationLookupId), "location", "region") with { Lookup = "PlatformLocation" },
            P("managedService", "Managed service", nameof(SamAccountProfile.IsManagedService), "is managed service", "managed"),
            P("managedServiceType", "Managed service type", nameof(SamAccountProfile.ManagedServiceType), "service type", "tier"),
            P("deviceCount", "Device count", nameof(SamAccountProfile.DeviceCount), "devices", "number of devices"),
            P("renewalDate", "Renewal date", nameof(SamAccountProfile.NextRenewalDate), "next renewal date", "next renewal"),
            P("samSupport", "SAM support", nameof(SamAccountProfile.SamSupportUserId), "sam support owner") with { Lookup = UserLookup },
            P("intelligenceAnalyst", "Intelligence analyst", nameof(SamAccountProfile.IntelAnalystUserId), "analyst", "analyst aligned") with { Lookup = UserLookup },
            P("l3Escalation", "L3 escalation", nameof(SamAccountProfile.L3EscalationUserId), "l3") with { Lookup = UserLookup },
            // Issue #535: a typed name, not a Sync user (db/108 keeps the list of names)
            P("itxmSpecialist", "ITXM specialist", nameof(SamAccountProfile.ItxmSpecialist), "itxm"),
            P("cjtContact", "CJT contact", nameof(SamAccountProfile.CjtContactUserId), "cjt", "customer journey contact") with { Lookup = UserLookup },
            P("vendors", "Vendors", nameof(SamAccountProfile.IntelVendorsJson), "vendor") with { Lookup = CsvLookup },
            // No Property: the other platforms are rows of samsync.account_platforms (db/161), see PlanPlatforms
            new("platforms", "Platforms", null, ["all platforms", "other platforms"], Profile: true,
                Help: "Every platform, such as \"Snow Atlas:UK South; Dex\". It replaces the customer's list. The Platform column, or else the current main platform, stays the main one."),
            // No Property: PlanAsync retires as the app's Retire does, through the hidden fields below
            F("retired", "Retired", null, "inactive", "is retired", "status") with
                { Help = "Yes or Inactive retires the customer. No, Active or blank leaves retirement as it is: an import never un-retires." },
            F("retiredReason", "Retired reason", null, "reason") with
                { Help = $"Used only when the row retires the customer. Blank gives \"{DefaultRetiredReason}\"." },
            new("retiredAt", "Retired on", nameof(SharedAccount.RetiredAt), [], Hidden: true),
            new("retiredBy", "Retired by", nameof(SharedAccount.RetiredByUserId), [], Hidden: true),
            new("retiredReasonSaved", "Saved retired reason", nameof(SharedAccount.RetiredReason), [], Hidden: true),
            new("isActive", "Active", nameof(SharedAccount.IsActive), [], Hidden: true),
            // Set with the account manager: a hand edit wins over ServiceNow (owner decision, 22 Dec)
            new("accountManagerSetLocallyAt", "Account manager set locally", nameof(SharedAccount.AccountManagerSetLocallyAt), [], Hidden: true),
            // Cleared with each person above: a user replaces a name from the old people lists (issue #486, db/098)
            new("samSupportLookup", "SAM support (old list)", nameof(SamAccountProfile.SamSupportLookupId), [], Hidden: true, Profile: true),
            new("intelligenceAnalystLookup", "Intelligence analyst (old list)", nameof(SamAccountProfile.IntelAnalystLookupId), [], Hidden: true, Profile: true),
            new("l3EscalationLookup", "L3 escalation (old list)", nameof(SamAccountProfile.L3EscalationLookupId), [], Hidden: true, Profile: true),
            new("itxmSpecialistLookup", "ITXM specialist (old list)", nameof(SamAccountProfile.ItxmSpecialistLookupId), [], Hidden: true, Profile: true),
            // Cleared with the ITXM specialist's name: db/108 copied the name from these
            new("itxmSpecialistUser", "ITXM specialist (old user)", nameof(SamAccountProfile.ItxmSpecialistUserId), [], Hidden: true, Profile: true),
            // Set with the device count: a count typed in is kept from then on (issue #435)
            new("deviceCountSource", "Device count source", nameof(SamAccountProfile.DeviceCountSource), [], Hidden: true, Profile: true),
            new("deviceCountSetAt", "Device count set", nameof(SamAccountProfile.DeviceCountSetAt), [], Hidden: true, Profile: true),
        ], []),
        new("contacts", "Contacts", typeof(SharedContact), "shared", "contacts",
        [
            CustomerName, CustomerSnowId,
            F("fullName", "Full name", nameof(SharedContact.FullName), "name", "contact", "contact name"),
            F("email", "Email", nameof(SharedContact.Email), "email address", "e-mail", "primary email"),
            F("jobRole", "Application role", nameof(SharedContact.JobRole), "role", "job role", "job title"),
            F("accountPermission", "Customer permission", nameof(SharedContact.AccountPermission), "permission"),
            F("portalUsername", "Application username", nameof(SharedContact.SnowPortalUsername), "username", "portal username"),
            F("stakeholderRole", "Stakeholder role", nameof(SharedContact.StakeholderRole), "stakeholder"),
            F("influence", "Influence", nameof(SharedContact.Influence)),
            F("leadContact", "Lead contact", nameof(SharedContact.IsLeadContact), "is lead contact", "primary contact", "lead"),
            F("inviteDate", "Invite date", nameof(SharedContact.ApplicationInvitedAt), "invited", "invited on"),
            F("lastActivityDate", "Last activity date", nameof(SharedContact.ApplicationLastActiveAt), "last active", "last activity"),
            F("serviceNowId", "ServiceNow contact ID", nameof(SharedContact.ServicenowContactId), "servicenow id", "sys id"),
        ], ["fullName"]),
        new("consultancy", "Consultancy projects", typeof(SamConsultancyProject), "samsync", "consultancy_projects",
        [
            CustomerName, CustomerSnowId,
            F("projectName", "Project name", nameof(SamConsultancyProject.ProjectName), "project", "name"),
            F("status", "Status", nameof(SamConsultancyProject.StatusCode), "project status"),
            F("workType", "Work type", nameof(SamConsultancyProject.WorkTypeCode), "type", "project type"),
            F("consultant", "Consultant", nameof(SamConsultancyProject.ConsultantUserId), "assigned consultant", "project manager") with { Lookup = UserLookup },
            F("cjt", "CJT", nameof(SamConsultancyProject.CjtUserId), "project owner", "customer journey") with { Lookup = UserLookup },
            F("estimatedHours", "Estimated hours", nameof(SamConsultancyProject.EstimatedHours), "hours"),
            F("chargeable", "Chargeable", nameof(SamConsultancyProject.IsChargeable)),
            F("invoiced", "Invoiced", nameof(SamConsultancyProject.IsInvoiced)),
            F("revenue", "Revenue", nameof(SamConsultancyProject.Revenue)),
            F("grossProfit", "Gross profit", nameof(SamConsultancyProject.GrossProfit), "gp"),
            F("orderRef", "Order reference", nameof(SamConsultancyProject.OrderRef), "order ref", "order", "order number"),
            F("poRef", "PO reference", nameof(SamConsultancyProject.PoRef), "po", "po ref", "purchase order", "po number"),
            F("sowName", "SOW name", nameof(SamConsultancyProject.SowName), "sow", "statement of work"),
            F("bookedDate", "Booked date", nameof(SamConsultancyProject.BookedAt), "booked"),
            F("dueDate", "Finishes", nameof(SamConsultancyProject.DueOn), "due", "due date", "finish date"),
            F("waitingOn", "Waiting on", nameof(SamConsultancyProject.WaitingOn), "blocked by"),
            F("description", "Description", nameof(SamConsultancyProject.Description)),
        ], ["projectName"]),
        new("tasks", "Consultancy tasks", typeof(SamConsultancyTask), "samsync", "consultancy_tasks",
        [
            CustomerName, CustomerSnowId,
            F("project", "Project name", nameof(SamConsultancyTask.ProjectId), "project") with { Lookup = ProjectLookup },
            F("taskName", "Task name", nameof(SamConsultancyTask.TaskName), "task", "name", "subject"),
            F("status", "Status", nameof(SamConsultancyTask.StatusCode), "task status"),
            F("estimatedHours", "Estimated hours", nameof(SamConsultancyTask.EstimatedHours), "hours"),
            F("timeTaken", "Time taken", nameof(SamConsultancyTask.ActualHours), "actual hours", "hours taken"),
            F("bookedDate", "Booked date", nameof(SamConsultancyTask.BookedAt), "booked"),
            F("assignedTo", "Assigned to", nameof(SamConsultancyTask.AssignedUserId), "assignee", "assigned", "owner") with { Lookup = UserLookup },
        ], ["project", "taskName"]),
        new("renewals", "Renewals", typeof(SharedAccountRenewal), "shared", "account_renewals",
        [
            CustomerName, CustomerSnowId,
            F("startDate", "Start date", nameof(SharedAccountRenewal.StartDate), "start"),
            F("endDate", "End date", nameof(SharedAccountRenewal.EndDate), "end", "renewal date"),
            F("billingSchedule", "Billing schedule", nameof(SharedAccountRenewal.BillingSchedule)) with { List = OptionLists.BillingSchedule },
            F("dealLength", "Deal length", nameof(SharedAccountRenewal.DealLength)),
            F("licenseCount", "Licence count", nameof(SharedAccountRenewal.LicenseCount), "license count", "licences", "licenses", "quantity"),
            F("noticeServed", "Notice served", nameof(SharedAccountRenewal.IsNoticeServed)),
            F("owner", "Owner", nameof(SharedAccountRenewal.OwnerUserId), "renewal owner", "accountable") with { Lookup = UserLookup },
            F("note", "Note", nameof(SharedAccountRenewal.Note), "notes"),
            F("nextAction", "Next action", nameof(SharedAccountRenewal.NextAction)),
            F("nextActionDue", "Next action due", nameof(SharedAccountRenewal.NextActionDue)),
            F("outcome", "Outcome", nameof(SharedAccountRenewal.Outcome)),
        ], ["startDate", "endDate"]),
        new("products", "Customer products", typeof(SharedAccountProduct), "shared", "account_products",
        [
            CustomerName, CustomerSnowId,
            F("product", "Product", nameof(SharedAccountProduct.ProductId), "product name") with { Lookup = ProductLookup },
            F("orderRef", "Order reference", nameof(SharedAccountProduct.OrderRef), "order ref", "order", "order number"),
            F("schedule", "Schedule", nameof(SharedAccountProduct.Schedule)),
            F("passedAggregationTest", "Passed aggregation test", nameof(SharedAccountProduct.PassedAggregationTest), "aggregation test"),
            F("passedPortalTest", "Passed portal test", nameof(SharedAccountProduct.PassedPortalTest), "portal test"),
            F("testingNote", "Testing note", nameof(SharedAccountProduct.TestingNote), "testing notes"),
        ], ["product"]),
        // Issue #553: NPS or CSAT answers. The same contact, survey and day is the same answer, so a file can be imported again
        new("surveys", "Survey answers (NPS/CSAT)", typeof(SharedContactSurveyResponse), "shared", "contact_survey_responses",
        [
            CustomerName, CustomerSnowId,
            F("contact", "Contact", nameof(SharedContactSurveyResponse.ContactId), "contact name", "contact email", "email", "respondent") with { Lookup = ContactLookup },
            F("surveyType", "Survey type", nameof(SharedContactSurveyResponse.SurveyType), "type", "survey"),
            F("score", "Score", nameof(SharedContactSurveyResponse.Score), "rating", "nps score", "csat score"),
            F("respondedOn", "Answered on", nameof(SharedContactSurveyResponse.RespondedOn), "date", "responded on", "response date", "survey date"),
            F("comment", "Comment", nameof(SharedContactSurveyResponse.Comment), "comments", "feedback", "verbatim"),
        ], ["contact", "surveyType", "score", "respondedOn"]),
    ];

    public static RecordType? FindType(string? key) => RecordTypes.FirstOrDefault(t => t.Key == key);

    // ---------------------------------------------------------------- reading files

    public static Sheet Read(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var rows = ext switch
        {
            ".csv" => ReadCsv(new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true)),
            ".xlsx" => ReadXlsx(stream),
            _ => throw new ImportFileException("Upload a .csv or .xlsx file."),
        };
        rows = rows.Where(r => r.Any(c => c.Length > 0)).ToList();
        if (rows.Count == 0) throw new ImportFileException("The file is empty.");
        var headers = rows[0].Select(h => h.Trim()).ToArray();
        if (headers.Length > MaxColumns) throw new ImportFileException($"The file has more than {MaxColumns} columns.");
        if (rows.Count - 1 > MaxRows) throw new ImportFileException($"The file has more than {MaxRows:N0} rows. Split it into smaller files.");
        var dupe = headers.Where(h => h.Length > 0).GroupBy(h => h, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dupe is not null) throw new ImportFileException($"The column \"{dupe.Key}\" appears twice.");
        return new Sheet(headers, rows.Skip(1).Select(r => Enumerable.Range(0, headers.Length).Select(i => i < r.Length ? r[i].Trim() : "").ToArray()).ToList());
    }

    /// <summary>RFC 4180: commas, quoted fields with "" for a quote, and line breaks inside quotes.</summary>
    public static List<string[]> ReadCsv(TextReader reader)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        int c;
        while ((c = reader.Read()) != -1)
        {
            var ch = (char)c;
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (reader.Peek() == '"') cell.Append((char)reader.Read());
                else quoted = false;
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && reader.Peek() == '\n') reader.Read();
                row.Add(cell.ToString()); cell.Clear();
                rows.Add([.. row]); row.Clear();
                if (rows.Count > MaxRows + 1) break; // Read reports the cap
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add([.. row]); }
        return rows;
    }

    /// <summary>The first worksheet. Formulas give their saved result; dates come as Excel serial numbers.</summary>
    public static List<string[]> ReadXlsx(Stream stream)
    {
        // MaxCharactersInPart stops a small file that unzips to gigabytes
        SpreadsheetDocument doc;
        try { doc = SpreadsheetDocument.Open(stream, false, new DocumentFormat.OpenXml.Packaging.OpenSettings { MaxCharactersInPart = 50_000_000 }); }
        catch (Exception ex) when (ex is DocumentFormat.OpenXml.Packaging.OpenXmlPackageException or InvalidDataException or System.IO.FileFormatException)
        {
            throw new ImportFileException("The file isn't a readable .xlsx workbook.");
        }
        using (doc)
        {
            var book = doc.WorkbookPart ?? throw new ImportFileException("The workbook has no sheets.");
            var first = book.Workbook?.Sheets?.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().FirstOrDefault();
            if (first?.Id?.Value is not { } relId || book.GetPartById(relId) is not WorksheetPart part)
                throw new ImportFileException("The workbook has no sheets.");
            var shared = book.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(s => s.InnerText).ToArray() ?? [];
            var rows = new List<string[]>();
            foreach (var r in (part.Worksheet?.Descendants<Row>() ?? []))
            {
                var cells = new List<string>();
                foreach (var cell in r.Elements<Cell>())
                {
                    var col = ColumnIndex(cell.CellReference?.Value) ?? cells.Count;
                    if (col >= MaxColumns) throw new ImportFileException($"The file has more than {MaxColumns} columns.");
                    while (cells.Count < col) cells.Add("");
                    cells.Add(CellText(cell, shared));
                }
                rows.Add([.. cells]);
                if (rows.Count > MaxRows + 1) break;
            }
            return rows;
        }

        static string CellText(Cell cell, string[] shared)
        {
            var raw = cell.CellValue?.Text ?? "";
            if (cell.DataType?.Value == CellValues.SharedString)
                return int.TryParse(raw, out var i) && i >= 0 && i < shared.Length ? shared[i] : "";
            if (cell.DataType?.Value == CellValues.InlineString) return cell.InlineString?.InnerText ?? "";
            if (cell.DataType?.Value == CellValues.Boolean) return raw == "1" ? "true" : "false";
            return raw;
        }
    }

    private static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var n = 0;
        foreach (var ch in reference)
        {
            if (!char.IsAsciiLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return n == 0 ? null : n - 1;
    }

    // ---------------------------------------------------------------- mapping

    private static string Normalize(string s) => new(s.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    /// <summary>A header without a Power Platform publisher prefix such as "cr4f2_".</summary>
    private static string NormalizeHeader(string header) =>
        Normalize(System.Text.RegularExpressions.Regex.Replace(header.Trim(), "^[a-z0-9]{2,8}_(?=[a-z])", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    /// <summary>1 for the same text, falling to 0: one minus the edit distance over the longer length.</summary>
    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var cur = new int[b.Length + 1];
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = cur;
        }
        return 1 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }

    private const double SuggestAt = 0.8;

    /// <summary>
    /// File column to field key. A header that is a field's key, label or usual name maps to it; otherwise the closest field
    /// by name is suggested when it is close enough (issue #487). Each field is used once, best match first.
    /// </summary>
    public static Dictionary<string, string> AutoMap(RecordType type, IEnumerable<string> headers)
    {
        var scored = new List<(string Header, string Field, double Score)>();
        foreach (var header in headers)
        {
            var h = NormalizeHeader(header);
            // Power Platform's own row id and checksum columns, never data to import
            if (h.Length == 0 || header.StartsWith("(Do Not Modify)", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var f in type.Fields.Where(f => !f.Hidden))
            {
                var score = new[] { f.Key, f.Label }.Concat(f.Aliases).Select(Normalize).Max(n => Similarity(h, n));
                if (score >= SuggestAt) scored.Add((header, f.Key, score));
            }
        }
        var map = new Dictionary<string, string>();
        foreach (var (header, field, _) in scored.OrderByDescending(s => s.Score))
            if (!map.ContainsKey(header) && !map.ContainsValue(field)) map[header] = field;
        return map;
    }

    /// <summary>Null when the mapping can be used; otherwise what is wrong with it.</summary>
    public static string? CheckMapping(RecordType type, IReadOnlyList<string> headers, IReadOnlyDictionary<string, string> mapping)
    {
        foreach (var (header, field) in mapping)
        {
            if (!headers.Contains(header)) return $"The file has no column \"{header}\".";
            if (!type.Fields.Any(f => f.Key == field && !f.Hidden)) return $"\"{field}\" isn't a {type.Label.ToLowerInvariant()} field.";
        }
        var twice = mapping.Values.GroupBy(v => v).FirstOrDefault(g => g.Count() > 1);
        if (twice is not null) return $"Two columns are mapped to {Label(type, twice.Key)}.";
        var missing = type.Required.Where(r => !mapping.Values.Contains(r)).Select(r => Label(type, r)).ToList();
        if (type.Key == "customers" && !mapping.Values.Contains("name") && !mapping.Values.Contains("serviceNowId"))
            missing.Add("Name or ServiceNow account ID");
        if (type.Key != "customers" && !mapping.Values.Contains(CustomerName.Key) && !mapping.Values.Contains(CustomerSnowId.Key))
            missing.Add($"{CustomerName.Label} or {CustomerSnowId.Label}");
        return missing.Count > 0 ? $"Map a column to: {string.Join(", ", missing)}." : null;
    }

    private static string Label(RecordType type, string key) => type.Fields.First(f => f.Key == key).Label;

    // ---------------------------------------------------------------- values

    /// <summary>A cell as the field's stored value. Dates are yyyy-MM-dd, dd/MM/yyyy or an Excel serial number.</summary>
    private static (object? Value, string? Error) Convert(Type clr, string label, string text)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        if (t == typeof(string))
            return text.Length > MaxTextLength ? (null, $"{label} must be {MaxTextLength} characters or fewer.") : (text, null);
        if (t == typeof(bool))
        {
            return text.ToLowerInvariant() switch
            {
                "yes" or "y" or "true" or "1" => (true, null),
                "no" or "n" or "false" or "0" => (false, null),
                _ => (null, $"{label} must be yes or no."),
            };
        }
        if (t == typeof(int))
        {
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d == decimal.Truncate(d) && d is >= 0 and <= int.MaxValue
                ? ((int)d, null) : (null, $"{label} must be a whole number.");
        }
        if (t == typeof(decimal))
        {
            return decimal.TryParse(text.TrimStart('£'), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && Math.Abs(d) <= MaxMoney
                ? (Math.Round(d, 2), null) : (null, $"{label} must be a number.");
        }
        var date = ParseDate(text);
        if (date is null) return (null, $"{label} must be a date (yyyy-MM-dd).");
        if (t == typeof(DateOnly)) return (date.Value, null);
        return (new DateTimeOffset(date.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), null);
    }

    private static DateOnly? ParseDate(string text)
    {
        if (DateOnly.TryParseExact(text, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto) && text.Contains('T'))
            return DateOnly.FromDateTime(dto.UtcDateTime);
        // Excel keeps dates as days since 1899-12-30
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is >= 1 and < 2_958_466
            ? DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial))) : null;
    }

    /// <summary>The text a value is kept as in a batch, so it can be put back exactly.</summary>
    private static string? Text(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "true" : "false",
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("o", CultureInfo.InvariantCulture),
        // Without trailing zeros, so 10 in a file is no change to a saved 10.00
        decimal m => m.ToString("0.############", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    private static object? FromText(Type clr, string? text)
    {
        if (text is null) return null;
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        if (t == typeof(string)) return text;
        if (t == typeof(bool)) return text == "true";
        if (t == typeof(int)) return int.Parse(text, CultureInfo.InvariantCulture);
        if (t == typeof(decimal)) return decimal.Parse(text, CultureInfo.InvariantCulture);
        if (t == typeof(DateOnly)) return DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (t == typeof(Guid)) return Guid.Parse(text);
        return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
    }

    /// <summary>Postgres keeps microseconds, so a stamp compared after reading it back must have no finer ticks.</summary>
    public static DateTimeOffset Now()
    {
        var now = DateTimeOffset.UtcNow;
        return now.AddTicks(-(now.Ticks % 10));
    }

    // ---------------------------------------------------------------- planning

    private sealed class Lookup<T>(Func<T, string> key) where T : class
    {
        private readonly Dictionary<string, List<T>> _items = new(StringComparer.Ordinal);
        public void Add(T item) { var k = key(item); if (k.Length > 0) (_items.TryGetValue(k, out var l) ? l : _items[k] = []).Add(item); }
        public IReadOnlyList<T> Find(string k) => _items.TryGetValue(k, out var l) ? l : [];
    }

    private static bool SameName(string a, string b) =>
        string.Equals(string.Join(' ', a.Split(' ', StringSplitOptions.RemoveEmptyEntries)), string.Join(' ', b.Split(' ', StringSplitOptions.RemoveEmptyEntries)), StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>A stored value in one form, so a comma list Postgres gives back as ["a", "b"] equals the ["a","b"] written.</summary>
    private static string? Canon(ImportField field, string? text) => field.Lookup == CsvLookup && text is not null ? JsonSerializer.Serialize(CsvItems(text)) : text;

    private static string[] CsvItems(string json)
    {
        try { return JsonSerializer.Deserialize<string[]>(json) ?? []; }
        catch (JsonException) { return [json]; }
    }

    /// <summary>
    /// Works out what each row does. The context is left holding the creates and changes (nothing is saved), so the
    /// caller either throws it away (dry run) or saves it with the batch, then saves <see cref="Plan.Later"/>.
    /// </summary>
    public static async Task<Plan> PlanAsync(SamSyncDbContext db, RecordType type, Sheet sheet, IReadOnlyDictionary<string, string> mapping,
        Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var accounts = await db.Accounts.Where(a => a.ArchivedAt == null).ToListAsync(ct);
        var bySnow = new Lookup<SharedAccount>(a => a.ServicenowAccountId?.Trim() ?? "");
        var byName = new Lookup<SharedAccount>(a => a.Name.Trim());
        accounts.ForEach(a => { bySnow.Add(a); byName.Add(a); });

        // Everything a cell can name, by id: for matching cells and for showing a change by name
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var mapped = mapping.Values.Select(k => type.Fields.First(f => f.Key == k)).ToList();
        var lookups = mapped.Select(f => f.Lookup).OfType<string>().ToHashSet();
        var users = new List<SharedUser>();
        var assignable = new List<SharedUser>();
        if (lookups.Contains(UserLookup))
        {
            users = await db.Users.AsNoTracking().ToListAsync(ct);
            users.ForEach(u => names[u.Id] = u.FullName);
            users = users.Where(u => u.ArchivedAt == null).ToList();
            assignable = users.Where(u => u.IsActive && u.CanBeAssigned).ToList();
        }
        // The account rules check the platform location against the platform, so a customer import always knows both
        if (type.Key == "customers") lookups.UnionWith(["Platform", "PlatformLocation"]);
        var categories = lookups.Except([UserLookup, ProductLookup, ProjectLookup, CsvLookup, ContactLookup]).ToList();
        var catalog = await db.LookupCatalog.AsNoTracking().Where(l => categories.Contains(l.Category)).ToListAsync(ct);
        catalog.ForEach(l => names[l.Id] = l.DisplayName);
        var products = new List<SharedProduct>();
        if (type.Key == "products")
        {
            products = await db.Products.AsNoTracking().ToListAsync(ct);
            products.ForEach(p => names[p.Id] = p.ProductName);
        }
        // Projects that need a SOW are held before anything is read, so its rules hold until this is saved (SowRules)
        if (type.Key is "consultancy" or "tasks" && db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync("SELECT 1 FROM samsync.consultancy_projects WHERE sow_required AND archived_at IS NULL FOR UPDATE", ct);
        var projects = new Lookup<SamConsultancyProject>(p => $"{p.AccountId}|{p.ProjectName.Trim()}");
        if (type.Key is "consultancy" or "tasks")
            (await db.ConsultancyProjects.Where(p => p.ArchivedAt == null).ToListAsync(ct)).ForEach(p => { projects.Add(p); names[p.Id] = p.ProjectName; });
        var accountContacts = new Lookup<SharedContact>(c => c.AccountId.ToString());
        if (type.Key == "surveys")
            (await db.Contacts.AsNoTracking().Where(c => c.ArchivedAt == null).ToListAsync(ct)).ForEach(c => { accountContacts.Add(c); names[c.Id] = c.FullName; });
        var profiles = type.Key == "customers" ? await db.AccountProfiles.ToDictionaryAsync(p => p.AccountId, ct) : [];
        var platformRows = type.Key == "customers"
            ? (await db.AccountPlatforms.AsNoTracking().Where(x => !x.IsMain).ToListAsync(ct)).ToLookup(x => x.AccountId, x => (x.Platform, Location: x.Location ?? ""))
            : null;
        var platformChanges = new List<PlatformRows>();
        // Issue #488: the dropdown lists. A new value is added to the context, so it's saved with the rows or not at all
        var offered = (await OptionLists.OfferedAsync(db, ct)).ToDictionary(l => l.Key, l => l.Value.ToList());
        var listCategories = mapped.Select(f => f.List).OfType<string>().ToList();
        var listRows = await db.LookupCatalog.Where(l => listCategories.Contains(l.Category)).ToListAsync(ct);
        var newListValues = new List<string>();

        Func<Dictionary<string, string>, (object? Existing, string Key, string? Error)> match;
        Func<Dictionary<string, string>, Guid, object> create;
        switch (type.Key)
        {
            case "customers":
                match = cells => FindAccount(cells.GetValueOrDefault("serviceNowId"), cells.GetValueOrDefault("name"), out var a) is { } err
                    ? (null, "", err) : (a, a?.Id.ToString() ?? $"new:{cells.GetValueOrDefault("serviceNowId")}|{cells.GetValueOrDefault("name")}", null);
                create = (_, _) => new SharedAccount { Id = Guid.NewGuid(), CreatedAt = now, CreatedByUserId = actorId };
                break;
            case "contacts":
            {
                var contacts = await db.Contacts.Where(c => c.ArchivedAt == null).ToListAsync(ct);
                var byEmail = new Lookup<SharedContact>(c => c.Email is null ? "" : $"{c.AccountId}|{c.Email.Trim().ToLowerInvariant()}");
                var byFullName = new Lookup<SharedContact>(c => $"{c.AccountId}|{c.FullName.Trim()}");
                contacts.ForEach(c => { byEmail.Add(c); byFullName.Add(c); });
                match = cells => ChildMatch<SharedContact>(cells, accountId =>
                {
                    var email = cells.GetValueOrDefault("email")?.ToLowerInvariant();
                    var name = cells.GetValueOrDefault("fullName") ?? "";
                    var found = email is not null ? byEmail.Find($"{accountId}|{email}") : [];
                    // A contact saved without an email is still the same person
                    if (found.Count == 0) found = byFullName.Find($"{accountId}|{name}").Where(c => email is null || c.Email is null).ToList();
                    return (found, email is not null ? $"{accountId}|{email}" : $"{accountId}|{name}", null);
                });
                create = (_, accountId) => new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, AccountPermission = "User", CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
            case "consultancy":
                match = cells => ChildMatch<SamConsultancyProject>(cells, accountId =>
                {
                    var key = $"{accountId}|{cells.GetValueOrDefault("projectName")}";
                    return (projects.Find(key), key, null);
                });
                create = (_, accountId) => new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
                break;
            case "tasks":
            {
                var tasks = new Lookup<SamConsultancyTask>(t => $"{t.ProjectId}|{t.TaskName.Trim()}");
                (await db.ConsultancyTasks.Where(t => t.ArchivedAt == null).ToListAsync(ct)).ForEach(tasks.Add);
                match = cells => ChildMatch<SamConsultancyTask>(cells, accountId =>
                {
                    if (ProjectError(accountId, cells["project"]) is { } err) return ([], "", err);
                    var key = $"{projects.Find($"{accountId}|{cells["project"]}")[0].Id}|{cells.GetValueOrDefault("taskName")}";
                    return (tasks.Find(key), key, null);
                });
                create = (_, _) => new SamConsultancyTask { Id = Guid.NewGuid(), CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
            case "products":
            {
                var accountProducts = new Lookup<SharedAccountProduct>(p => $"{p.AccountId}|{p.ProductId}");
                (await db.AccountProducts.Where(p => p.ArchivedAt == null).ToListAsync(ct)).ForEach(accountProducts.Add);
                match = cells => ChildMatch<SharedAccountProduct>(cells, accountId =>
                {
                    var (product, err) = FindProduct(cells["product"]);
                    if (err is not null) return ([], "", err);
                    var key = $"{accountId}|{product!.Id}";
                    return (accountProducts.Find(key), key, null);
                });
                create = (_, accountId) => new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
            case "surveys":
            {
                var answers = new Lookup<SharedContactSurveyResponse>(r => $"{r.ContactId}|{r.SurveyType}|{r.RespondedOn:yyyy-MM-dd}");
                (await db.ContactSurveyResponses.Where(r => r.ArchivedAt == null).ToListAsync(ct)).ForEach(answers.Add);
                match = cells => ChildMatch<SharedContactSurveyResponse>(cells, accountId =>
                {
                    var (contact, err) = FindContact(accountId, cells["contact"]);
                    if (err is not null) return ([], "", err);
                    var key = $"{contact!.Id}|{cells["surveyType"]}|{Iso(cells["respondedOn"])}";
                    return (answers.Find(key), key, null);
                });
                create = (_, _) => new SharedContactSurveyResponse { Id = Guid.NewGuid(), Source = "Import", CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
            default:
            {
                var renewals = new Lookup<SharedAccountRenewal>(r => $"{r.AccountId}|{r.StartDate:yyyy-MM-dd}|{r.EndDate:yyyy-MM-dd}");
                (await db.AccountRenewals.Where(r => r.ArchivedAt == null).ToListAsync(ct)).ForEach(renewals.Add);
                match = cells => ChildMatch<SharedAccountRenewal>(cells, accountId =>
                {
                    var key = $"{accountId}|{Iso(cells.GetValueOrDefault("startDate"))}|{Iso(cells.GetValueOrDefault("endDate"))}";
                    return (renewals.Find(key), key, null);
                });
                create = (_, accountId) => new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
        }

        var results = new List<RowResult>();
        var changes = new List<BatchChange>();
        var later = new List<object>();
        var seen = new Dictionary<string, int>();
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var rowNumber = i + 2; // the header is row 1
            var cells = mapping.Where(m => sheet.Rows[i][IndexOf(sheet.Headers, m.Key)].Length > 0)
                .ToDictionary(m => m.Value, m => sheet.Rows[i][IndexOf(sheet.Headers, m.Key)]);
            if (cells.TryGetValue("surveyType", out var surveyType)) cells["surveyType"] = surveyType.Trim().ToUpperInvariant();   // nps is NPS
            var errors = new List<string>();
            foreach (var r in type.Required.Where(r => !cells.ContainsKey(r)))
                errors.Add($"{Label(type, r)} is required.");
            if (errors.Count > 0) { results.Add(new(rowNumber, "error", "", errors, new Dictionary<string, FieldChange>())); continue; }

            var (existing, key, matchError) = match(cells);
            if (matchError is not null) { results.Add(new(rowNumber, "error", key, [matchError], new Dictionary<string, FieldChange>())); continue; }
            if (seen.TryGetValue(key, out var firstRow))
            {
                results.Add(new(rowNumber, "error", key, [$"Row {firstRow} is the same record."], new Dictionary<string, FieldChange>()));
                continue;
            }
            seen[key] = rowNumber;

            var accountId = ChildAccountId(cells);
            var entity = existing ?? create(cells, accountId);
            var entry = db.Entry(entity);
            SamAccountProfile? profile = null;
            var newProfile = false;
            if (entity is SharedAccount account)
            {
                accountId = account.Id;
                newProfile = !profiles.TryGetValue(account.Id, out profile) && mapped.Any(f => f.Profile);
                if (newProfile) profile = new SamAccountProfile { AccountId = account.Id, CreatedAt = now, CreatedByUserId = actorId };
            }
            var before = existing is null ? null : Snapshot(entity, profile, names);
            var rowChanges = new Dictionary<string, FieldChange>();
            var beforeText = new Dictionary<string, string?>();
            var afterText = new Dictionary<string, string?>();
            void Set(ImportField field, object? value, string? display)
            {
                var property = db.Entry(field.Profile ? profile! : entity).Property(field.Property!);
                var old = existing is null ? null : Text(property.CurrentValue);
                if (Canon(field, old) == Canon(field, Text(value))) return;
                // db/099's (and db/108's) trigger stores the list's spelling, so "jon  smith" against a saved "Jon Smith" is no change
                if (field.Key is "accountManager" or "itxmSpecialist" && old is not null && value is string name && SameName(old, name)) return;
                // db/163: the database works these two out from the product. The saved value again is fine, a new one isn't
                if (field.Key is "managedService" or "managedServiceType")
                {
                    if (Canon(field, Text(property.CurrentValue)) != Canon(field, Text(value)))
                        errors.Add($"{field.Label} follows the customer's SAM Intelligence product, so it can't be imported. Add the product with a Customer products import.");
                    return;
                }
                rowChanges[field.Key] = new(existing is null ? null : Show(field, property.CurrentValue), display);
                beforeText[field.Key] = old;
                afterText[field.Key] = Text(value);
                property.CurrentValue = value;
            }
            // The main platform is the two profile columns; the "platforms" column, or a new main one, decides the others.
            // Returns them when they change, having recorded the change.
            async Task<(Guid, IReadOnlyCollection<(string, string)>)?> PlanPlatforms(Guid account)
            {
                string Name(Guid? id) => id is Guid g ? names.GetValueOrDefault(g, "") : "";
                var saved = platformRows![account].ToList();
                (string Platform, string Location) Main() => (Name(profile!.PlatformLookupId), Name(profile.PlatformLocationLookupId));
                var listed = new List<(string Platform, string Location)>();
                var given = cells.TryGetValue("platforms", out var cell);
                if (given)
                {
                    var platformGiven = cells.ContainsKey("platform");
                    var locationGiven = cells.ContainsKey("platformLocation");
                    var current = Main();
                    var original = db.Entry(profile!);
                    var previous = (Name((Guid?)original.Property(p => p.PlatformLookupId).OriginalValue), Name((Guid?)original.Property(p => p.PlatformLocationLookupId).OriginalValue));
                    foreach (var part in cell!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var pieces = part.Split(':', 2, StringSplitOptions.TrimEntries);
                        var platform = AccountFieldOptions.Platforms.FirstOrDefault(p => Same(p, pieces[0])) ?? pieces[0];
                        var text = pieces.Length > 1 ? pieces[1] : "";
                        var location = AccountFieldOptions.LocationsFor(platform).FirstOrDefault(l => Same(l, text)) ?? text;
                        var known = saved.Contains((platform, location)) || previous == (platform, location);
                        if (!known && !AccountFieldOptions.Platforms.Contains(platform)) errors.Add($"Platforms: {pieces[0]} isn't a platform. Use one of: {string.Join(", ", AccountFieldOptions.Platforms)}.");
                        else if (!known && location.Length > 0 && !AccountFieldOptions.LocationsFor(platform).Contains(location)) errors.Add($"Platforms: {platform} has no location {location}.");
                        else if (!listed.Contains((platform, location))) listed.Add((platform, location));
                    }
                    (string Platform, string Location)? pick = listed.Contains(current) ? current
                        : !locationGiven && listed.Any(x => x.Platform == current.Platform) ? listed.First(x => x.Platform == current.Platform)
                        : !platformGiven && !locationGiven && listed.Count > 0 ? listed[0] : null;
                    if (pick is { } main && main != current)
                    {
                        foreach (var (key, value) in new[] { ("platform", main.Platform), ("platformLocation", main.Location) })
                        {
                            var field = type.Fields.First(f => f.Key == key);
                            if (value.Length == 0) { Set(field, null, ""); continue; }
                            var (id, display, error) = await ResolveAsync(field, value, account);
                            if (error is not null) errors.Add(error);
                            else Set(field, id, display);
                        }
                    }
                }
                var now_ = Main();
                var next = (given ? listed : saved).Where(x => x != now_).ToList();
                if (next.ToHashSet().SetEquals(saved)) return null;
                var (from, to) = (PlatformText(saved), PlatformText(next));
                rowChanges["platforms"] = new(existing is null ? null : from, to);
                beforeText["platforms"] = from;
                afterText["platforms"] = to;
                return (account, next);
            }

            foreach (var field in mapped.Where(f => f.Property is not null && cells.ContainsKey(f.Key)))
            {
                var text = field.List is null ? cells[field.Key] : ListValue(field, cells[field.Key]);
                if (field.Key == "accountPermission") text = AccountItemValidation.CanonicalPermission(text) ?? text;
                if (field.Lookup is null)
                {
                    var (value, error) = Convert(db.Entry(field.Profile ? profile! : entity).Property(field.Property!).Metadata.ClrType, field.Label, text);
                    if (error is not null) errors.Add(error);
                    else Set(field, value, Text(value));
                }
                else
                {
                    var (value, display, error) = await ResolveAsync(field, text, accountId);
                    // Issue #486: only someone who can be assigned work, unless it's the person already saved
                    if (error is null && field.Lookup == UserLookup && value is Guid person && !assignable.Any(u => u.Id == person && TeamWork.Allows(u.TeamName, WorkKindOf(field.Key)))
                        && (existing is null || !Equals(db.Entry(field.Profile ? profile! : entity).Property(field.Property!).CurrentValue, person)))
                        error = $"{field.Label}: {display} can't be assigned work in Sync.";
                    if (error is not null) errors.Add(error);
                    else Set(field, value, display);
                }
            }
            if (entity is SharedAccount retiring && cells.TryGetValue("retired", out var retiredText))
            {
                var word = retiredText.ToLowerInvariant() switch { "inactive" => "yes", "active" => "no", _ => retiredText };
                var (value, error) = Convert(typeof(bool), "Retired", word);
                var reason = cells.GetValueOrDefault("retiredReason")?.Trim();
                if (string.IsNullOrEmpty(reason)) reason = DefaultRetiredReason;
                if (error is not null) errors.Add(error);
                else if (value is true && retiring.RetiredAt is null)
                {
                    if (reason.Length > MaxRetireReasonLength)
                        errors.Add($"Retired reason must be {MaxRetireReasonLength} characters or fewer.");
                    Set(type.Fields.First(f => f.Key == "retiredAt"), now, Text(now));
                    Set(type.Fields.First(f => f.Key == "retiredBy"), actorId, actorId?.ToString());
                    Set(type.Fields.First(f => f.Key == "retiredReasonSaved"), reason, reason);
                    // ORBIT reads is_active, so a retired customer shows as inactive there too
                    Set(type.Fields.First(f => f.Key == "isActive"), false, "false");
                    // The page shows these two; the hidden fields are what the batch keeps and undoes
                    rowChanges["retired"] = new(existing is null ? null : "No", "Yes");
                    rowChanges["retiredReason"] = new(null, reason);
                }
            }
            if (entity is SharedAccount && existing is not null && rowChanges.ContainsKey("accountManager"))
                Set(type.Fields.First(f => f.Key == "accountManagerSetLocallyAt"), now, Text(now));
            foreach (var person in new[] { "samSupport", "intelligenceAnalyst", "l3Escalation", "itxmSpecialist" }.Where(rowChanges.ContainsKey))
                Set(type.Fields.First(f => f.Key == $"{person}Lookup"), null, null);
            if (rowChanges.ContainsKey("itxmSpecialist")) Set(type.Fields.First(f => f.Key == "itxmSpecialistUser"), null, null);
            if (entity is SharedAccount && rowChanges.ContainsKey("deviceCount"))
            {
                Set(type.Fields.First(f => f.Key == "deviceCountSource"), null, null);
                Set(type.Fields.First(f => f.Key == "deviceCountSetAt"), now, Text(now));
            }

            (Guid, IReadOnlyCollection<(string, string)>)? extras = null;
            if (entity is SharedAccount onPlatforms && profile is not null)
                extras = await PlanPlatforms(onPlatforms.Id);

            errors.AddRange(Validate(type.Key, entity, before, profile, names, offered.ToDictionary(l => l.Key, l => (IReadOnlyList<string>)l.Value)));
            if (errors.Count == 0 && (existing is null || rowChanges.Count > 0) && await SowProblemAsync(db, entity, existing is null, ct) is { } refused)
                errors.Add(refused);
            var action = errors.Count > 0 ? "error" : existing is null ? "create" : rowChanges.Count == 0 ? "skip" : "update";
            results.Add(new(rowNumber, action, Describe(type.Key, entity, names), errors, rowChanges));
            if (action is "skip" or "error") continue;

            var updatedAtBefore = existing is null ? null : (DateTimeOffset?)entry.Property("UpdatedAt").CurrentValue;
            entry.Property("UpdatedAt").CurrentValue = now;
            entry.Property("UpdatedByUserId").CurrentValue = actorId;
            if (existing is null) db.Add(entity);
            // The same audit entry the app's Retire writes
            if (entity is SharedAccount retired && rowChanges.ContainsKey("retired"))
                db.AuditLogs.Add(RetirementAudit("AccountRetired", retired, actorId, now));
            if (profile is not null && type.Fields.Any(f => f.Profile && rowChanges.ContainsKey(f.Key)))
            {
                profile.UpdatedAt = now;
                profile.UpdatedByUserId = actorId;
                if (newProfile) later.Add(profile);
            }
            if (extras is var (platformAccount, others)) platformChanges.Add(new(platformAccount, others));
            // Issue #781: every change to a task's time taken is in the audit log, before and after
            if (entity is SamConsultancyTask timed && rowChanges.TryGetValue("timeTaken", out var time))
                db.AuditLogs.Add(new SharedAuditLog
                {
                    Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "admin", Action = "TaskUpdated", EntitySchema = "samsync", EntityTable = "consultancy_tasks",
                    EntityId = timed.Id, OccurredAt = now, DiffJson = JsonSerializer.Serialize(new { actualHours = new { from = time.From, to = time.To } }),
                });
            changes.Add(new((Guid)entry.Property("Id").CurrentValue!, action, Describe(type.Key, entity, names),
                action == "create" ? [] : beforeText, afterText, now, updatedAtBefore));
        }
        return new Plan(results, changes, later, newListValues, platformChanges);

        // The list's own spelling of a value, adding it (unsaved) when it's on neither the list nor its retired values
        string ListValue(ImportField field, string text)
        {
            var tidy = OptionLists.Tidy(text);
            var known = listRows.Where(l => l.Category == field.List).Select(l => l.DisplayName).Concat(offered[field.List!])
                .FirstOrDefault(v => string.Equals(OptionLists.Tidy(v), tidy, StringComparison.OrdinalIgnoreCase));
            if (known is not null || tidy.Length is 0 or > 200) return known ?? text;
            var rows = listRows.Where(l => l.Category == field.List).ToList();
            var item = new SamLookupItem
            {
                Id = Guid.NewGuid(), Category = field.List!, Code = $"v_{Guid.NewGuid():N}", DisplayName = tidy,
                SortOrder = rows.Count == 0 ? 10 : rows.Max(r => r.SortOrder) + 10, CreatedAt = now, UpdatedAt = now,
            };
            db.LookupCatalog.Add(item);
            listRows.Add(item);
            offered[field.List!].Add(tidy);
            newListValues.Add($"{OptionLists.All.First(l => l.Category == field.List).Label}: {tidy}");
            return tidy;
        }

        string? Show(ImportField field, object? raw) => raw switch
        {
            Guid g => names.GetValueOrDefault(g, g.ToString()),
            string s when field.Lookup == CsvLookup => string.Join(", ", CsvItems(s)),
            _ => Text(raw),
        };

        async Task<(object? Value, string? Display, string? Error)> ResolveAsync(ImportField field, string text, Guid rowAccountId)
        {
            switch (field.Lookup)
            {
                case UserLookup:
                {
                    var found = users.Where(u => SameName(u.FullName, text) || Same(u.Email, text)).ToList();
                    return found.Count switch
                    {
                        1 => (found[0].Id, found[0].FullName, null),
                        0 => (null, null, $"{field.Label}: no Sync user is called {text}. An import doesn't add people: add them as a user first, or leave the cell blank."),
                        _ => (null, null, $"{field.Label}: {found.Count} users are called {text}. Use their email."),
                    };
                }
                case ProductLookup:
                {
                    var (product, err) = FindProduct(text);
                    return err is null ? (product!.Id, product.ProductName, null) : (null, null, err);
                }
                case ProjectLookup:
                    return ProjectError(rowAccountId, text) is { } bad ? (null, null, bad) : (projects.Find($"{rowAccountId}|{text}")[0].Id, text, null);
                case ContactLookup:
                {
                    var (contact, err) = FindContact(rowAccountId, text);
                    return err is null ? (contact!.Id, contact.FullName, null) : (null, null, err);
                }
                case CsvLookup:
                {
                    var items = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    return (JsonSerializer.Serialize(items), string.Join(", ", items), null);
                }
                default:
                {
                    var found = catalog.Where(l => l.IsActive && l.Category == field.Lookup && Same(l.DisplayName, text)).ToList();
                    if (found.Count > 0) return (found[0].Id, found[0].DisplayName, null);
                    return (null, null, $"{field.Label}: {text} isn't on the {field.Label.ToLowerInvariant()} list.");
                }
            }
        }

        (SharedProduct? Product, string? Error) FindProduct(string text)
        {
            var found = products.Where(p => p.ArchivedAt == null && Same(p.ProductName, text)).ToList();
            return found.Count switch
            {
                1 => (found[0], null),
                0 => (null, $"No product called {text} is in the product catalogue."),
                _ => (null, $"{found.Count} products are called {text}."),
            };
        }

        // A contact of the row's customer, by email or name
        (SharedContact? Contact, string? Error) FindContact(Guid rowAccountId, string text)
        {
            var mine = accountContacts.Find(rowAccountId.ToString());
            var found = mine.Where(c => c.Email is not null && Same(c.Email, text)).ToList();
            if (found.Count == 0) found = mine.Where(c => SameName(c.FullName, text)).ToList();
            var customer = names.GetValueOrDefault(rowAccountId, "The customer");
            return found.Count switch
            {
                1 => (found[0], null),
                0 => (null, $"{customer} has no contact called {text}. Add the contact first."),
                _ => (null, $"{customer} has {found.Count} contacts called {text}. Use their email."),
            };
        }

        string? ProjectError(Guid rowAccountId, string text)
        {
            var found = projects.Find($"{rowAccountId}|{text}");
            var customer = names.GetValueOrDefault(rowAccountId, "The customer");
            return found.Count switch
            {
                1 => null,
                0 => $"{customer} has no consultancy project called {text}.",
                _ => $"{customer} has {found.Count} projects called {text}.",
            };
        }

        string? FindAccount(string? snowId, string? name, out SharedAccount? account)
        {
            account = null;
            if (snowId is not null)
            {
                var bySnowId = bySnow.Find(snowId);
                if (bySnowId.Count > 1) return $"{bySnowId.Count} customers have ServiceNow ID {snowId}.";
                if (bySnowId.Count == 1) { account = bySnowId[0]; return null; }
            }
            if (name is null) return null;
            var named = byName.Find(name);
            if (named.Count > 1) return $"{named.Count} customers are called {name}. Add their ServiceNow ID.";
            if (named.Count == 1 && snowId is not null && !string.IsNullOrWhiteSpace(named[0].ServicenowAccountId))
                return $"{name} already has ServiceNow ID {named[0].ServicenowAccountId}, not {snowId}.";
            account = named.Count == 1 ? named[0] : null;
            return null;
        }

        Guid ChildAccountId(Dictionary<string, string> cells) =>
            type.Key == "customers" ? Guid.Empty : (FindAccount(cells.GetValueOrDefault(CustomerSnowId.Key), cells.GetValueOrDefault(CustomerName.Key), out var a) is null ? a?.Id : null) ?? Guid.Empty;

        (object? Existing, string Key, string? Error) ChildMatch<T>(Dictionary<string, string> cells, Func<Guid, (IReadOnlyList<T> Found, string Key, string? Error)> find) where T : class
        {
            var snowId = cells.GetValueOrDefault(CustomerSnowId.Key);
            var name = cells.GetValueOrDefault(CustomerName.Key);
            if (FindAccount(snowId, name, out var account) is { } err) return (null, "", err);
            if (account is null) return (null, "", $"No customer matches {snowId ?? name}.");
            var (found, key, findError) = find(account.Id);
            if (findError is not null) return (null, key, findError);
            return found.Count > 1 ? (null, key, $"{found.Count} existing records match this row.") : (found.FirstOrDefault(), key, null);
        }
    }

    private static string PlatformText(IEnumerable<(string Platform, string Location)> rows) =>
        string.Join("; ", rows.OrderBy(x => x.Platform, StringComparer.Ordinal).ThenBy(x => x.Location, StringComparer.Ordinal)
            .Select(x => x.Location.Length == 0 ? x.Platform : $"{x.Platform}:{x.Location}"));

    private static (string Platform, string Location)[] PlatformPairs(string? text) =>
        (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => part.Split(':', 2)).Select(p => (p[0], p.Length > 1 ? p[1] : "")).ToArray();

    private static SharedAuditLog RetirementAudit(string action, SharedAccount account, Guid? actorId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        ActorUserId = actorId,
        SourceApp = "admin",
        Action = action,
        EntitySchema = "shared",
        EntityTable = "accounts",
        EntityId = account.Id,
        DiffJson = JsonSerializer.Serialize(new { data = new { account.Name, Reason = action == "AccountRetired" ? account.RetiredReason : null } }, Json),
        OccurredAt = now,
    };

    private static int IndexOf(IReadOnlyList<string> headers, string header) => headers.ToList().IndexOf(header);

    private static string? Iso(string? text) => text is null ? null : ParseDate(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Describe(string type, object entity, IReadOnlyDictionary<Guid, string> names)
    {
        string Name(Guid? id) => id is Guid g ? names.GetValueOrDefault(g, "") : "";
        return entity switch
        {
            SharedAccount a => a.Name,
            SharedContact c => $"{Name(c.AccountId)}: {c.FullName}",
            SamConsultancyProject p => $"{Name(p.AccountId)}: {p.ProjectName}",
            SamConsultancyTask t => $"{Name(t.ProjectId)}: {t.TaskName}",
            SharedAccountProduct p => $"{Name(p.AccountId)}: {Name(p.ProductId)}",
            SharedAccountRenewal r => $"{Name(r.AccountId)}: {r.StartDate:yyyy-MM-dd} to {r.EndDate:yyyy-MM-dd}",
            SharedContactSurveyResponse s => $"{Name(s.ContactId)}: {s.SurveyType} {s.RespondedOn:yyyy-MM-dd}",
            _ => type,
        };
    }

    // ---------------------------------------------------------------- SAMSync's own rules

    private static Account ToAccount(SharedAccount a, SamAccountProfile? p, IReadOnlyDictionary<Guid, string> names)
    {
        string Name(Guid? id) => id is Guid g ? names.GetValueOrDefault(g, "") : "";
        return new()
        {
            Id = a.Id.ToString(), Name = a.Name, ServiceNowId = a.ServicenowAccountId, AccountManager = a.AccountManager ?? "", BillingSchedule = a.BillingSchedule ?? "",
            CustomerType = p?.CustomerType ?? "Platform", Platform = Name(p?.PlatformLookupId), PlatformLocation = Name(p?.PlatformLocationLookupId),
            IsManagedService = p?.IsManagedService ?? false, ManagedServiceType = p?.ManagedServiceType,
        };
    }

    private static AccountContact ToContact(SharedContact c) => new()
    {
        AccountId = c.AccountId == Guid.Empty ? "" : c.AccountId.ToString(), FullName = c.FullName, Email = c.Email ?? "",
        ApplicationRole = c.JobRole ?? "", AccountPermission = c.AccountPermission ?? "", ApplicationUsername = c.SnowPortalUsername ?? "",
        StakeholderRole = c.StakeholderRole ?? "", Influence = c.Influence ?? "", ServiceNowId = c.ServicenowContactId,
    };

    private static AccountRenewal ToRenewal(SharedAccountRenewal r) => new()
    {
        AccountId = r.AccountId.ToString(), BillingSchedule = r.BillingSchedule ?? "", DealLength = r.DealLength ?? "", Note = r.Note ?? "",
        NextAction = r.NextAction ?? "", NextActionDue = r.NextActionDue?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "", Outcome = r.Outcome,
    };

    private static ConsultancyProject ToProject(SamConsultancyProject p) => new()
    {
        AccountId = p.AccountId == Guid.Empty ? "" : p.AccountId.ToString(), ProjectName = p.ProjectName, Status = p.StatusCode, WorkType = p.WorkTypeCode,
        CjtUserId = p.CjtUserId?.ToString() ?? "", EstimatedHours = p.EstimatedHours,
    };

    private static AccountProduct ToProduct(SharedAccountProduct p, IReadOnlyDictionary<Guid, string> names) => new()
    {
        AccountId = p.AccountId == Guid.Empty ? "" : p.AccountId.ToString(), ProductName = names.GetValueOrDefault(p.ProductId, ""),
        OrderReference = p.OrderRef ?? "", Schedule = p.Schedule ?? "", TestingNote = p.TestingNote ?? "",
    };

    /// <summary>The saved record in the form the rules read, taken before the row changes it.</summary>
    private static object? Snapshot(object entity, SamAccountProfile? profile, IReadOnlyDictionary<Guid, string> names) => entity switch
    {
        SharedAccount a => ToAccount(a, profile, names),
        SharedContact c => ToContact(c),
        SharedAccountRenewal r => ToRenewal(r),
        SamConsultancyProject p => ToProject(p),
        SamConsultancyTask t => (t.StatusCode, t.EstimatedHours, t.ActualHours),
        _ => null,
    };

    /// <summary>The checks SAMSync's own forms make (AccountsController, ContactsController, RenewalsController, the consultancy
    /// endpoints). <paramref name="before"/> is the saved record, or null for a new one.</summary>
    private static IEnumerable<string> Validate(string type, object entity, object? before, SamAccountProfile? profile, IReadOnlyDictionary<Guid, string> names,
        IReadOnlyDictionary<string, IReadOnlyList<string>> lists)
    {
        switch (entity)
        {
            case SharedAccount a:
            {
                var errors = AccountFieldOptions.Validate(ToAccount(a, profile, names), (Account?)before, lists: lists).SelectMany(e => e.Value).ToList();
                if (string.IsNullOrWhiteSpace(a.Name) && !errors.Contains("Customer name is required.")) errors.Add("Customer name is required.");
                if (profile is not null && !CustomerTypes.Contains(profile.CustomerType))
                    errors.Add($"Customer type must be one of: {string.Join(", ", CustomerTypes)}.");
                return errors;
            }
            case SharedContact c:
                return AccountItemValidation.ValidateContact(ToContact(c), (before as AccountContact)?.AccountPermission) is { } contactError ? [contactError] : [];
            case SharedAccountRenewal r:
            {
                var errors = AccountFieldOptions.ValidateRenewal(ToRenewal(r), (AccountRenewal?)before, lists: lists).SelectMany(e => e.Value).ToList();
                if (r.EndDate < r.StartDate) errors.Add("End date can't be before the start date.");
                return errors;
            }
            case SamConsultancyProject p:
                return AccountFieldOptions.ValidateProject(ToProject(p), (ConsultancyProject?)before).SelectMany(e => e.Value);
            case SamConsultancyTask t:
            {
                var saved = before as (string Status, decimal Hours, decimal? Taken)?;
                return new[] {
                    t.StatusCode != saved?.Status && !TaskStatuses.Contains(t.StatusCode) ? $"Status must be one of: {string.Join(", ", TaskStatuses)}." : null,
                    t.EstimatedHours != saved?.Hours && t.EstimatedHours is < 0 or > ProjectTemplateTask.MaxHours ? $"Hours must be from 0 to {ProjectTemplateTask.MaxHours}." : null,
                    t.ActualHours != saved?.Taken && t.ActualHours is < 0 or > ProjectTime.MostTaken ? ProjectTime.TakenRange : null,
                }.OfType<string>();
            }
            case SharedAccountProduct p:
                return AccountItemValidation.ValidateProduct(ToProduct(p, names)) is { } productError ? [productError] : [];
            case SharedContactSurveyResponse s:
                return new[] { SharedContactSurveyResponse.ScoreError(s.SurveyType, s.Score),
                    s.RespondedOn > LondonClock.Today() ? "Answered on can't be in the future." : null }.OfType<string>();
            default:
                return [$"Unknown record type {type}."];
        }
    }

    /// <summary>What the SOW's rules refuse about a changed project or task (SowRules). Also puts a new task in its place.</summary>
    private static async Task<string?> SowProblemAsync(SamSyncDbContext db, object entity, bool added, CancellationToken ct)
    {
        var entry = db.Entry(entity);
        T Was<T>(string property) => (T)entry.Property(property).OriginalValue!;
        if (entity is SamConsultancyProject project && !added && project.SowRequired)
            return SowRules.ProjectStatusProblem(project, await SowRules.LinesAsync(db, project.Id, ct), Was<string>(nameof(project.StatusCode)), project.StatusCode);
        if (entity is not SamConsultancyTask { ProjectId: Guid projectId } task) return null;
        var before = added ? null : new SowTaskBefore(Was<string>(nameof(task.StatusCode)), Was<DateTimeOffset?>(nameof(task.BookedAt)), Was<Guid?>(nameof(task.AssignedUserId)));
        var of = await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        // Completing without a time taken is allowed here: an import is history. The planned time is still fixed
        if (!added && ProjectTime.PlanFixed(of, task.SowKey) && task.EstimatedHours != Was<decimal>(nameof(task.EstimatedHours))) return ProjectTime.PlanIsFixed;
        try
        {
            await SowRules.CheckTaskAsync(db, of, task, before, ct);
            return null;
        }
        catch (SowRefusedException e)
        {
            return e.Message;
        }
    }

    // ---------------------------------------------------------------- undo

    /// <summary>
    /// Archives what a batch created and puts back what it changed, unless any of those records changed since. Returns the
    /// records that did, and changes nothing then.
    /// </summary>
    public static async Task<(IReadOnlyList<string> Conflicts, IReadOnlyList<PlatformRows> Platforms)> UndoAsync(SamSyncDbContext db, RecordType type, IReadOnlyList<BatchChange> changes,
        Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var ids = changes.Select(c => c.Id).ToList();
        List<object> loaded = type.Key switch
        {
            "customers" => [.. await db.Accounts.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "contacts" => [.. await db.Contacts.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "consultancy" => [.. await db.ConsultancyProjects.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "tasks" => [.. await db.ConsultancyTasks.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "products" => [.. await db.AccountProducts.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "surveys" => [.. await db.ContactSurveyResponses.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            _ => [.. await db.AccountRenewals.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
        };
        var byId = loaded.ToDictionary(e => (Guid)db.Entry(e).Property("Id").CurrentValue!);
        var profiles = type.Key == "customers" ? await db.AccountProfiles.Where(p => ids.Contains(p.AccountId)).ToDictionaryAsync(p => p.AccountId, ct) : [];
        // A profile field of a record whose profile is gone has nothing to compare or put back
        Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry? Property(Guid id, ImportField field) =>
            field.Profile ? (profiles.TryGetValue(id, out var p) ? db.Entry(p).Property(field.Property!) : null) : db.Entry(byId[id]).Property(field.Property!);

        var platformRows = type.Key == "customers"
            ? (await db.AccountPlatforms.AsNoTracking().Where(x => ids.Contains(x.AccountId) && !x.IsMain).ToListAsync(ct)).ToLookup(x => x.AccountId, x => (x.Platform, x.Location ?? ""))
            : null;
        var platforms = new List<PlatformRows>();
        var conflicts = new List<string>();
        foreach (var change in changes)
        {
            if (!byId.TryGetValue(change.Id, out var entity)) { conflicts.Add($"{change.Key} (deleted)"); continue; }
            var entry = db.Entry(entity);
            var fields = type.Fields.Where(f => change.After.ContainsKey(f.Key)).ToList();
            var changed = (DateTimeOffset)entry.Property("UpdatedAt").CurrentValue! != change.UpdatedAt
                || entry.Property("ArchivedAt").CurrentValue is not null
                || (change.After.TryGetValue("platforms", out var set) && PlatformText(platformRows![change.Id]) != set)
                || fields.Where(f => f.Key != "platforms").Any(f => Property(change.Id, f) is not { } p ? change.Action == "update" : Canon(f, Text(p.CurrentValue)) != Canon(f, change.After[f.Key]));
            if (changed) conflicts.Add(change.Key);
        }
        if (conflicts.Count > 0) return (conflicts, platforms);

        foreach (var change in changes)
        {
            var entry = db.Entry(byId[change.Id]);
            if (change.Action == "create")
            {
                entry.Property("ArchivedAt").CurrentValue = now;
                entry.Property("UpdatedAt").CurrentValue = now;
                entry.Property("UpdatedByUserId").CurrentValue = actorId;
                continue;
            }
            if (change.Before.TryGetValue("platforms", out var others)) platforms.Add(new(change.Id, PlatformPairs(others)));
            foreach (var field in type.Fields.Where(f => f.Key != "platforms" && change.Before.ContainsKey(f.Key)))
            {
                var property = Property(change.Id, field)!;
                property.CurrentValue = FromText(property.Metadata.ClrType, change.Before[field.Key]);
            }
            if (change.Before.ContainsKey("retiredAt"))
                db.AuditLogs.Add(RetirementAudit("AccountReinstated", (SharedAccount)byId[change.Id], actorId, now));
            if (profiles.TryGetValue(change.Id, out var profile) && type.Fields.Any(f => f.Profile && change.Before.ContainsKey(f.Key)))
            {
                profile.UpdatedAt = now;
                profile.UpdatedByUserId = actorId;
            }
            // The record is as it was before, stamp included, so an earlier batch that touched it can still be undone.
            // The audit log keeps the undo.
            entry.Property("UpdatedAt").CurrentValue = change.UpdatedAtBefore ?? now;
        }
        return ([], platforms);
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
