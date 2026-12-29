using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace SamSyncOrbit.SharedData;

/// <summary>One data set's rule: whether the nightly job changes it, and how many days old a record must be.</summary>
public sealed record RetentionRule(bool Enabled, int Days);

/// <summary>
/// A data set of the retention schedule. The records due are <c>SELECT x.id FROM {Table} x WHERE {Pending} AND {Due}</c>
/// (@cutoff is now minus the days), never on an account under legal hold. <see cref="Apply"/> changes the given ids and is
/// safe to run again on the same ones.
/// </summary>
public sealed record RetentionDataSet(
    string Key, string Label, string Action, int DefaultDays,
    string Table, string Pending, string Due, string? AccountOf,
    Func<DbContext, Guid[], CancellationToken, Task> Apply);

/// <summary>
/// Issue #580: the data retention schedule and the anonymisers, in one place for the nightly job (automation engine), the
/// Preview (Admin console) and the manual actions (Sync's contact and account actions, the Admin console's staff action).
/// Anonymise removes what identifies a person and keeps the non-personal facts (account, dates, scores, counts, hours,
/// status, priority, category) so reports keep working. Rows are deleted only where nothing statistical is left.
/// Every switch is off until an Admin turns it on (legal hasn't confirmed the periods; anonymising can't be undone).
/// Raw SQL (Npgsql) on purpose: the same statements run on the live and demo databases under each app's own login (db/140).
/// </summary>
public static class Retention
{
    public const string SettingsKey = "retention_settings", JobKey = "retention.nightly", AuditAction = "RetentionRun";
    public const string Removed = "[removed under retention]", RemovedContact = "Removed contact", FormerStaff = "Former staff member";
    public const int MinDays = 30, MaxDays = 3650;
    private const int Chunk = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // What the audit log keeps of a row once its details are stripped: only what the app itself reads back later
    private const string StrippedAudit = """
        CASE x.action
            WHEN 'MailingListExported' THEN jsonb_build_object('data', jsonb_strip_nulls(jsonb_build_object('contactIds', x.diff_json -> 'data' -> 'contactIds')))
            WHEN 'StakeholderAlertSent' THEN jsonb_strip_nulls(jsonb_build_object('reason', x.diff_json -> 'reason', 'since', x.diff_json -> 'since'))
            WHEN 'RetentionRun' THEN x.diff_json
            ELSE '{}'::jsonb
        END
        """;

    public static readonly RetentionDataSet[] DataSets =
    [
        new("contacts_inactive", "Contacts no longer at the customer", "Anonymise: name becomes \"Removed contact\"; email, job title, portal user name and reports-to are cleared; opt-out kept as a hash. Counted from when the contact was archived.",
            730, "shared.contacts", "x.anonymised_at IS NULL", "x.archived_at < @cutoff", "x.account_id", AnonymiseContactsAsync),
        new("contacts_left", "Contacts of customers that have left", "Anonymise every contact of the customer, as above. Counted from when the customer was retired.",
            2190, "shared.contacts", "x.anonymised_at IS NULL",
            "EXISTS (SELECT 1 FROM shared.accounts a WHERE a.id = x.account_id AND a.retired_at < @cutoff)", "x.account_id", AnonymiseContactsAsync),
        new("survey_answers", "Survey answers", "Anonymise: the comment and the link to the contact go; score, type, day and customer stay. Counted from the day answered.",
            1095, "shared.contact_survey_responses", "(x.contact_id IS NOT NULL OR x.comment IS NOT NULL)", "x.responded_on < @cutoff::date",
            "coalesce(x.account_id, (SELECT c.account_id FROM shared.contacts c WHERE c.id = x.contact_id))", AnonymiseSurveyAnswersAsync),
        new("activities", "Activities and meeting notes", "Attendees, linked contacts, follow-up owner and the summary go; type, date, customer and outcome stay. Counted from the activity date.",
            2190, "samsync.account_activities",
            $"(x.attendees <> '' OR x.summary <> '{Removed}' OR x.follow_up_owner IS NOT NULL OR EXISTS (SELECT 1 FROM samsync.activity_contacts l WHERE l.activity_id = x.id))",
            "x.activity_date < @cutoff::date", "x.account_id", AnonymiseActivitiesAsync),
        new("meetings", "Calendar meetings", "Attendees, notes and the join link go; title, type, date, status and customer stay. Counted from the meeting date.",
            2190, "samsync.calendar_events", "(x.attendees <> '' OR x.notes <> '' OR x.join_url IS NOT NULL)", "x.scheduled_date < @cutoff::date", "x.account_id", AnonymiseMeetingsAsync),
        new("cases", "Cases and case summaries", $"The AI summary is deleted; description, short description, close notes, comments and their attachments become \"{Removed}\"; customer reference and contact go. Number, dates, priority, category, status, account and raised-via stay. Counted from when the case closed.",
            2190, "shared.cases", "x.anonymised_at IS NULL", "NOT x.is_active AND coalesce(x.closed_at, x.resolved_at) < @cutoff", "x.account_id", AnonymiseCasesAsync),
        new("readings", "Platform readings", "Daily readings older than this are thinned to the last one of each month. Licence positions are kept.",
            395, "orbit.account_metrics_daily", "true",
            """
            x.metric_date < @cutoff::date AND EXISTS (SELECT 1 FROM orbit.account_metrics_daily n
                WHERE n.account_id = x.account_id AND n.source_platform = x.source_platform AND n.metric_date > x.metric_date
                  AND n.metric_date < @cutoff::date AND date_trunc('month', n.metric_date) = date_trunc('month', x.metric_date))
            """, "x.account_id", (db, ids, ct) => DeleteAsync(db, "orbit.account_metrics_daily", ids, ct)),
        new("staff", "Staff accounts", $"Anonymise: name becomes \"{FormerStaff}\", email is replaced, sign-in, password links, sessions and preferences go. The user id stays so history still shows them. Counted from when they were deactivated.",
            365, "shared.users", "x.anonymised_at IS NULL AND NOT x.is_active", "coalesce(x.archived_at, x.updated_at) < @cutoff", null, AnonymiseUsersAsync),
        new("access_requests", "Access requests", "Deleted. Counted from when they were approved or declined.",
            90, "shared.access_requests", "x.status <> 'Pending'", "coalesce(x.reviewed_at, x.updated_at) < @cutoff", null, (db, ids, ct) => DeleteAsync(db, "shared.access_requests", ids, ct)),
        new("time_entry_notes", "Time entry notes", "The note is cleared; hours, date, person and customer stay. Counted from the entry date.",
            2190, "samsync.time_entries", "x.note IS NOT NULL", "x.entry_date < @cutoff::date", "x.account_id", ClearTimeEntryNotesAsync),
        new("audit_details", "Audit log details", "The before and after values are stripped; who, what, when and which record stay.",
            730, "shared.audit_log", $"x.diff_json IS DISTINCT FROM ({StrippedAudit})", "x.occurred_at < @cutoff", null, StripAuditAsync),
        new("audit_delete", "Audit log rows", "Deleted.",
            2555, "shared.audit_log", "true", "x.occurred_at < @cutoff", null, (db, ids, ct) => DeleteAsync(db, "shared.audit_log", ids, ct)),
        new("import_batches", "Import undo data", "The saved import (and its Undo) is deleted. Counted from when the import finished or was undone.",
            30, "platform.bulk_import_batches", "true", "coalesce(x.undone_at, x.applied_at) < @cutoff", null, (db, ids, ct) => DeleteAsync(db, "platform.bulk_import_batches", ids, ct)),
        new("password_links", "Expired password and invite links", "Deleted. Counted from when the link expired.",
            30, "shared.password_links", "true", "x.expires_at < @cutoff", null, (db, ids, ct) => DeleteAsync(db, "shared.password_links", ids, ct)),
    ];

    /// <summary>Every data set's rule; a missing or unreadable one is off with its default period.</summary>
    public static Dictionary<string, RetentionRule> ParseSettings(string? json)
    {
        Dictionary<string, RetentionRule>? saved = null;
        try { saved = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<Dictionary<string, RetentionRule>>(json, Json); }
        catch (JsonException) { }
        return DataSets.ToDictionary(d => d.Key, d => saved?.GetValueOrDefault(d.Key) is { } r && r.Days is >= MinDays and <= MaxDays ? r : new RetentionRule(false, d.DefaultDays));
    }

    public static string? Validate(IReadOnlyDictionary<string, RetentionRule>? rules)
    {
        if (rules is null || rules.Count != DataSets.Length || DataSets.Any(d => !rules.ContainsKey(d.Key)))
            return "Send a rule for every data set.";
        return DataSets.FirstOrDefault(d => rules[d.Key] is null || rules[d.Key].Days is < MinDays or > MaxDays) is { } bad
            ? $"{bad.Label}: the period must be between {MinDays} and {MaxDays} days." : null;
    }

    public static async Task<Dictionary<string, RetentionRule>> LoadSettingsAsync(SamSyncDbContext db, CancellationToken ct)
        => ParseSettings(await db.AppSettings.AsNoTracking().Where(s => s.Key == SettingsKey).Select(s => s.Value).FirstOrDefaultAsync(ct));

    /// <summary>
    /// The nightly run. With <paramref name="dryRun"/> nothing changes and every data set is counted (the Preview);
    /// otherwise only the switched-on ones are changed and counted.
    /// </summary>
    public static async Task<Dictionary<string, int>> RunAsync(DbContext db, IReadOnlyDictionary<string, RetentionRule> rules, bool dryRun, DateTimeOffset now, CancellationToken ct)
    {
        var counts = new Dictionary<string, int>();
        foreach (var set in DataSets)
        {
            var rule = rules.GetValueOrDefault(set.Key);
            if (rule is null || (!dryRun && !rule.Enabled)) continue;
            var ids = await IdsAsync(db, set, set.Due, new NpgsqlParameter("cutoff", now.AddDays(-rule.Days)), ct);
            counts[set.Key] = ids.Length;
            if (!dryRun) await ApplyAsync(db, set, ids, ct);
        }
        return counts;
    }

    /// <summary>True when the account is under legal hold: nothing of it may be anonymised.</summary>
    public static async Task<bool> OnLegalHoldAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
        => await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == accountId && a.LegalHold, ct);

    /// <summary>"The customer left and wants their data deleted": every person's data on the account, keeping its stats. Check the legal hold first.</summary>
    public static async Task<Dictionary<string, int>> AnonymiseAccountAsync(DbContext db, Guid accountId, CancellationToken ct)
    {
        var counts = new Dictionary<string, int>();
        foreach (var key in new[] { "contacts_inactive", "survey_answers", "activities", "meetings", "cases" })
        {
            var set = DataSets.Single(d => d.Key == key);
            var ids = await IdsAsync(db, set, $"{set.AccountOf} = @account", new NpgsqlParameter("account", accountId), ct, ignoreHold: true);
            counts[key == "contacts_inactive" ? "contacts" : key] = ids.Length;
            await ApplyAsync(db, set, ids, ct);
        }
        return counts;
    }

    /// <summary>A contact's personal details go; the row stays (archived) so its account's stats and links survive.</summary>
    public static async Task AnonymiseContactsAsync(DbContext db, Guid[] ids, CancellationToken ct)
    {
        await ExecAsync(db, """
            UPDATE shared.contact_survey_responses s SET account_id = coalesce(s.account_id, c.account_id), contact_id = NULL, comment = NULL, updated_at = now()
            FROM shared.contacts c WHERE c.id = s.contact_id AND c.id = ANY(@ids);
            DELETE FROM samsync.activity_contacts WHERE contact_id = ANY(@ids);
            UPDATE shared.connector_records SET payload_json = '{}'::jsonb
            WHERE canonical_entity_table = 'shared.contacts' AND canonical_entity_id = ANY(@ids) AND payload_json <> '{}'::jsonb;
            -- Only the first time: later rows (the reason it was anonymised) are kept
            UPDATE shared.audit_log SET diff_json = '{}'::jsonb WHERE entity_table = 'contacts' AND diff_json <> '{}'::jsonb
              AND entity_id IN (SELECT id FROM shared.contacts WHERE id = ANY(@ids) AND anonymised_at IS NULL);
            """, ct, Ids(ids));

        // Their name (and address) in the free-text attendee lists of the same account
        foreach (var id in ids)
            await ExecAsync(db, $"""
                UPDATE samsync.account_activities a SET attendees = {Scrub("a")}, updated_at = now()
                FROM shared.contacts c WHERE c.id = @id AND c.anonymised_at IS NULL AND a.account_id = c.account_id AND {Mentions("a")};
                UPDATE samsync.calendar_events a SET attendees = {Scrub("a")}, updated_at = now()
                FROM shared.contacts c WHERE c.id = @id AND c.anonymised_at IS NULL AND a.account_id = c.account_id AND {Mentions("a")};
                """, ct, new NpgsqlParameter("id", id));

        // The opt-out stays, as a hash of the address, so it still blocks it
        var emails = await QueryAsync<string>(db,
            "SELECT DISTINCT lower(btrim(email)) FROM shared.contacts WHERE id = ANY(@ids) AND anonymised_at IS NULL AND btrim(coalesce(email, '')) <> ''", ct, Ids(ids));
        if (emails.Count > 0)
            await ExecAsync(db, """
                INSERT INTO shared.contact_suppressions (email, contact_id, source, created_at, channel, note, created_by)
                SELECT h.hash, NULL, s.source, s.created_at, s.channel, NULL, s.created_by
                FROM shared.contact_suppressions s JOIN unnest(@plain, @hashed) AS h(plain, hash) ON h.plain = s.email
                ON CONFLICT (email) DO NOTHING;
                DELETE FROM shared.contact_suppressions WHERE email = ANY(@plain);
                """, ct, new NpgsqlParameter("plain", emails.ToArray()), new NpgsqlParameter("hashed", emails.Select(HashEmail).ToArray()));

        await ExecAsync(db, $"""
            UPDATE shared.contacts SET full_name = '{RemovedContact}', email = NULL, job_role = NULL, snow_portal_username = NULL,
                reports_to_contact_id = NULL, archived_at = coalesce(archived_at, now()), anonymised_at = now(), updated_at = now()
            WHERE id = ANY(@ids) AND anonymised_at IS NULL
            """, ct, Ids(ids));
    }

    // Case-sensitive, as typed; a name of two letters or fewer is left alone so it can't hit the middle of other words
    private static string Mentions(string a) =>
        $"((length(c.full_name) > 2 AND strpos({a}.attendees, c.full_name) > 0) OR (nullif(btrim(c.email), '') IS NOT NULL AND strpos({a}.attendees, btrim(c.email)) > 0))";

    private static string Scrub(string a) =>
        $"replace(CASE WHEN length(c.full_name) > 2 THEN replace({a}.attendees, c.full_name, '{RemovedContact}') ELSE {a}.attendees END, coalesce(nullif(btrim(c.email), ''), chr(1)), '{RemovedContact}')";

    public static Task AnonymiseSurveyAnswersAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db, """
        UPDATE shared.contact_survey_responses s
        SET account_id = coalesce(s.account_id, (SELECT c.account_id FROM shared.contacts c WHERE c.id = s.contact_id)), contact_id = NULL, comment = NULL, updated_at = now()
        WHERE s.id = ANY(@ids)
        """, ct, Ids(ids));

    public static Task AnonymiseActivitiesAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db, $"""
        DELETE FROM samsync.activity_contacts WHERE activity_id = ANY(@ids);
        UPDATE samsync.account_activities SET attendees = '', summary = '{Removed}', follow_up_owner = NULL, updated_at = now()
        WHERE id = ANY(@ids) AND (attendees <> '' OR summary <> '{Removed}' OR follow_up_owner IS NOT NULL);
        """, ct, Ids(ids));

    public static Task AnonymiseMeetingsAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db,
        "UPDATE samsync.calendar_events SET attendees = '', notes = '', join_url = NULL, updated_at = now() WHERE id = ANY(@ids)", ct, Ids(ids));

    public static Task AnonymiseCasesAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db, $$"""
        DELETE FROM shared.case_summaries WHERE case_id = ANY(@ids);
        DELETE FROM samsync.case_vectors WHERE case_id = ANY(@ids);
        UPDATE shared.timeline_notes SET body = '{{Removed}}', attachments_json = '[]'::jsonb, updated_at = now()
        WHERE lower(entity_type) = 'case' AND entity_id = ANY(@ids) AND (body <> '{{Removed}}' OR attachments_json <> '[]'::jsonb);
        UPDATE shared.connector_records SET payload_json = '{}'::jsonb
        WHERE canonical_entity_table = 'shared.cases' AND canonical_entity_id = ANY(@ids) AND payload_json <> '{}'::jsonb;
        UPDATE shared.cases SET
            short_description = CASE WHEN short_description IS NULL THEN NULL ELSE '{{Removed}}' END,
            description = CASE WHEN description IS NULL THEN NULL ELSE '{{Removed}}' END,
            close_notes = CASE WHEN close_notes IS NULL THEN NULL ELSE '{{Removed}}' END,
            customer_reference = NULL, contact_id = NULL, anonymised_at = now(), updated_at = now()
        WHERE id = ANY(@ids) AND anonymised_at IS NULL;
        """, ct, Ids(ids));

    /// <summary>The signature files of these staff users. Read it before <see cref="AnonymiseUsersAsync"/>, which clears the link.</summary>
    public static async Task<string[]> SignatureFilesAsync(DbContext db, Guid[] ids, CancellationToken ct)
        => (await QueryAsync<string>(db, "SELECT signature_blob_uri FROM shared.users WHERE id = ANY(@ids) AND anonymised_at IS NULL AND coalesce(signature_blob_uri, '') <> ''",
            ct, Ids(ids))).ToArray();

    /// <summary>A staff user's personal details and sign-in go; the id stays, so history shows "Former staff member". Check the self and last-Admin guards first.</summary>
    public static Task AnonymiseUsersAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db, $$"""
        DELETE FROM shared.local_credentials WHERE user_id = ANY(@ids);
        DELETE FROM shared.password_links WHERE user_id = ANY(@ids);
        DELETE FROM shared.impersonation_handoffs WHERE target_user_id = ANY(@ids) OR admin_user_id = ANY(@ids);
        DELETE FROM shared.user_preferences WHERE user_id = ANY(@ids);
        DELETE FROM shared.access_requests r USING shared.users u WHERE u.id = ANY(@ids) AND u.anonymised_at IS NULL AND r.email = u.email;
        UPDATE shared.audit_log SET diff_json = '{}'::jsonb WHERE entity_table = 'users' AND diff_json <> '{}'::jsonb
          AND entity_id IN (SELECT id FROM shared.users WHERE id = ANY(@ids) AND anonymised_at IS NULL);
        UPDATE shared.audit_log SET diff_json = diff_json - 'actorEmail' WHERE actor_user_id = ANY(@ids) AND (diff_json -> 'actorEmail') IS NOT NULL;
        UPDATE shared.users SET full_name = '{{FormerStaff}}', email = 'former-staff-' || id::text || '@removed.invalid', entra_oid = NULL,
            servicenow_user_id = NULL, signature_blob_uri = NULL, specialties = NULL, is_active = false, can_be_assigned = false,
            session_version = session_version + 1, archived_at = coalesce(archived_at, now()), anonymised_at = now(), updated_at = now()
        WHERE id = ANY(@ids) AND anonymised_at IS NULL;
        """, ct, Ids(ids));

    private static Task ClearTimeEntryNotesAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db,
        "UPDATE samsync.time_entries SET note = NULL, updated_at = now() WHERE id = ANY(@ids)", ct, Ids(ids));

    private static Task StripAuditAsync(DbContext db, Guid[] ids, CancellationToken ct) => ExecAsync(db,
        $"UPDATE shared.audit_log x SET diff_json = {StrippedAudit} WHERE x.id = ANY(@ids)", ct, Ids(ids));

    private static Task DeleteAsync(DbContext db, string table, Guid[] ids, CancellationToken ct)
        => ExecAsync(db, $"DELETE FROM {table} WHERE id = ANY(@ids)", ct, Ids(ids));

    /// <summary>Everything held about a contact, as JSON; null when there is no such contact.</summary>
    public static async Task<string?> ExportContactAsync(DbContext db, Guid id, CancellationToken ct) => (await QueryAsync<string>(db, """
        SELECT json_build_object(
            'contact', (SELECT row_to_json(c) FROM shared.contacts c WHERE c.id = @id),
            'surveyAnswers', (SELECT coalesce(json_agg(s ORDER BY s.responded_on), '[]') FROM shared.contact_survey_responses s WHERE s.contact_id = @id),
            'activities', (SELECT coalesce(json_agg(a ORDER BY a.activity_date), '[]') FROM samsync.account_activities a
                           JOIN samsync.activity_contacts l ON l.activity_id = a.id WHERE l.contact_id = @id),
            'cases', (SELECT coalesce(json_agg(k ORDER BY k.opened_at), '[]') FROM shared.cases k WHERE k.contact_id = @id),
            'sowLinesAgreed', (SELECT coalesce(json_agg(w ORDER BY w.happened_on), '[]') FROM samsync.sow_lines w WHERE w.agreed_by_contact_id = @id),
            'optOut', (SELECT row_to_json(o) FROM shared.contact_suppressions o JOIN shared.contacts c ON c.id = @id WHERE o.email = lower(btrim(c.email))),
            'connectorRecords', (SELECT coalesce(json_agg(json_build_object('platform', r.platform_type, 'dataset', r.dataset_key, 'externalId', r.external_id,
                                     'syncedAt', r.synced_at, 'payload', r.payload_json)), '[]')
                                 FROM shared.connector_records r WHERE r.canonical_entity_table = 'shared.contacts' AND r.canonical_entity_id = @id),
            'auditLog', (SELECT coalesce(json_agg(json_build_object('action', l.action, 'occurredAt', l.occurred_at, 'details', l.diff_json) ORDER BY l.occurred_at), '[]')
                         FROM shared.audit_log l WHERE l.entity_id = @id)
        )::text
        WHERE EXISTS (SELECT 1 FROM shared.contacts WHERE id = @id)
        """, ct, new NpgsqlParameter("id", id))).FirstOrDefault();

    /// <summary>Everything held about a staff user, as JSON (never the password hash); null when there is no such user.</summary>
    public static async Task<string?> ExportUserAsync(DbContext db, Guid id, CancellationToken ct) => (await QueryAsync<string>(db, """
        SELECT json_build_object(
            'user', (SELECT row_to_json(u) FROM shared.users u WHERE u.id = @id),
            'signIn', (SELECT json_build_object('mustChangePassword', l.must_change_password, 'failedAttempts', l.failed_attempts, 'lockedUntil', l.locked_until,
                                                'lastLoginAt', l.last_login_at, 'passwordUpdatedAt', l.password_updated_at)
                       FROM shared.local_credentials l WHERE l.user_id = @id),
            'preferences', (SELECT row_to_json(p) FROM shared.user_preferences p WHERE p.user_id = @id),
            'accessRequests', (SELECT coalesce(json_agg(r ORDER BY r.created_at), '[]') FROM shared.access_requests r JOIN shared.users u ON u.id = @id WHERE r.email = u.email),
            'timeEntries', (SELECT coalesce(json_agg(t ORDER BY t.entry_date), '[]') FROM samsync.time_entries t WHERE t.user_id = @id),
            'auditLog', (SELECT coalesce(json_agg(json_build_object('action', a.action, 'occurredAt', a.occurred_at, 'byThem', a.actor_user_id IS NOT DISTINCT FROM @id,
                                     'record', a.entity_schema || '.' || a.entity_table, 'recordId', a.entity_id, 'details', a.diff_json) ORDER BY a.occurred_at), '[]')
                         FROM shared.audit_log a WHERE a.actor_user_id = @id OR a.entity_id = @id)
        )::text
        WHERE EXISTS (SELECT 1 FROM shared.users WHERE id = @id)
        """, ct, new NpgsqlParameter("id", id))).FirstOrDefault();

    /// <summary>How an anonymised contact's opt-out is kept: "sha256:" and the hex SHA-256 of the trimmed, lower-case address.</summary>
    public static string HashEmail(string email)
        => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant())));

    private static async Task<Guid[]> IdsAsync(DbContext db, RetentionDataSet set, string where, NpgsqlParameter p, CancellationToken ct, bool ignoreHold = false)
    {
        var hold = set.AccountOf is null || ignoreHold ? "" : $" AND NOT EXISTS (SELECT 1 FROM shared.accounts h WHERE h.id = {set.AccountOf} AND h.legal_hold)";
        return (await QueryAsync<Guid>(db, $"SELECT x.id FROM {set.Table} x WHERE {set.Pending} AND {where}{hold}", ct, p)).ToArray();
    }

    // In chunks, each in its own transaction, so a failure part way keeps what finished and the next run carries on
    private static async Task ApplyAsync(DbContext db, RetentionDataSet set, Guid[] ids, CancellationToken ct)
    {
        foreach (var chunk in ids.Chunk(Chunk))
        {
            await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
            await set.Apply(db, chunk, ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
    }

    private static NpgsqlParameter Ids(Guid[] ids) => new("ids", ids);

    private static async Task ExecAsync(DbContext db, string sql, CancellationToken ct, params NpgsqlParameter[] args)
    {
        await using var cmd = await CommandAsync(db, sql, args, ct);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<List<T>> QueryAsync<T>(DbContext db, string sql, CancellationToken ct, params NpgsqlParameter[] args)
    {
        await using var cmd = await CommandAsync(db, sql, args, ct);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct)) rows.Add(reader.GetFieldValue<T>(0));
        return rows;
    }

    // Npgsql directly, not EF's raw SQL, which reads { and } as format placeholders; in the context's own transaction when it has one
    private static async Task<NpgsqlCommand> CommandAsync(DbContext db, string sql, NpgsqlParameter[] args, CancellationToken ct)
    {
        if (db.Database.GetDbConnection().State != System.Data.ConnectionState.Open) await db.Database.OpenConnectionAsync(ct);
        var cmd = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection())
        {
            Transaction = (NpgsqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction(),
        };
        cmd.Parameters.AddRange(args);
        return cmd;
    }
}
