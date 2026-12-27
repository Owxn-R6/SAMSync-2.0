// One Snow Atlas reading the connector platform stored for a SAMSync customer (orbit.platform_checks), for OrbitStore.TakeStored (issue #91)
using System;
using System.Collections.Generic;

public sealed class StoredReading
{
    public string CheckId;                          // orbit.platform_checks.id, so the same reading is only scored once
    public string AccountId;                        // the SAMSync account (shared.accounts.id), which its score is kept under
    public string Name;                             // the SAMSync account's name, which is ORBIT's customer name on the pages
    public DateTime CheckedAt;                      // when it was read, in UTC
    public string SourcePlatform;                   // orbit.platform_checks.source_platform ('SnowAtlas' or 'SnowSLM'); null/blank means SnowAtlas
    public Dictionary<string, object> Reading;      // detail_json: the reading as Snow Atlas or Snow License Manager returned it (SnowAtlas.Snapshot's shape)
    public List<Dictionary<string, object>> LicenceDrift;   // issue #548: publishers whose licence shortfall has grown (shared.licence_position_drift). Never scored
    public Dictionary<string, object> Surveys;      // issue #553: the customer's NPS and CSAT over 12 months (shared.account_survey_summary), or null. Never scored
}
