using System.Collections.Generic;
using Npgsql;
using NpgsqlTypes;

// Puts a case ORBIT was asked to raise on the Admin console's "Outbound to ServiceNow (not sent)" list, beside SAMSync's own (issue #21).
// The database function (db/051, shared with SAMSync since db/070) is all ORBIT can do there: it picks the connection and account, and the request is always 'NotSent'
public sealed class NotSentList(NpgsqlDataSource open)
{
    public void Add(string customer, NewCase c)
    {
        // The same field names as SAMSync's requests (ServiceNowCaseFields.cs), and raised_by_team, found_at and found_by, which only Team Day reads (YearOrbit in SamSyncCustomers.cs). ServiceNow has no such fields and leaves them out
        var fields = new Dictionary<string, object> { { "short_description", c.Title }, { "category", c.Category }, { "priority", CaseRaising.PriorityCode(c.Priority) }, { "assignment_group", c.Group },
            { "assigned_to", c.AssignedTo }, { "contact", c.Contact }, { "comments", c.Message }, { "work_notes", c.Notes }, { "correlation_id", "ORBIT|" + c.Issue }, { "raised_by_team", c.Team ?? "" }, { "found_at", c.FoundAt ?? "" }, { "found_by", c.First ?? "" } };
        if (c.Automatic) fields["raised_automatically"] = "true";   // only there when ORBIT raised it by itself. Read by SamSyncCustomers.cs and the admin console's list. A person's request over the top of it takes this off
        try
        {
            using var ask = open.CreateCommand("SELECT platform.record_orbit_servicenow_request(@customer, @issue, @fields)");
            ask.Parameters.AddWithValue("customer", customer);
            ask.Parameters.AddWithValue("issue", c.Issue);
            ask.Parameters.AddWithValue("fields", NpgsqlDbType.Jsonb, Json.Write(fields));
            ask.ExecuteScalar();
        }
        // P0001 is the function's own message, written to be read
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.RaiseException) { throw new ServiceNowException(e.MessageText); }
        catch (NpgsqlException) { throw new ServiceNowException("ORBIT couldn't save the request. Try again in a minute."); }
    }
}
