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
/// Issue #403: reads a CSV or .xlsx file of customers, contacts, consultancy projects or renewals, matches each row to an
/// existing record, checks it with SAMSync's own rules (AccountFieldOptions, AccountItemValidation) and writes it.
/// A blank cell leaves the field as it is.
/// </summary>
public static class BulkImport
{
    public const long MaxFileBytes = 5_000_000;
    public const int MaxRows = 5_000;
    private const int MaxColumns = 100;
    private const int MaxTextLength = 2_000;
    // numeric(12,2) in samsync.consultancy_projects
    private const decimal MaxMoney = 9_999_999_999.99m;
    public const string MappingsSettingKey = "bulk_import.mappings";

    public sealed class ImportFileException(string message) : Exception(message);

    public sealed record Sheet(IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows);

    /// <summary>Property is the entity property the field writes, or null for the customer a row belongs to.</summary>
    public sealed record ImportField(string Key, string Label, string? Property, string[] Aliases, bool Hidden = false);

    public sealed record RecordType(string Key, string Label, Type Entity, string Schema, string Table, ImportField[] Fields, string[] Required);

    public sealed record FieldChange(string? From, string? To);

    public sealed record RowResult(int Row, string Action, string Key, IReadOnlyList<string> Errors, IReadOnlyDictionary<string, FieldChange> Changes);

    /// <summary>One record a batch created or changed. Before holds the old values of the changed fields; empty for a created record.
    /// UpdatedAt is the stamp the batch gave it, UpdatedAtBefore the one it had (null when created).</summary>
    public sealed record BatchChange(Guid Id, string Action, string Key, Dictionary<string, string?> Before, Dictionary<string, string?> After,
        DateTimeOffset UpdatedAt, DateTimeOffset? UpdatedAtBefore);

    public sealed record Plan(IReadOnlyList<RowResult> Rows, IReadOnlyList<BatchChange> Changes)
    {
        public bool HasErrors => Rows.Any(r => r.Errors.Count > 0);
        public int Count(string action) => Rows.Count(r => r.Action == action);
    }

    private static ImportField F(string key, string label, string? property, params string[] aliases) => new(key, label, property, aliases);

    private static readonly ImportField CustomerName = F("customer", "Customer", null, "customer name", "account", "account name", "company");
    private static readonly ImportField CustomerSnowId = F("customerServiceNowId", "Customer ServiceNow ID", null, "account servicenow id", "servicenow account id", "account sys id");

    public static readonly IReadOnlyList<RecordType> RecordTypes =
    [
        new("customers", "Customers", typeof(SharedAccount), "shared", "accounts",
        [
            F("serviceNowId", "ServiceNow account ID", nameof(SharedAccount.ServicenowAccountId), "servicenow id", "sys id", "account id", "snow id"),
            F("name", "Name", nameof(SharedAccount.Name), "customer", "customer name", "account name", "account"),
            F("accountManager", "Account manager", nameof(SharedAccount.AccountManager), "am"),
            F("billingSchedule", "Billing schedule", nameof(SharedAccount.BillingSchedule)),
            // Set with the account manager: a hand edit wins over ServiceNow (owner decision, 22 Dec)
            new("accountManagerSetLocallyAt", "Account manager set locally", nameof(SharedAccount.AccountManagerSetLocallyAt), [], Hidden: true),
        ], []),
        new("contacts", "Contacts", typeof(SharedContact), "shared", "contacts",
        [
            CustomerName, CustomerSnowId,
            F("fullName", "Full name", nameof(SharedContact.FullName), "name", "contact", "contact name"),
            F("email", "Email", nameof(SharedContact.Email), "email address", "e-mail"),
            F("jobRole", "Application role", nameof(SharedContact.JobRole), "role", "job role", "job title"),
            F("accountPermission", "Account permission", nameof(SharedContact.AccountPermission), "permission"),
            F("portalUsername", "Application username", nameof(SharedContact.SnowPortalUsername), "username", "portal username"),
            F("stakeholderRole", "Stakeholder role", nameof(SharedContact.StakeholderRole), "stakeholder"),
            F("influence", "Influence", nameof(SharedContact.Influence)),
            F("serviceNowId", "ServiceNow contact ID", nameof(SharedContact.ServicenowContactId), "servicenow id", "sys id"),
        ], ["fullName"]),
        new("consultancy", "Consultancy projects", typeof(SamConsultancyProject), "samsync", "consultancy_projects",
        [
            CustomerName, CustomerSnowId,
            F("projectName", "Project name", nameof(SamConsultancyProject.ProjectName), "project", "name"),
            F("status", "Status", nameof(SamConsultancyProject.StatusCode)),
            F("workType", "Work type", nameof(SamConsultancyProject.WorkTypeCode), "type"),
            F("estimatedHours", "Estimated hours", nameof(SamConsultancyProject.EstimatedHours), "hours"),
            F("chargeable", "Chargeable", nameof(SamConsultancyProject.IsChargeable)),
            F("invoiced", "Invoiced", nameof(SamConsultancyProject.IsInvoiced)),
            F("revenue", "Revenue", nameof(SamConsultancyProject.Revenue)),
            F("grossProfit", "Gross profit", nameof(SamConsultancyProject.GrossProfit), "gp"),
            F("orderRef", "Order reference", nameof(SamConsultancyProject.OrderRef), "order ref", "order"),
            F("poRef", "PO reference", nameof(SamConsultancyProject.PoRef), "po", "po ref", "purchase order"),
            F("sowName", "SOW name", nameof(SamConsultancyProject.SowName), "sow", "statement of work"),
            F("bookedDate", "Booked date", nameof(SamConsultancyProject.BookedAt), "booked"),
            F("description", "Description", nameof(SamConsultancyProject.Description)),
        ], ["projectName"]),
        new("renewals", "Renewals", typeof(SharedAccountRenewal), "shared", "account_renewals",
        [
            CustomerName, CustomerSnowId,
            F("startDate", "Start date", nameof(SharedAccountRenewal.StartDate), "start"),
            F("endDate", "End date", nameof(SharedAccountRenewal.EndDate), "end", "renewal date"),
            F("billingSchedule", "Billing schedule", nameof(SharedAccountRenewal.BillingSchedule)),
            F("dealLength", "Deal length", nameof(SharedAccountRenewal.DealLength)),
            F("licenseCount", "Licence count", nameof(SharedAccountRenewal.LicenseCount), "license count", "licences", "licenses"),
            F("noticeServed", "Notice served", nameof(SharedAccountRenewal.IsNoticeServed)),
            F("note", "Note", nameof(SharedAccountRenewal.Note), "notes"),
            F("nextAction", "Next action", nameof(SharedAccountRenewal.NextAction)),
            F("nextActionDue", "Next action due", nameof(SharedAccountRenewal.NextActionDue)),
            F("outcome", "Outcome", nameof(SharedAccountRenewal.Outcome)),
        ], ["startDate", "endDate"]),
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

    /// <summary>File column to field key, for each column whose header is a field's key, label or another usual name.</summary>
    public static Dictionary<string, string> AutoMap(RecordType type, IEnumerable<string> headers)
    {
        var map = new Dictionary<string, string>();
        foreach (var header in headers)
        {
            var h = Normalize(header);
            var field = type.Fields.Where(f => !f.Hidden && !map.ContainsValue(f.Key))
                .FirstOrDefault(f => Normalize(f.Key) == h || Normalize(f.Label) == h || f.Aliases.Any(a => Normalize(a) == h));
            if (field is not null && h.Length > 0) map[header] = field.Key;
        }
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

    /// <summary>
    /// Works out what each row does. The context is left holding the creates and changes (nothing is saved), so the
    /// caller either throws it away (dry run) or saves it with the batch.
    /// </summary>
    public static async Task<Plan> PlanAsync(PlatformDbContext db, RecordType type, Sheet sheet, IReadOnlyDictionary<string, string> mapping,
        Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var accounts = await db.Accounts.Where(a => a.ArchivedAt == null).ToListAsync(ct);
        var bySnow = new Lookup<SharedAccount>(a => a.ServicenowAccountId?.Trim() ?? "");
        var byName = new Lookup<SharedAccount>(a => a.Name.Trim());
        accounts.ForEach(a => { bySnow.Add(a); byName.Add(a); });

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
                match = cells => ChildMatch(cells, accountId =>
                {
                    var email = cells.GetValueOrDefault("email")?.ToLowerInvariant();
                    var name = cells.GetValueOrDefault("fullName") ?? "";
                    var found = email is not null ? byEmail.Find($"{accountId}|{email}") : [];
                    // A contact saved without an email is still the same person
                    if (found.Count == 0) found = byFullName.Find($"{accountId}|{name}").Where(c => email is null || c.Email is null).ToList();
                    return (found, email is not null ? $"{accountId}|{email}" : $"{accountId}|{name}");
                });
                create = (_, accountId) => new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, AccountPermission = "User", CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
            case "consultancy":
            {
                var projects = new Lookup<SamConsultancyProject>(p => $"{p.AccountId}|{p.ProjectName.Trim()}");
                (await db.ConsultancyProjects.Where(p => p.ArchivedAt == null).ToListAsync(ct)).ForEach(projects.Add);
                match = cells => ChildMatch(cells, accountId =>
                {
                    var key = $"{accountId}|{cells.GetValueOrDefault("projectName")}";
                    return (projects.Find(key), key);
                });
                create = (_, accountId) => new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
            default:
            {
                var renewals = new Lookup<SharedAccountRenewal>(r => $"{r.AccountId}|{r.StartDate:yyyy-MM-dd}|{r.EndDate:yyyy-MM-dd}");
                (await db.AccountRenewals.Where(r => r.ArchivedAt == null).ToListAsync(ct)).ForEach(renewals.Add);
                match = cells => ChildMatch(cells, accountId =>
                {
                    var key = $"{accountId}|{Iso(cells.GetValueOrDefault("startDate"))}|{Iso(cells.GetValueOrDefault("endDate"))}";
                    return (renewals.Find(key), key);
                });
                create = (_, accountId) => new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
                break;
            }
        }

        var results = new List<RowResult>();
        var changes = new List<BatchChange>();
        var seen = new Dictionary<string, int>();
        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var rowNumber = i + 2; // the header is row 1
            var cells = mapping.Where(m => sheet.Rows[i][IndexOf(sheet.Headers, m.Key)].Length > 0)
                .ToDictionary(m => m.Value, m => sheet.Rows[i][IndexOf(sheet.Headers, m.Key)]);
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

            var entity = existing ?? create(cells, ChildAccountId(cells));
            var entry = db.Entry(entity);
            var before = existing is null ? null : type.Key switch
            {
                "customers" => ToAccount((SharedAccount)entity),
                "contacts" => ToContact((SharedContact)entity),
                "renewals" => (object)ToRenewal((SharedAccountRenewal)entity),
                _ => null,
            };
            var rowChanges = new Dictionary<string, FieldChange>();
            var beforeText = new Dictionary<string, string?>();
            var afterText = new Dictionary<string, string?>();
            foreach (var field in type.Fields.Where(f => f.Property is not null && cells.ContainsKey(f.Key)))
            {
                var property = entry.Property(field.Property!);
                var (value, error) = Convert(property.Metadata.ClrType, field.Label, cells[field.Key]);
                if (error is not null) { errors.Add(error); continue; }
                var old = existing is null ? null : Text(property.CurrentValue);
                if (old == Text(value)) continue;
                property.CurrentValue = value;
                rowChanges[field.Key] = new(old, Text(value));
            }
            if (type.Key == "customers" && existing is not null && rowChanges.ContainsKey("accountManager"))
            {
                var stamp = entry.Property(nameof(SharedAccount.AccountManagerSetLocallyAt));
                rowChanges["accountManagerSetLocallyAt"] = new(Text(stamp.CurrentValue), Text(now));
                stamp.CurrentValue = now;
            }

            errors.AddRange(Validate(type.Key, entity, before));
            var action = errors.Count > 0 ? "error" : existing is null ? "create" : rowChanges.Count == 0 ? "skip" : "update";
            results.Add(new(rowNumber, action, Describe(type.Key, entity, accounts), errors, rowChanges));
            if (action is "skip" or "error") continue;

            var updatedAtBefore = existing is null ? null : (DateTimeOffset?)entry.Property("UpdatedAt").CurrentValue;
            entry.Property("UpdatedAt").CurrentValue = now;
            entry.Property("UpdatedByUserId").CurrentValue = actorId;
            if (existing is null) db.Add(entity);
            foreach (var (k, c) in rowChanges) { beforeText[k] = c.From; afterText[k] = c.To; }
            changes.Add(new((Guid)entry.Property("Id").CurrentValue!, action, Describe(type.Key, entity, accounts),
                action == "create" ? [] : beforeText, afterText, now, updatedAtBefore));
        }
        return new Plan(results, changes);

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

        (object? Existing, string Key, string? Error) ChildMatch<T>(Dictionary<string, string> cells, Func<Guid, (IReadOnlyList<T> Found, string Key)> find) where T : class
        {
            var snowId = cells.GetValueOrDefault(CustomerSnowId.Key);
            var name = cells.GetValueOrDefault(CustomerName.Key);
            if (FindAccount(snowId, name, out var account) is { } err) return (null, "", err);
            if (account is null) return (null, "", $"No customer matches {snowId ?? name}.");
            var (found, key) = find(account.Id);
            return found.Count > 1 ? (null, key, $"{found.Count} existing records match this row.") : (found.FirstOrDefault(), key, null);
        }
    }

    private static int IndexOf(IReadOnlyList<string> headers, string header) => headers.ToList().IndexOf(header);

    private static string? Iso(string? text) => text is null ? null : ParseDate(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Describe(string type, object entity, List<SharedAccount> accounts)
    {
        string Customer(Guid id) => accounts.FirstOrDefault(a => a.Id == id)?.Name ?? "";
        return entity switch
        {
            SharedAccount a => a.Name,
            SharedContact c => $"{Customer(c.AccountId)}: {c.FullName}",
            SamConsultancyProject p => $"{Customer(p.AccountId)}: {p.ProjectName}",
            SharedAccountRenewal r => $"{Customer(r.AccountId)}: {r.StartDate:yyyy-MM-dd} to {r.EndDate:yyyy-MM-dd}",
            _ => type,
        };
    }

    // ---------------------------------------------------------------- SAMSync's own rules

    private static Account ToAccount(SharedAccount a) => new() { Id = a.Id.ToString(), Name = a.Name, ServiceNowId = a.ServicenowAccountId, AccountManager = a.AccountManager ?? "", BillingSchedule = a.BillingSchedule ?? "" };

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

    /// <summary>The checks SAMSync's own forms make (AccountsController, ContactsController, RenewalsController).
    /// <paramref name="before"/> is the saved record, or null for a new one.</summary>
    private static IEnumerable<string> Validate(string type, object entity, object? before)
    {
        switch (entity)
        {
            case SharedAccount a:
            {
                var errors = AccountFieldOptions.Validate(ToAccount(a), (Account?)before).SelectMany(e => e.Value).ToList();
                if (string.IsNullOrWhiteSpace(a.Name)) errors.Add("Account name is required.");
                return errors;
            }
            case SharedContact c:
                return AccountItemValidation.ValidateContact(ToContact(c)) is { } contactError ? [contactError] : [];
            case SharedAccountRenewal r:
            {
                var errors = AccountFieldOptions.ValidateRenewal(ToRenewal(r), (AccountRenewal?)before).SelectMany(e => e.Value).ToList();
                if (r.EndDate < r.StartDate) errors.Add("End date can't be before the start date.");
                return errors;
            }
            case SamConsultancyProject p:
                // SAMSync's project form has no rules beyond these columns' types, which reading the cells checked
                return string.IsNullOrWhiteSpace(p.ProjectName) ? ["Project name is required."] : [];
            default:
                return [$"Unknown record type {type}."];
        }
    }

    // ---------------------------------------------------------------- undo

    /// <summary>
    /// Archives what a batch created and puts back what it changed, unless any of those records changed since. Returns the
    /// records that did, and changes nothing then.
    /// </summary>
    public static async Task<IReadOnlyList<string>> UndoAsync(PlatformDbContext db, RecordType type, IReadOnlyList<BatchChange> changes,
        Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var ids = changes.Select(c => c.Id).ToList();
        List<object> loaded = type.Key switch
        {
            "customers" => [.. await db.Accounts.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "contacts" => [.. await db.Contacts.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            "consultancy" => [.. await db.ConsultancyProjects.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
            _ => [.. await db.AccountRenewals.Where(x => ids.Contains(x.Id)).ToListAsync(ct)],
        };
        var byId = loaded.ToDictionary(e => (Guid)db.Entry(e).Property("Id").CurrentValue!);
        var conflicts = new List<string>();
        foreach (var change in changes)
        {
            if (!byId.TryGetValue(change.Id, out var entity)) { conflicts.Add($"{change.Key} (deleted)"); continue; }
            var entry = db.Entry(entity);
            var fields = type.Fields.Where(f => change.After.ContainsKey(f.Key)).ToList();
            var changed = (DateTimeOffset)entry.Property("UpdatedAt").CurrentValue! != change.UpdatedAt
                || entry.Property("ArchivedAt").CurrentValue is not null
                || fields.Any(f => Text(entry.Property(f.Property!).CurrentValue) != change.After[f.Key]);
            if (changed) conflicts.Add(change.Key);
        }
        if (conflicts.Count > 0) return conflicts;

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
            foreach (var field in type.Fields.Where(f => change.Before.ContainsKey(f.Key)))
            {
                var property = entry.Property(field.Property!);
                property.CurrentValue = FromText(property.Metadata.ClrType, change.Before[field.Key]);
            }
            // The record is as it was before, stamp included, so an earlier batch that touched it can still be undone.
            // The audit log keeps the undo.
            entry.Property("UpdatedAt").CurrentValue = change.UpdatedAtBefore ?? now;
        }
        return [];
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
