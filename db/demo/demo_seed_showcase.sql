-- =============================================================================
-- demo/demo_seed_showcase.sql
-- A full showcase for the DEMO database only (apply-db.ps1 -Demo, after the other demo seeds): a busy, consistent made-up
-- business on every page. Six customers carry a whole story, to click through from any page to any other:
--   1. Blue Yonder Airlines        HOT, being recovered (inventory gaps after a data centre move; was Red, now Amber)
--   2. Proseware University        healthy long-term customer near renewal, with savings to show
--   3. Alpine Ski House            project running out of time (licence manager rebuild)
--   4. Contoso Pharma              vendor audit in progress (Oracle)
--   5. Lamna Healthcare            new customer being set up from its statement of work
--   6. Caledonia Health Group      HOT, its own licence server has the red alert (demo_seed_servers.sql)
-- Same rules as demo_seed.sql: everything made up, ids from fixed text, ON CONFLICT DO NOTHING, seeded rows updated only
-- where they are still as seeded, dates relative to the day it runs (nothing booked on a weekend or 25, 26, 28 Dec, 1 Jan).
-- =============================================================================

BEGIN;

DO $$
BEGIN
    IF current_database() NOT LIKE '%demo%' THEN
        RAISE EXCEPTION 'demo_seed_showcase.sql only runs against a demo database, not %', current_database();
    END IF;
END $$;

-- ------------------------------------------------------------ days
-- demo.today is only set by tests, to load "as if" on another day
CREATE FUNCTION pg_temp.today() RETURNS date LANGUAGE sql STABLE AS
$$ SELECT coalesce(nullif(current_setting('demo.today', true), '')::date, (now() AT TIME ZONE 'Europe/London')::date) $$;

-- The working day `n` days from today: a weekend or holiday moves further away from today
CREATE FUNCTION pg_temp.day(n int) RETURNS date LANGUAGE plpgsql STABLE AS
$$
DECLARE d date := pg_temp.today() + n;
BEGIN
    WHILE extract(isodow FROM d) > 5 OR to_char(d, 'MM-DD') IN ('12-25', '12-26', '12-28', '01-01') LOOP
        d := d + CASE WHEN n > 0 THEN 1 ELSE -1 END;
    END LOOP;
    RETURN d;
END
$$;

-- That day at an hour of the UK day; never later than now for a day up to today
CREATE FUNCTION pg_temp.ts(n int, hour numeric) RETURNS timestamptz LANGUAGE sql STABLE AS
$$ SELECT CASE WHEN n <= 0 THEN least(t, (pg_temp.today() + (now() AT TIME ZONE 'Europe/London')::time) AT TIME ZONE 'Europe/London' - interval '5 minutes') ELSE t END
   FROM (SELECT (pg_temp.day(n) + (hour * interval '1 hour')) AT TIME ZONE 'Europe/London' AS t) x $$;

-- ------------------------------------------------------------ who and where
CREATE TEMP TABLE st ON COMMIT DROP AS
SELECT v.who, u.id, u.full_name AS name
FROM (VALUES
    ('alex',   '11111111-1111-1111-1111-111111111101'::uuid), ('samira', '11111111-1111-1111-1111-111111111102'::uuid),
    ('jordan', '11111111-1111-1111-1111-111111111103'::uuid), ('casey',  '11111111-1111-1111-1111-111111111104'::uuid),
    ('taylor', '11111111-1111-1111-1111-111111111105'::uuid), ('rowan',  md5('demo-user-tech-lead')::uuid),
    ('noor',   md5('demo-user-cjt-lead')::uuid)
) v(who, id)
JOIN shared.users u ON u.id = v.id;

-- Story 5's customer. Its code keeps it out of the other seeds' 1 to 18 numbering
INSERT INTO shared.accounts (id, name, softcat_acct_code, account_manager, is_active)
VALUES ('0bb17000-0000-4000-8000-000000000019', 'Lamna Healthcare', 'DEMO-NEW-01', 'Priya Shah', true)
ON CONFLICT (id) DO NOTHING;

-- n: 1 to 19 as the other seeds number them, 101 to 103 for db/003's three
CREATE TEMP TABLE ac ON COMMIT DROP AS
SELECT v.n, a.id, a.name
FROM (SELECT n, ('0bb17000-0000-4000-8000-' || lpad(n::text, 12, '0'))::uuid AS id FROM generate_series(1, 19) n
      UNION ALL SELECT n, ('33333333-3333-3333-3333-333333333' || n)::uuid FROM generate_series(101, 103) n) v
JOIN shared.accounts a ON a.id = v.id;

INSERT INTO samsync.account_profiles (account_id, platform_lookup_id, customer_type, is_hot_customer, device_count, next_renewal_date, sam_support_user_id,
    intel_analyst_user_id, cjt_contact_user_id, platform_location_lookup_id)
SELECT a.id, '22222222-2222-2222-2222-222222222101'::uuid, 'Platform', false, 1400, pg_temp.day(330), '11111111-1111-1111-1111-111111111103'::uuid,
       '11111111-1111-1111-1111-111111111102'::uuid, '11111111-1111-1111-1111-111111111105'::uuid,
       (SELECT id FROM samsync.lookup_catalog WHERE category = 'PlatformLocation' AND code = 'west_europe')
FROM ac a WHERE a.n = 19
ON CONFLICT (account_id) DO NOTHING;

-- The other customers' people: who manages them and who looks after their journey
UPDATE samsync.account_profiles p SET cjt_contact_user_id = (SELECT id FROM st WHERE who = CASE WHEN a.n % 3 = 0 THEN 'noor' ELSE 'taylor' END)
FROM ac a WHERE p.account_id = a.id AND p.cjt_contact_user_id IS NULL;
UPDATE samsync.account_profiles p SET l3_escalation_user_id = (SELECT id FROM st WHERE who = CASE WHEN a.n % 2 = 0 THEN 'rowan' ELSE 'alex' END)
FROM ac a WHERE p.account_id = a.id AND p.l3_escalation_user_id IS NULL;
UPDATE shared.accounts c SET account_manager = (ARRAY['Priya Shah', 'Jamie Ellis', 'Morgan Price', 'Alisha Khan'])[1 + a.n % 4], updated_at = now()
FROM ac a WHERE c.id = a.id AND coalesce(c.account_manager, '') = '';

-- demo_seed.sql's two locations are retired ones: use today's, where still as seeded
UPDATE samsync.account_profiles p SET platform_location_lookup_id = n.id
FROM ac a, samsync.lookup_catalog o, samsync.lookup_catalog n
WHERE p.account_id = a.id AND o.id = p.platform_location_lookup_id AND n.category = 'PlatformLocation'
  AND (o.code, n.code) IN (('uk_hosted', 'uk_south'), ('eu_saas', 'west_europe'));

-- A licence server is either a dedicated one or the customer's own (Local): not a place
UPDATE samsync.account_platforms p SET location = CASE WHEN EXISTS (SELECT 1 FROM samsync.server_accounts sa WHERE sa.account_id = p.account_id) THEN 'Dedicated' ELSE 'Local' END
FROM ac a WHERE p.account_id = a.id AND p.platform = 'SLM' AND p.location = 'UK South';
UPDATE samsync.account_profiles p SET platform_location_lookup_id = n.id
FROM ac a, samsync.account_platforms m, samsync.lookup_catalog n
WHERE p.account_id = a.id AND m.account_id = a.id AND m.is_main AND m.platform = 'SLM' AND n.category = 'PlatformLocation' AND n.code = lower(m.location);

-- ------------------------------------------------------------ contacts
-- One seeded lead each; he or she is now the champion or decision maker, and two to four more join them
UPDATE shared.contacts c SET stakeholder_role = CASE WHEN a.n % 3 = 0 THEN 'Decision maker' ELSE 'Champion' END, influence = 'High',
       account_permission = 'Administrator', application_last_active_at = now() - ((CASE WHEN a.n IN (7, 14) THEN 70 ELSE 1 + a.n % 9 END) || ' days')::interval,
       application_invited_at = now() - interval '300 days'
FROM ac a WHERE c.id = md5('demo-contact-' || a.n)::uuid AND c.stakeholder_role IS NULL;
UPDATE shared.contacts SET stakeholder_role = 'Champion', influence = 'High', application_last_active_at = now() - interval '2 days'
WHERE id IN ('55555555-5555-5555-5555-555555555101', '55555555-5555-5555-5555-555555555102') AND stakeholder_role IS NULL;

CREATE TEMP TABLE extra_contacts ON COMMIT DROP AS
SELECT a.n, a.id AS account_id, k, md5('demo-showcase-contact-' || a.n || '-' || k)::uuid AS id,
       (ARRAY['Aisha','Ben','Chloe','Daniel','Elena','Farid','Grace','Hamish','Isla','Jonah','Kiran','Leah','Marcus','Nadia','Oscar','Priti','Quentin','Rhea',
              'Sanjay','Tessa','Umar','Verity','Wesley','Yasmin','Zach','Bethan','Callum','Dita','Ewan','Fiona','Gareth'])[1 + (a.n * 7 + k * 11) % 31]
       || ' ' ||
       (ARRAY['Ashworth','Bellamy','Chaudhry','Dunmore','Ellwood','Fairbank','Gilroy','Hartnell','Ingram','Jellicoe','Kettering','Lockyer','Marlow','Nightingale',
              'Ormsby','Pennington','Quayle','Rosewell','Sandhu','Thorne','Underhill','Vickers','Whitlock'])[1 + (a.n * 5 + k * 3) % 23] AS name
FROM ac a CROSS JOIN generate_series(1, 4) k
WHERE k <= 2 + a.n % 3;

INSERT INTO shared.contacts (id, account_id, full_name, email, job_role, account_permission, stakeholder_role, influence, reports_to_contact_id,
    application_invited_at, application_last_active_at, created_at)
SELECT e.id, e.account_id, e.name,
       lower(replace(e.name, ' ', '.')) || '@' || lower(regexp_replace(a.name, '[^A-Za-z]', '', 'g')) || '.example',
       (ARRAY['Software Asset Analyst','Head of IT Services','Procurement Officer','Infrastructure Engineer','Service Desk Lead','Finance Business Partner','IT Director'])[1 + (e.n + e.k * 2) % 7],
       (ARRAY['Viewer','Viewer with reports','User','Licensing Administrator'])[1 + (e.n + e.k) % 4],
       (ARRAY['Technical lead','Finance','Influencer','User','Decision maker'])[1 + (e.n + e.k) % 5],
       (ARRAY['Medium','High','Low'])[1 + (e.n + e.k) % 3],
       NULL, now() - interval '200 days', CASE WHEN e.k < 3 THEN now() - ((e.n % 20 + e.k * 3) || ' days')::interval END, now() - interval '200 days'
FROM extra_contacts e JOIN ac a ON a.n = e.n
ON CONFLICT (id) DO NOTHING;

-- Lamna's champion
INSERT INTO shared.contacts (id, account_id, full_name, email, job_role, account_permission, stakeholder_role, influence, is_lead_contact)
SELECT md5('demo-contact-19')::uuid, a.id, 'Helena Marsh', 'helena.marsh@lamnahealthcare.example', 'ITAM Manager', 'Administrator', 'Champion', 'High', true
FROM ac a WHERE a.n = 19
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ cases
CREATE TEMP TABLE cat ON COMMIT DROP AS
SELECT * FROM (VALUES
    ('AG1','Agents & inventory','Agent not reporting or scanning'), ('AG2','Agents & inventory','Agent install or deployment'),
    ('AG3','Agents & inventory','Agent upgrade or new version request'), ('AG4','Agents & inventory','Low or incorrect inventory numbers'),
    ('AG5','Agents & inventory','Linux, Mac or Unix agents'), ('CO1','Connectors & integrations','SaaS connector'),
    ('CO2','Connectors & integrations','Virtualisation connector'), ('CO3','Connectors & integrations','Cloud connector'),
    ('CO4','Connectors & integrations','Integration Manager, Intune, AD or API'), ('SW1','Software recognition','Add application locally'),
    ('SW2','Software recognition','SRS or cloud app recognition request'), ('SW3','Software recognition','Missing or incorrect recognition'),
    ('SW4','Software recognition','Categorisation or deny list'), ('LM1','Licence management features','Licence or agreement data not showing correctly'),
    ('LM2','Licence management features','Metrics or licence calculations not working as expected'),
    ('LM3','Licence management features','Help setting up agreements, entitlements or metrics'), ('LM4','Licence management features','Platform licence keys or capacity'),
    ('UA1','User access','New user or account'), ('UA2','User access','Remove user or leaver'), ('UA3','User access','Password reset or login problem'),
    ('UA4','User access','SSO or certificate'), ('UA5','User access','Role or permission change'), ('PH1','Platform health','Portal down or not loading'),
    ('PH2','Platform health','Data update job failed or overran'), ('PH3','Platform health','Server monitoring alert'), ('PH4','Platform health','Service stopped'),
    ('PH5','Platform health','Platform upgrade or migration'), ('RD1','Reporting & data','Scheduled or exported reports'), ('RD2','Reporting & data','Report request'),
    ('RD3','Reporting & data','Data quality (duplicates, archiving, quarantine)'), ('RD4','Reporting & data','Configuration change'),
    ('PG1','Product guidance','How-to or product question'), ('PG2','Product guidance','Health check follow-up'), ('PG3','Product guidance','Decommissioning'),
    ('OT1','Other','Out of scope (quotes, purchases, compliance positions)')
) v(code, category, subcategory);

-- Rows 1 to 54 replace demo_seed.sql's three cases per customer (in that order); the rest are new.
-- st: O open, I in progress, W awaiting customer, V awaiting vendor, E escalated, R resolved, C closed. ago: days since opened. took: days to resolve
CREATE TEMP TABLE cs ON COMMIT DROP AS
SELECT * FROM (VALUES
    (1,1,'I','P2',6,0,'AG1','Devices stopped reporting after the agent upgrade','Around 60 laptops have not sent a scan since the agent was upgraded last week. They are all on the same Windows build.'),
    (2,1,'W','P3',38,0,'LM3','Help setting up Oracle processor metrics','The team wants the database estate measured by processor ahead of the audit data request.'),
    (3,1,'C','P3',47,3,'UA1','Accounts needed for two new starters','Two analysts joined the asset team and need read and report access.'),
    (4,2,'O','P1',2,0,'RD3','Audit extract shows servers twice','The extract sent to the publisher lists several database servers twice, which inflates the count.'),
    (5,2,'E','P2',16,0,'LM2','Processor licence totals do not match the contract','The calculated position is 14 licences higher than the agreement records show. Finance have asked for an explanation.'),
    (6,2,'C','P4',210,2,'RD2','Report of unused design software','Requested a list of design tools not opened in the last 90 days.'),
    (7,3,'O','P3',31,0,'CO4','Nightly Active Directory sync timing out','The overnight user import has failed three nights running with a timeout.'),
    (8,3,'C','P3',196,4,'SW3','Video conferencing client counted as two products','The same client appears under two names after the vendor rebranded it.'),
    (9,3,'R','P4',120,5,'PG1','How to share a saved report with another team','Asked how to make a custom report visible to the service desk.'),
    (10,4,'W','P4',34,0,'RD1','Monthly renewal report arriving blank','The scheduled export opens with headings only. Waiting for the customer to confirm the filter they changed.'),
    (11,4,'C','P3',33,4,'AG3','Request to move to the latest agent version','Planned the upgrade in two waves over a weekend.'),
    (12,4,'C','P4',95,1,'UA5','Extra permission for the procurement lead','Needs to see agreement values without being able to edit them.'),
    (13,5,'O','P2',5,0,'PH2','Licence data update job overrunning','The nightly job now finishes after 9am, so morning figures are a day old.'),
    (14,5,'I','P3',33,0,'PH5','Server rebuild: old database will not restore','The backup from the old licence server fails to restore on the new one.'),
    (15,5,'C','P3',150,6,'AG2','Agent deployment to the resort kiosks','Kiosk machines needed a silent install package.'),
    (16,6,'E','P2',7,0,'AG4','Inventory 30% lower since the data centre move','Virtual servers moved to the new data centre are missing from inventory.'),
    (17,6,'I','P3',10,0,'CO2','Virtualisation connector rejects the new hosts','The connector account has no rights on the new host cluster.'),
    (18,6,'C','P3',64,2,'UA3','Administrator locked out of the portal','Password reset and a second administrator added.'),
    (19,7,'O','P2',8,0,'AG1','Agents silent on the call centre estate','About a third of call centre desktops have not reported for over a week.'),
    (20,7,'C','P3',115,6,'CO3','Cloud connector asking for consent again','Consent expired after a tenant security change. Waiting for their global administrator.'),
    (21,7,'C','P4',185,3,'SW4','Block list for games and torrent clients','Set up categories and alerts for software that is not allowed.'),
    (22,8,'I','P3',52,0,'CO1','Adobe user data missing from SaaS figures','Creative Cloud accounts are not coming through since they moved to single sign-on.'),
    (23,8,'C','P4',322,2,'PG1','Question about metering for finance tools','Would like to know how usage metering decides an application is in use.'),
    (24,8,'C','P3',70,2,'RD4','Change the business unit mapping','New department names after a reorganisation.'),
    (25,9,'C','P3',148,5,'CO4','ServiceNow connector creating duplicate assets','Each sync adds a second record for devices that were rebuilt.'),
    (26,9,'C','P3',219,3,'LM1','Upload of agreements shows no entitlements','The spreadsheet import completed but the entitlements tab is empty.'),
    (27,9,'R','P4',55,3,'SW1','Add an in-house application to the catalogue','An internally written booking tool needed to be recognised.'),
    (28,10,'W','P3',41,0,'UA4','Single sign-on certificate due to expire','The signing certificate expires at the end of the month. Waiting for the new one from their identity team.'),
    (29,10,'C','P3',24,2,'PH4','Inventory service stopped overnight','The service stopped after a Windows update and was set to start automatically.'),
    (30,10,'C','P4',140,8,'AG5','Scan of the Linux research cluster','Agreed which nodes to scan and installed the Linux agent.'),
    (31,11,'O','P3',1,0,'PH1','Portal very slow to load dashboards','Dashboards take more than a minute for all users this morning.'),
    (32,11,'C','P4',264,8,'SW2','Recognition request for a water telemetry package','Sent sample inventory for the vendor to add to the recognition service.'),
    (33,11,'C','P3',88,4,'RD3','Archive devices not seen for a year','Agreed rules for archiving and cleared 400 old records.'),
    (34,12,'I','P2',4,0,'RD2','Board report on unused licences needed','Their new ITAM manager needs a licence use summary for the board meeting.'),
    (35,12,'C','P3',205,9,'PG2','Actions from the health check','Working through the three actions from the last health check. Waiting on their server team.'),
    (36,12,'C','P3',44,2,'UA2','Remove leavers from the portal','Five leavers removed and one account transferred.'),
    (37,13,'O','P3',7,0,'AG2','Agent package failing on new Mac laptops','The installer is blocked by the new device management profile.'),
    (38,13,'C','P3',124,4,'AG1','Upgraded agents not checking in','After the agent upgrade a lab of 40 machines stopped checking in.'),
    (39,13,'C','P4',260,1,'PG1','Where to find the usage history','Showed the usage view and how to export it.'),
    (40,14,'C','P4',301,1,'RD1','Weekly report sent to the wrong people','The distribution list still includes a former manager.'),
    (41,14,'C','P3',355,7,'LM4','Device capacity close to the platform limit','Inventory is at 96% of the licensed capacity. Quote requested, waiting for their approval.'),
    (42,14,'C','P3',101,7,'CO2','Hyper-V hosts not showing guests','A missing permission on two hosts.'),
    (43,15,'I','P2',3,0,'CO4','Intune import dropping store devices','Devices enrolled in the last fortnight are not arriving from Intune.'),
    (44,15,'C','P4',172,3,'SW4','Categorise point of sale software','The till software shows as uncategorised in reports.'),
    (45,15,'C','P4',166,3,'RD2','Quarterly software count by region','Built a saved report grouped by region.'),
    (46,16,'O','P3',5,0,'UA4','Single sign-on failing for new clinicians','New staff in one group get an access denied message.'),
    (47,16,'C','P3',243,6,'LM2','Named user metric counting service accounts','Service accounts are being counted as licensed users.'),
    (48,16,'C','P2',58,1,'PH1','Portal unavailable after certificate change','A certificate binding was missed during renewal.'),
    (49,17,'C','P3',139,5,'AG4','Fewer devices than the asset register','Council depots appear to be missing. Waiting for a list of sites.'),
    (50,17,'C','P4',332,4,'PG3','Decommission the old reporting server','The old server can be switched off once reports are moved.'),
    (51,17,'C','P3',130,5,'PH2','Data update failed after disk filled','Cleared old logs and added monitoring for disk space.'),
    (52,18,'I','P3',4,0,'CO3','Azure connector missing two subscriptions','Two new subscriptions are not included in the import.'),
    (53,18,'C','P3',288,3,'AG3','Upgrade agents ahead of the peak season','Asked to have all warehouse devices upgraded before March.'),
    (54,18,'C','P4',200,2,'UA1','Portal access for the new warehouse manager','Read only access set up.'),
    -- new
    (55,1,'C','P2',92,4,'PH2','Data update job failed two nights running','The job stopped on a locked file left by antivirus.'),
    (56,1,'C','P3',175,6,'CO1','Connect the Salesforce subscription data','Set up the SaaS connector with a service account.'),
    (57,1,'C','P4',318,3,'PG1','Walkthrough of the compliance view','Short session on reading the licence position.'),
    (58,2,'C','P3',61,9,'LM1','SQL Server agreement showing as expired','The renewal had not been entered against the agreement.'),
    (59,2,'R','P2',27,3,'PH4','Licence service stopped after patching','Service restarted and dependency order corrected.'),
    (60,2,'C','P3',233,5,'RD3','Duplicate users after directory migration','Old and new accounts merged.'),
    (61,3,'C','P4',14,2,'RD1','Add the CIO to the monthly summary','Added to the distribution list.'),
    (62,3,'C','P3',282,6,'AG5','Agent support for the Solaris hosts','Confirmed supported versions and collected inventory by file.'),
    (63,4,'R','P3',19,2,'SW3','Statistics package shown under the wrong publisher','Publisher corrected in the recognition service.'),
    (64,4,'C','P3',163,4,'CO4','Set up the API feed to the service desk','Read only API client created and tested.'),
    (65,4,'C','P4',305,1,'UA1','Training accounts for the new cohort','Ten read only accounts for a training day.'),
    (66,5,'E','P2',3,0,'LM2','Server core counts wrong after the rebuild','Core counts for the rebuilt hosts are half what they should be. Raised with the vendor.'),
    (67,5,'C','P3',112,3,'PH3','Low disk space alert on the licence server','Extended the data disk and tidied old backups.'),
    (68,5,'C','P4',245,2,'SW1','Add the lift ticketing software','Added locally with the right category.'),
    (69,6,'C','P2',38,5,'PH5','Move collectors to the new data centre','Collectors reinstalled and pointed at the new addresses.'),
    (70,6,'O','P3',2,0,'RD2','Weekly progress report on inventory gaps','Weekly figures wanted until the gap is closed.'),
    (71,7,'C','P3',135,8,'LM3','Set up the Microsoft agreement','Entered the enterprise agreement and checked the position.'),
    (72,7,'V','P2',45,0,'SW2','Booking platform not recognised','The new booking platform shows as unknown. With the vendor to add.'),
    (73,8,'C','P3',29,2,'UA5','Make the finance lead an approver','Role changed.'),
    (74,8,'C','P3',195,4,'AG2','Roll out agents to the new office','Forty devices onboarded.'),
    (75,8,'C','P4',340,1,'PG1','Export options for auditors','Explained the export formats.'),
    (76,9,'C','P3',83,3,'AG1','Devices missing after laptop refresh','Old build image lacked the agent. Image updated.'),
    (77,9,'C','P4',222,2,'RD4','Rename sites in reports','Site names updated to match the new structure.'),
    (78,10,'C','P2',49,2,'PH1','Portal error for all users','A full disk on the web server.'),
    (79,10,'C','P4',188,2,'LM3','Entitlements for the research licences','How should time limited research licences be recorded.'),
    (80,11,'C','P3',31,3,'CO2','Add the second vCentre','Connector added and first import checked.'),
    (81,11,'C','P4',9,1,'UA3','Password reset for the analyst','Reset completed.'),
    (82,11,'C','P3',297,6,'LM1','Purchases not appearing against agreements','Cost centre mapping corrected.'),
    (83,12,'C','P2',26,4,'AG4','Server inventory dropped overnight','A firewall change blocked the collector.'),
    (84,12,'C','P3',254,3,'RD1','Schedule the quarterly audit pack','Set up as a scheduled export.'),
    (85,13,'C','P3',42,2,'CO1','Microsoft 365 connector reauthorised','Consent granted again by their administrator.'),
    (86,13,'C','P4',118,5,'SW3','Lab software counted as commercial','Marked as education use.'),
    (87,14,'C','P2',74,1,'PH4','Data collector service crashing','Updated to the fixed release.'),
    (88,14,'C','P4',276,2,'OT1','Request for a licence quote','Passed to the account manager.'),
    (89,15,'C','P3',36,3,'AG2','Install agents on the new tills','Package built and tested on a pilot store.'),
    (90,15,'C','P3',228,4,'PH2','Month end data job overran','Index maintenance moved to the weekend.'),
    (91,16,'C','P3',97,3,'RD3','Quarantined devices not clearing','Quarantine rules adjusted.'),
    (92,16,'C','P4',352,2,'PG2','Questions after the annual health check','Answered and recommendations booked.'),
    (93,17,'C','P3',66,6,'UA4','Set up single sign-on for the portal','Configured with their identity provider.'),
    (94,17,'C','P4',18,2,'SW4','Deny list for unsupported browsers','Alert set for two browsers out of support.'),
    (95,18,'C','P2',53,2,'PH1','Portal would not load from the depot','A proxy rule was blocking the address.'),
    (96,18,'C','P3',184,3,'LM4','Apply the new platform licence key','Key applied and capacity confirmed.'),
    (97,102,'C','P2',68,3,'PH2','Data update job overran into the working day','Moved the start time and cleared old history.'),
    (98,102,'C','P3',143,4,'UA1','New analyst accounts','Two accounts created.'),
    (99,101,'O','P3',6,0,'CO3','Cloud connector import running late','Azure data is arriving a day behind.'),
    (100,103,'W','P3',33,0,'RD2','Store licence summary for finance','Waiting for finance to confirm the cost centres.'),
    (101,19,'I','P3',3,0,'UA4','Single sign-on set up for onboarding','Sharing the identity provider details needed for the portal.'),
    (102,19,'O','P4',2,0,'AG2','Which devices should be in the pilot','Agreeing the first 50 devices for the agent pilot.')
) v(i, n, st, p, ago, took, code, title, description);

-- Spread half the finished ones out, or the last two months look like a surge
UPDATE cs SET ago = ago + 50 + (i % 4) * 25 WHERE st IN ('R', 'C') AND ago BETWEEN 8 AND 60 AND i % 2 = 0;

CREATE TEMP TABLE cs2 ON COMMIT DROP AS
SELECT c.*, a.id AS account_id, a.name AS account_name, t.category, t.subcategory,
       CASE WHEN c.i <= 54 THEN md5('demo-case-' || c.n || '-' || (1 + (c.i - 1) % 3))::uuid ELSE md5('demo-showcase-case-' || c.i)::uuid END AS id,
       CASE c.st WHEN 'O' THEN 'Open' WHEN 'I' THEN 'In Progress' WHEN 'W' THEN 'Awaiting Customer' WHEN 'V' THEN 'Awaiting Vendor'
                 WHEN 'E' THEN 'Escalated' WHEN 'R' THEN 'Resolved' ELSE 'Closed' END AS state,
       pg_temp.ts(-c.ago, 8 + (c.i % 9) + (c.i % 4) * 0.25) AS opened,
       CASE WHEN c.st IN ('R', 'C') THEN pg_temp.ts(-greatest(c.ago - c.took, 0), 16.5) END AS resolved,
       (SELECT id FROM st WHERE who = (ARRAY['jordan', 'casey', 'jordan', 'casey', 'alex', 'rowan', 'samira'])[1 + (c.i * 5 + c.n) % 7]) AS assignee,
       CASE WHEN c.i % 9 = 4 THEN 'Internal' ELSE 'ServiceNow' END AS source,
       (SELECT x.id FROM shared.contacts x WHERE x.account_id = a.id AND x.id IN
            (md5('demo-contact-' || c.n)::uuid, md5('demo-showcase-contact-' || c.n || '-' || (1 + c.i % 2))::uuid,
             '55555555-5555-5555-5555-555555555101', '55555555-5555-5555-5555-555555555102')
        ORDER BY md5(x.id::text || c.i) LIMIT 1) AS contact_id
FROM cs c JOIN ac a ON a.n = c.n JOIN cat t USING (code);

-- Still as seeded: demo_seed.sql's one line naming the customer
UPDATE shared.cases s SET short_description = c.title, description = c.description, category = c.category, subcategory = c.subcategory,
       category_set_by = 'User', priority = c.p, state = c.state, is_active = c.st NOT IN ('R', 'C'), assigned_user_id = c.assignee,
       contact_id = coalesce(c.contact_id, s.contact_id), case_source = c.source, is_vendor_case = false, vendor_name = NULL, vendor_case_ref = NULL,
       opened_at = c.opened, created_at = c.opened, resolved_at = c.resolved, closed_at = CASE WHEN c.st = 'C' THEN c.resolved END,
       close_notes = CASE WHEN c.st IN ('R', 'C') THEN 'Fixed and confirmed with the customer.' END, updated_at = coalesce(c.resolved, c.opened)
FROM cs2 c WHERE s.id = c.id AND s.description LIKE 'Made-up demo case for %';

INSERT INTO shared.cases (id, account_id, contact_id, assigned_user_id, case_source, case_number, is_active, priority, state, short_description,
    description, category, subcategory, category_set_by, opened_at, created_at, updated_at, resolved_at, closed_at, close_notes)
SELECT c.id, c.account_id, c.contact_id, c.assignee, c.source, 'CSDEMO' || lpad((200 + c.i)::text, 5, '0'), c.st NOT IN ('R', 'C'), c.p, c.state,
       c.title, c.description, c.category, c.subcategory, 'User', c.opened, c.opened, coalesce(c.resolved, c.opened), c.resolved,
       CASE WHEN c.st = 'C' THEN c.resolved END, CASE WHEN c.st IN ('R', 'C') THEN 'Fixed and confirmed with the customer.' END
FROM cs2 c WHERE c.i > 54
ON CONFLICT DO NOTHING;

-- db/003's two sample cases
UPDATE shared.cases SET category = 'Agents & inventory', subcategory = 'Agent not reporting or scanning', category_set_by = 'User',
       opened_at = pg_temp.ts(-9, 9.5), description = 'The extender stopped sending heartbeats after a network change.'
WHERE id = '80808080-8080-8080-8080-808080808101' AND category IS NULL;
UPDATE shared.cases SET category = 'Platform health', subcategory = 'Data update job failed or overran', category_set_by = 'User',
       opened_at = pg_temp.ts(-5, 8.25), description = 'The data update job on the dedicated licence server has not completed for more than a day.'
WHERE id = '80808080-8080-8080-8080-808080808102' AND category IS NULL;

-- Who last answered, and how the case came in: mostly quick, a few open ones left waiting
UPDATE shared.cases s SET raised_via = (ARRAY['ServiceNowCustomer', 'ServiceNowTeam', 'ServiceNowCustomer', 'SAMSync', 'ORBIT'])[1 + c.i % 5],
       human_response_checked_at = now(),
       last_human_response_at = CASE WHEN c.st IN ('R', 'C') THEN c.resolved ELSE greatest(c.opened, pg_temp.ts(-CASE WHEN c.i % 13 = 0 THEN 8 ELSE c.i % 3 END, 11 + c.i % 5)) END
FROM cs2 c WHERE s.id = c.id AND s.raised_via = 'Unknown';

-- Cases raised with the publisher, each linked to the customer's case
CREATE TEMP TABLE vc ON COMMIT DROP AS
SELECT v.i, v.ref, v.title, c.category, c.subcategory, c.account_id, c.opened, c.st IN ('R', 'C') AS done, c.resolved, c.assignee, c.id AS customer_case,
       md5('demo-showcase-vendor-' || v.ref)::uuid AS id
FROM (VALUES
    (1,  'FLX-DEMO-71001', 'Agents stop reporting after upgrade on one Windows build'),
    (4,  'FLX-DEMO-71002', 'Duplicate database instances in the server extract'),
    (66, 'FLX-DEMO-71003', 'Core counts halved on rebuilt virtual hosts'),
    (72, 'FLX-DEMO-71004', 'New booking platform missing from recognition'),
    (16, 'FLX-DEMO-71005', 'Collector not finding virtual servers after move'),
    (22, 'FLX-DEMO-71006', 'SaaS accounts missing for single sign-on users'),
    (87, 'FLX-DEMO-71007', 'Data collector service crash')
) v(i, ref, title) JOIN cs2 c USING (i);

INSERT INTO shared.cases (id, account_id, assigned_user_id, case_source, case_number, vendor_name, vendor_case_ref, is_vendor_case, is_active,
    priority, state, short_description, description, category, subcategory, opened_at, created_at, updated_at, resolved_at, closed_at, raised_via)
SELECT id, account_id, assignee, 'Flexera', ref, 'Flexera', ref, true, NOT done, 'P3', CASE WHEN done THEN 'Closed' ELSE 'In Progress' END, title,
       'Raised with the publisher for the customer''s case.', category, subcategory, opened + interval '1 day', opened + interval '1 day', coalesce(resolved, opened + interval '1 day'),
       resolved, resolved, 'Vendor'
FROM vc
ON CONFLICT DO NOTHING;

INSERT INTO shared.vendor_case_links (vendor_case_id, customer_case_id)
SELECT id, customer_case FROM vc ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ conversations: one line per note, in order
CREATE TEMP TABLE talk ON COMMIT DROP AS
SELECT * FROM (VALUES
    (1,'jordan:Spoke to them. It started the morning after the upgrade and only on one Windows build.|casey:Collected logs from two laptops. The agent service starts and then stops after a minute.|jordan:Same pattern as two other customers, linked to the upgrade problem.|jordan:Raised with the publisher and sent them the logs.|casey:Restarting the service brings a device back for a day. Told the customer this is a stopgap only.'),
    (2,'jordan:Sent the list of fields needed for each database host.|casey:Half the hosts returned. Waiting for the virtualisation team for the rest.|jordan:Chased by email. They expect to send it this week.'),
    (4,'casey:Confirmed 23 servers appear twice in the extract.|alex:Both records are real: one from the old collector, one from the new.|casey:Told their IT Director not to send the extract yet.|alex:Merged the records in a test copy and the count is right.|alex:Will run it for real after their change window.'),
    (5,'alex:Difference is in the clustered hosts, which are being counted on every node.|samira:Finance want this in writing before the next audit meeting.|alex:Escalated: needs a licensing view on the cluster rules.|samira:Draft explanation sent to the account manager.'),
    (13,'rowan:Job takes six hours now against two before the rebuild started.|jordan:Index maintenance was not moved across to the new database.|rowan:Added it and will compare tonight''s run.|jordan:Down to four hours. Still too long, keeping the case open.'),
    (14,'rowan:Restore fails with a version mismatch.|rowan:The old server is two cumulative updates ahead of the new one.|jordan:Patched the new server and restored to a test database.|rowan:Restore worked. This used time we had not planned for.'),
    (16,'jordan:Compared before and after the move: 310 virtual servers missing.|rowan:Connector still points at the old management server.|jordan:Updated the address, most of them are back.|rowan:92 still missing, all on the new cluster.|jordan:Escalated: customer''s operations director has asked for daily updates.|rowan:Publisher case raised for the last group.'),
    (17,'jordan:The service account has no rights on the new cluster.|casey:Sent the permissions needed to their platform team.|jordan:Change booked on their side for this week.'),
    (19,'casey:Affected desktops all sit behind the new web proxy.|jordan:Proxy is stripping the client certificate.|casey:Asked their network team for an exception.|casey:No reply yet, chased twice.'),
    (22,'casey:Accounts are present in Adobe but not matched to people.|jordan:Single sign-on changed the sign-in name format.|casey:Added a matching rule and re-ran the import.|jordan:About half matched. Publisher case raised for the rest.'),
    (28,'casey:Certificate expires at the end of the month.|casey:Asked their identity team for the new one.|jordan:Reminder sent. Booked 30 minutes to swap it once it arrives.'),
    (34,'taylor:Their new ITAM manager needs this for the board.|jordan:Drafted the summary: 214 licences unused across four products.|taylor:Shared the draft. They want savings shown in pounds.|jordan:Adding list prices and will resend.'),
    (43,'jordan:Only devices enrolled in the last two weeks are affected.|casey:The import is filtering on an old enrolment profile name.|jordan:Updated the filter. Waiting for tonight''s run.'),
    (46,'casey:Affects the new clinician group only.|jordan:The group was not added to the application in their identity provider.|casey:Sent the steps to their identity team.'),
    (47,'jordan:81 service accounts counted as users.|jordan:Added a rule to exclude the service account group.|casey:Customer checking the new figure against their own list.'),
    (66,'rowan:Rebuilt hosts report one socket instead of two.|jordan:Confirmed with screenshots from the hypervisor.|rowan:Escalated and raised with the publisher.|rowan:Publisher has reproduced it. Fix expected in the next release.|jordan:Told the customer we will correct the figures by hand for this quarter.'),
    (69,'rowan:Planned the collector moves for two evenings.|jordan:First four done, inventory arriving.|rowan:Remaining three done and checked.|jordan:Customer confirmed. Closing.'),
    (72,'casey:Platform shows as unknown software on 40 devices.|jordan:Sent the file details to the publisher.|casey:Publisher has accepted it for a future update.'),
    (31,'casey:Slow for every user since 8am.|jordan:Reporting database has a blocked query from a long export.|casey:Cleared it. Watching load times today.'),
    (58,'jordan:The renewal order was never entered.|casey:Account manager sent the order copy.|jordan:Entered it and the position is correct again.'),
    (83,'casey:Drop matches a firewall change on Tuesday night.|jordan:Their network team reopened the port.|casey:All servers back by the next scan.'),
    (99,'casey:Data is a day behind since the weekend.|jordan:The import is queued behind a larger customer. Moved its start time.'),
    (101,'jordan:Sent the metadata file and the three claims we need.|casey:Their identity team have it and will test on Thursday.|jordan:Test sign-in worked for one user. Adding the group next.'),
    (25,'casey:Rebuilt devices keep their old serial under a new name.|jordan:Changed the connector to match on serial number.|casey:Test sync looks right. Cleaning up the duplicates.'),
    (52,'jordan:The two new subscriptions are not under the management group we read.|casey:Asked them to move the subscriptions or add the role.|jordan:Role added, waiting for the next import.')
) v(i, notes);

INSERT INTO shared.timeline_notes (id, entity_type, entity_id, author_user_id, body, created_at, updated_at)
SELECT md5('demo-showcase-note-' || t.i || '-' || x.seq)::uuid, 'Case', c.id, s.id, split_part(x.line, ':', 2) || coalesce(':' || nullif(split_part(x.line, ':', 3), ''), ''), at.at, at.at
FROM talk t
JOIN cs2 c USING (i)
CROSS JOIN LATERAL unnest(string_to_array(t.notes, '|')) WITH ORDINALITY AS x(line, seq)
JOIN st s ON s.who = split_part(x.line, ':', 1)
-- spread from the day it opened up to its end, or yesterday
CROSS JOIN LATERAL (SELECT least(c.opened + (coalesce(c.resolved, pg_temp.ts(-1, 16)) - c.opened) * ((x.seq - 1)::float / greatest(array_length(string_to_array(t.notes, '|'), 1), 2))
                                 + (x.seq * interval '23 minutes'), now()) AS at) at
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ HOT: now and over the year
-- demo_seed.sql's level for Fabrikam Bank stays; a fifth customer is HOT now
UPDATE samsync.account_profiles p SET is_hot_customer = true, hot_level_code = 'Amber' FROM ac a WHERE p.account_id = a.id AND a.n = 7 AND NOT p.is_hot_customer
  AND NOT EXISTS (SELECT 1 FROM samsync.hot_customer_periods h WHERE h.id = md5('demo-showcase-hot-7')::uuid);

INSERT INTO samsync.hot_customer_periods (id, account_id, started_at, level_at_start, started_by_user_id, reason)
SELECT md5('demo-showcase-hot-7')::uuid, a.id, pg_temp.ts(-9, 14), 'Amber', (SELECT id FROM st WHERE who = 'rowan'), 'Call centre agents not reporting; customer has a compliance review coming'
FROM ac a JOIN samsync.account_profiles p ON p.account_id = a.id WHERE a.n = 7 AND p.is_hot_customer
ON CONFLICT DO NOTHING;

-- Story 1: it started Red
UPDATE samsync.hot_customer_periods h SET level_at_start = 'Red', started_at = pg_temp.ts(-19, 10),
       reason = 'Inventory gaps after the data centre move, a third of virtual servers missing'
FROM ac a WHERE h.account_id = a.id AND a.n = 6 AND h.ended_at IS NULL AND h.reason = 'Inventory gaps after data centre move';

INSERT INTO samsync.hot_customer_periods (id, account_id, started_at, ended_at, level_at_start, started_by_user_id, ended_by_user_id, reason, resolution)
SELECT md5('demo-showcase-past-' || v.k)::uuid, a.id, pg_temp.ts(-v.began, 10), pg_temp.ts(-v.ended, 15), v.level,
       (SELECT id FROM st WHERE who = v.who), (SELECT id FROM st WHERE who = 'alex'), v.reason, v.resolution
FROM (VALUES
    (1,  1, 340, 318, 'Red',   'rowan',  'Data update job failing before a board report', 'Database maintenance put right and the report delivered'),
    (2,  3, 296, 270, 'Amber', 'jordan', 'Repeated directory sync failures', 'New service account and monitoring on the job'),
    (3,  8, 262, 244, 'Green', 'taylor', 'New IT Director asking for a review of value', 'Review held; quarterly meetings agreed'),
    (4,  9, 215, 180, 'Amber', 'jordan', 'Duplicate assets flowing into their service desk', 'Connector matching fixed and records cleaned'),
    (5, 11, 171, 150, 'Red',   'alex',   'Portal unavailable for most of a week', 'Server rebuilt on supported versions'),
    (6, 13, 132,  96, 'Amber', 'rowan',  'Unhappy with agent rollout across the labs', 'Rollout finished with their desktop team'),
    (7, 15,  88,  61, 'Red',   'jordan', 'Audit notice with inventory not complete', 'Inventory completed before the data was sent'),
    (8, 16,  54,  23, 'Amber', 'casey',  'Named user figures disputed by finance', 'Service accounts excluded and figures agreed')
) v(k, n, began, ended, level, who, reason, resolution)
JOIN ac a ON a.n = v.n
ON CONFLICT DO NOTHING;

-- What was written down as each went along (account notes, which the HOT page shows)
INSERT INTO shared.timeline_notes (id, entity_type, entity_id, author_user_id, body, created_at, updated_at)
SELECT md5('demo-showcase-acctnote-' || v.k)::uuid, 'Account', a.id, s.id, v.body, pg_temp.ts(-v.ago, 9 + v.k % 8), pg_temp.ts(-v.ago, 9 + v.k % 8)
FROM (VALUES
    ( 1, 6, 19, 'rowan',  'Made HOT. Operations director raised the gaps at their change board.'),
    ( 2, 6, 17, 'jordan', 'Recovery plan agreed: fix the connector, move collectors, weekly figures until the gap closes.'),
    ( 3, 6, 12, 'jordan', 'Two thirds of the missing servers are back.'),
    ( 4, 6,  6, 'rowan',  'Level lowered to Amber. 92 servers still to find, all on the new cluster.'),
    ( 5, 6,  1, 'taylor', 'Customer happy with progress. Review whether to remove HOT after the next full scan.'),
    ( 6, 2, 12, 'samira', 'Audit extract has duplicates. Keeping HOT until a clean extract is sent.'),
    ( 7, 2,  5, 'alex',   'Clean extract prepared in test. Change window booked.'),
    ( 8, 7,  9, 'rowan',  'Made HOT while the call centre agents are silent.'),
    ( 9, 7,  4, 'casey',  'Waiting on their network team for the proxy exception.'),
    (10, 102, 11, 'casey', 'Made HOT: the nightly data update on their licence server has stalled.'),
    (11, 102,  2, 'jordan','Update service still stopping. Server rebuild being discussed with their IT Director.'),
    (12, 12, 10, 'taylor', 'Executive escalation on reporting. New ITAM manager wants a board summary.'),
    (13,  1, 330, 'rowan', 'Board report delivered. HOT to be removed after one clean week.'),
    (14,  9, 190, 'jordan','Duplicates down from 900 to 40.'),
    (15, 15,  75, 'jordan','Stores now reporting. Audit data goes on Friday.'),
    (16, 16,  40, 'casey', 'Finance accepted the corrected named user figure.'),
    (17,  4,  30, 'taylor','Renewal conversation opened early. They want the savings summary first.'),
    (18,  4,   8, 'samira','Savings summary shared: well received.'),
    (19,  5,  14, 'rowan', 'Rebuild is using more time than planned. Told the account manager.'),
    (20,  1,  13, 'samira','Oracle audit notice received. Data collection plan agreed with their ITAM manager.'),
    (21, 19,  10, 'noor',  'Kick-off held. Helena is our single point of contact.'),
    (22, 19,   3, 'jordan','Identity team booked in for single sign-on.')
) v(k, n, ago, who, body)
JOIN ac a ON a.n = v.n JOIN st s USING (who)
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ activities: who we spoke to
CREATE TEMP TABLE act ON COMMIT DROP AS
SELECT md5('demo-showcase-activity-' || a.n || '-' || k)::uuid AS id, a.id AS account_id, a.n, k,
       (ARRAY['Call','Meeting','QBR','Email','Workshop','Site visit'])[1 + (a.n + k) % 6] AS type,
       -- a few customers have gone quiet
       CASE WHEN a.n IN (14, 17) THEN 75 ELSE 3 + (a.n * 3) % 17 END + (k - 1) * (38 + a.n % 11) AS ago,
       (SELECT who FROM st WHERE who = (ARRAY['taylor','noor','jordan','samira','rowan'])[1 + (a.n + k) % 5]) AS who
FROM ac a CROSS JOIN generate_series(1, 4) k WHERE k <= 2 + a.n % 3 AND a.n < 103 AND a.n <> 19;
INSERT INTO act SELECT md5('demo-showcase-activity-19-' || k)::uuid, a.id, 19, k, (ARRAY['Call','Meeting'])[k], 4 + (k - 1) * 13, 'noor'
FROM ac a CROSS JOIN generate_series(1, 2) k WHERE a.n = 19;

INSERT INTO samsync.account_activities (id, account_id, activity_type, activity_date, attendees, summary, outcome, follow_up_date, follow_up_owner,
    follow_up_owner_user_id, follow_up_done, created_by_user_id, created_at)
SELECT x.id, x.account_id, x.type, pg_temp.day(-x.ago), c.full_name,
       CASE x.type
            WHEN 'QBR' THEN 'Quarterly review: platform health, open cases and the next renewal.'
            WHEN 'Workshop' THEN (ARRAY['Walked through licence positions for their top publishers.','Workshop on tidying inventory data.','Set up reporting for department owners.'])[1 + x.n % 3]
            WHEN 'Site visit' THEN 'Spent the morning with the asset team on their day to day process.'
            WHEN 'Meeting' THEN (ARRAY['Catch-up on open actions.','Planning the next three months.','Reviewed unused software and what to do with it.','Talked through the upgrade timetable.'])[1 + (x.n + x.k) % 4]
            WHEN 'Email' THEN (ARRAY['Sent the usage summary they asked for.','Confirmed dates for the next session.','Followed up on the health check actions.'])[1 + (x.n + x.k) % 3]
            ELSE (ARRAY['Quick check-in: no new problems.','Discussed the cases still open.','Asked for help with a new report.','Talked about next year''s budget.'])[1 + (x.n + x.k) % 4]
       END,
       (ARRAY['Happy with progress.','Two actions agreed.','Wants a follow-up with their manager.','No concerns raised.','Asked for costs for extra scope.'])[1 + (x.n * 2 + x.k) % 5],
       CASE WHEN x.k = 1 THEN pg_temp.day(CASE x.n % 5 WHEN 0 THEN -3 ELSE 3 + x.n % 14 END) END,
       CASE WHEN x.k = 1 THEN s.name END, CASE WHEN x.k = 1 THEN s.id END, false, s.id, pg_temp.ts(-x.ago, 16)
FROM act x JOIN st s USING (who)
JOIN LATERAL (SELECT full_name FROM shared.contacts c WHERE c.account_id = x.account_id ORDER BY md5(c.id::text || x.k) LIMIT 1) c ON true
ON CONFLICT DO NOTHING;

INSERT INTO samsync.activity_contacts (activity_id, contact_id)
SELECT x.id, c.id FROM act x
JOIN samsync.account_activities a ON a.id = x.id
JOIN shared.contacts c ON c.account_id = x.account_id AND c.full_name = a.attendees
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ survey scores
INSERT INTO shared.contact_survey_responses (id, account_id, contact_id, survey_type, score, comment, responded_on, source, created_by_user_id)
SELECT md5('demo-showcase-survey-' || a.n || '-' || v.k)::uuid, a.id, c.id, v.type,
       CASE v.type WHEN 'NPS' THEN least(10, greatest(0, h.mood * 2 + v.k % 2)) ELSE least(5, greatest(1, h.mood)) END,
       CASE WHEN h.mood >= 5 THEN (ARRAY['Quick to answer and they know our estate.','The quarterly reviews are worth the time.','Savings report paid for the year.'])[1 + (a.n + v.k) % 3]
            WHEN h.mood = 4 THEN (ARRAY['Good support. Reports could be simpler.','Helpful team, sometimes slow to book time.','Happy overall.'])[1 + (a.n + v.k) % 3]
            ELSE (ARRAY['Took too long to get the gap fixed.','We are chasing for updates more than we should.','Better now, but it was a hard month.'])[1 + (a.n + v.k) % 3] END,
       pg_temp.day(-v.ago - a.n % 13), 'Manual', (SELECT id FROM st WHERE who = 'taylor')
FROM ac a
CROSS JOIN LATERAL (SELECT CASE WHEN a.n IN (2, 6, 7, 102) THEN 3 WHEN a.n IN (4, 8, 10, 15, 18) THEN 5 ELSE 4 END AS mood) h
CROSS JOIN (VALUES (1, 'CSAT', 12), (2, 'NPS', 45), (3, 'CSAT', 130), (4, 'NPS', 220)) v(k, type, ago)
JOIN LATERAL (SELECT id FROM shared.contacts c WHERE c.account_id = a.id ORDER BY md5(c.id::text || v.k) LIMIT 1) c ON true
WHERE a.n NOT IN (19, 103) AND (v.k < 3 OR a.n % 2 = 0)
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ plans, savings, promises
INSERT INTO samsync.account_plans (account_id, qbr_cadence_months, qbr_cadence_set_on, qbr_owner_user_id)
SELECT a.id, 3, pg_temp.day(-v.set_ago), s.id
FROM (VALUES (4, 'taylor', 75), (5, 'noor', 60), (6, 'taylor', 55), (9, 'noor', 100), (10, 'taylor', 40), (12, 'noor', 85), (15, 'taylor', 30),
             (16, 'noor', 70), (19, 'noor', 14), (102, 'taylor', 65)) v(n, who, set_ago)
JOIN ac a ON a.n = v.n JOIN st s USING (who)
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO samsync.account_plan_items (id, account_id, kind, title, notes, owner_user_id, review_date)
SELECT md5('demo-showcase-plan-' || v.n || '-' || v.title)::uuid, a.id, v.kind, v.title, v.notes, s.id, pg_temp.day(v.days)
FROM (VALUES
    ( 4, 'Goal',        'Renew on a three year term', 'Savings summary is the evidence for the board.', 'taylor', 20),
    ( 4, 'Objective',   'Reclaim unused design licences each quarter', 'Run the unused report on the first Monday.', 'jordan', 35),
    ( 4, 'Opportunity', 'Add SaaS management for the research departments', '', 'samira', 50),
    ( 6, 'Goal',        'Inventory back above 95% of the estate', 'Weekly figures to the operations director.', 'rowan', 9),
    ( 6, 'Risk',        'Confidence lost during the data centre move', 'Keep daily contact until figures hold for two weeks.', 'taylor', 6),
    ( 5, 'Risk',        'Rebuild project may run past the agreed hours', 'Agree extra time before the hours run out.', 'rowan', 7),
    ( 5, 'Goal',        'Licence manager on a supported server', '', 'rowan', 24),
    ( 9, 'Goal',        'One asset record per device in the service desk', '', 'jordan', 30),
    (10, 'Opportunity', 'Research licence tracking', '', 'samira', 42),
    (12, 'Stakeholder', 'Build the relationship with the new ITAM manager', 'Monthly session for the first quarter.', 'noor', 12),
    (12, 'Risk',        'Executive escalation on reporting', '', 'taylor', 8),
    (15, 'Goal',        'All stores reporting inventory', '', 'jordan', 28),
    (16, 'Objective',   'Named user figures agreed with finance each quarter', '', 'casey', 33),
    (19, 'Goal',        'Live on Snow Atlas with single sign-on by the spring', 'As agreed in the statement of work.', 'noor', 45),
    (19, 'Risk',        'Identity team has limited time', 'Book their days early.', 'jordan', 10),
    (102,'Risk',        'Licence server unreliable', 'Propose a rebuild on a supported version.', 'casey', 5),
    (102,'Goal',        'Data update complete before 7am every day', '', 'rowan', 25)
) v(n, kind, title, notes, who, days)
JOIN ac a ON a.n = v.n JOIN st s USING (who)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.account_savings (id, account_id, title, publisher, product, kind, status, potential_value, realised_value, realised_on, owner_user_id, source_note)
SELECT md5('demo-showcase-saving-' || v.n || '-' || v.title)::uuid, a.id, v.title, v.publisher, v.product, v.kind, v.status, v.potential, v.realised,
       CASE WHEN v.realised IS NOT NULL THEN pg_temp.day(-v.ago) END, (SELECT id FROM st WHERE who = 'samira'), v.note
FROM (VALUES
    ( 4, 'Unused design licences not renewed', 'Adobe', 'Creative Cloud', 'HardSaving', 'Realised', 18400, 17250, 120, 'Usage showed 46 licences unopened for six months.'),
    ( 4, 'Database edition moved down on test servers', 'Microsoft', 'SQL Server', 'HardSaving', 'Realised', 26000, 24800, 60, 'Test servers do not need Enterprise edition.'),
    ( 4, 'Audit shortfall avoided on research tools', 'Oracle', 'Database', 'CostAvoidance', 'Realised', 41000, 41000, 30, 'Options switched off before they were counted.'),
    ( 4, 'Visio and Project licences to be reclaimed', 'Microsoft', 'Visio', 'HardSaving', 'InProgress', 7600, NULL, 0, 'With department heads to confirm.'),
    ( 4, 'CAD licences could move to a shared pool', 'Autodesk', 'AutoCAD', 'CostAvoidance', 'Identified', 12500, NULL, 0, ''),
    ( 8, 'Duplicate project tools removed', 'Various', 'Project tools', 'HardSaving', 'Realised', 9200, 8700, 90, ''),
    (10, 'Leavers'' Microsoft 365 licences reclaimed', 'Microsoft', 'Microsoft 365', 'HardSaving', 'Realised', 31000, 28400, 45, 'Matched leavers against the directory.'),
    (12, 'Unused analytics seats', 'Various', 'Analytics', 'HardSaving', 'InProgress', 14800, NULL, 0, 'Part of the board report.'),
    ( 1, 'Oracle options disabled where not used', 'Oracle', 'Database options', 'CostAvoidance', 'InProgress', 96000, NULL, 0, 'Reduces the exposure in the audit.'),
    ( 9, 'Server licences right-sized after refresh', 'Microsoft', 'Windows Server', 'CostAvoidance', 'Identified', 8800, NULL, 0, ''),
    (15, 'Till software counted once per store', 'Various', 'Point of sale', 'CostAvoidance', 'Realised', 6400, 6400, 150, ''),
    (16, 'Named users corrected', 'Various', 'Clinical system', 'CostAvoidance', 'Realised', 22000, 22000, 23, 'Service accounts removed from the count.'),
    (102,'Retire the old reporting tool', 'Various', 'Reporting', 'HardSaving', 'Identified', 5200, NULL, 0, '')
) v(n, title, publisher, product, kind, status, potential, realised, ago, note)
JOIN ac a ON a.n = v.n
ON CONFLICT (id) DO NOTHING;

-- Services sold, and what each promises (so renewals have dates to decide by and nothing sits as "not promised")
INSERT INTO samsync.services (id, name, platform, if_silent, notice_amount, notice_unit, review_months, call_days)
SELECT md5('demo-showcase-service-' || v.k)::uuid, v.name, v.platform, v.silent, v.amount, v.unit, v.review, v.calls
FROM (VALUES
    (1, 'Sync Managed: Snow Atlas', 'Snow Atlas', 'Renews', 60, 'days', 3, 30),
    (2, 'Sync Managed: Snow License Manager', 'SLM', 'Ask', 3, 'months', 3, 30),
    (3, 'Platform support only', '', 'Stops', 30, 'days', 6, 60)
) v(k, name, platform, silent, amount, unit, review, calls)
ON CONFLICT DO NOTHING;

INSERT INTO samsync.service_promises (id, service_id, what, team, every_months, counts_as, position)
SELECT md5('demo-showcase-promise-' || v.k || '-' || v.pos)::uuid, s.id, v.what, v.team, v.every, v.counts, v.pos
FROM (VALUES
    (1, 1, 'Quarterly business review', 'cjt', 3, 'QBR'), (1, 2, 'Monthly platform check', 'tech', 1, ''), (1, 3, 'Licence position workshop', 'intel', 3, 'Workshop'),
    (2, 1, 'Quarterly business review', 'cjt', 3, 'QBR'), (2, 2, 'Monthly data update check', 'tech', 1, ''), (2, 3, 'Server patching review', 'tech', 3, ''),
    (3, 1, 'Six monthly catch-up call', 'cjt', 6, 'Call')
) v(k, pos, what, team, every, counts)
JOIN samsync.services s ON s.id = md5('demo-showcase-service-' || v.k)::uuid
ON CONFLICT (id) DO NOTHING;

UPDATE shared.account_renewals r SET service_id = s.id
FROM ac a JOIN samsync.services s ON s.id = md5('demo-showcase-service-' || CASE WHEN a.n % 7 = 0 THEN 3 WHEN a.n <= 8 OR a.n = 19 THEN 1 ELSE 2 END)::uuid
WHERE r.account_id = a.id AND r.service_id IS NULL;

INSERT INTO samsync.promise_log (id, account_id, promise_id, done_on, created_by_user_id)
SELECT DISTINCT ON (r.account_id, p.id) md5('demo-showcase-done-' || r.account_id || p.id)::uuid, r.account_id, p.id,
       pg_temp.day(-(4 + (a.n * 5 + p.position * 11) % 40)), (SELECT id FROM st WHERE who = 'jordan')
FROM shared.account_renewals r JOIN ac a ON a.id = r.account_id JOIN samsync.service_promises p ON p.service_id = r.service_id
-- some are still to do
WHERE (a.n + p.position) % 4 <> 0 AND a.n <> 19
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ renewals
-- The new customer's
INSERT INTO shared.account_renewals (id, account_id, billing_schedule, deal_length, start_date, end_date, license_count, note, renewal_value, service_id)
SELECT md5('demo-renewal-19')::uuid, a.id, 'Annual', '3 Year', pg_temp.day(-24), pg_temp.day(-24) + 1095, 1400, 'New agreement: onboarding under way', 61200,
       md5('demo-showcase-service-1')::uuid
FROM ac a WHERE a.n = 19
ON CONFLICT (id) DO NOTHING;

-- Story 2: the healthy renewal, a month out
UPDATE shared.account_renewals r SET owner_user_id = (SELECT id FROM st WHERE who = 'taylor'), next_action = 'Send the three year quote with the savings summary',
       next_action_due = pg_temp.day(4), answer = 'Staying', answered_on = pg_temp.day(-6), told_on = pg_temp.day(-20), told_by_user_id = (SELECT id FROM st WHERE who = 'taylor'),
       note = 'Wants a three year term'
FROM ac a WHERE r.id = md5('demo-renewal-4')::uuid AND a.n = 4 AND r.next_action IS NULL;

UPDATE shared.account_renewals r SET owner_user_id = (SELECT id FROM st WHERE who = CASE WHEN a.n % 2 = 0 THEN 'taylor' ELSE 'noor' END),
       next_action = (ARRAY['Book the renewal call','Confirm the device count','Send the quote','Agree the term with procurement','Review unused licences first'])[1 + a.n % 5],
       next_action_due = pg_temp.day(CASE WHEN a.n % 6 = 0 THEN -2 ELSE 3 + a.n END),
       answer = CASE WHEN a.n IN (8, 10, 15) THEN 'Staying' WHEN a.n IN (7, 14) THEN 'Not sure' END,
       answered_on = CASE WHEN a.n IN (8, 10, 15, 7, 14) THEN pg_temp.day(-a.n) END,
       told_on = CASE WHEN a.n IN (8, 10, 15, 7, 14) THEN pg_temp.day(-a.n - 12) END,
       outcome = CASE WHEN a.n IN (2, 7) THEN 'At risk' ELSE r.outcome END
FROM ac a WHERE r.account_id = a.id AND r.id = md5('demo-renewal-' || a.n)::uuid AND r.next_action IS NULL AND NOT r.is_expired;
UPDATE shared.account_renewals SET outcome = 'Renewed', outcome_at = pg_temp.ts(-20, 12)
WHERE id = md5('demo-renewal-1')::uuid AND outcome = 'Open';

-- Story 2 is near renewal but not late with it
UPDATE shared.account_renewals r SET start_date = pg_temp.today() - 1020, end_date = pg_temp.today() + 75, is_notice_served = false, is_expired = false
FROM ac a WHERE a.n = 4 AND r.id = md5('demo-renewal-4')::uuid AND r.end_date < pg_temp.today() + 60;
UPDATE samsync.account_profiles p SET next_renewal_date = pg_temp.today() + 75 FROM ac a WHERE p.account_id = a.id AND a.n = 4;

-- ------------------------------------------------------------ playbooks under way, with their tasks
INSERT INTO samsync.account_playbooks (id, account_id, playbook_id, playbook_name, started_at, started_by_user_id)
SELECT md5('demo-showcase-run-' || v.n)::uuid, a.id, v.playbook, v.name, pg_temp.ts(-v.ago, 9), (SELECT id FROM st WHERE who = v.who)
FROM (VALUES
    (6, '6560a000-0000-4000-8000-000000000001'::uuid, 'Recovery', 18, 'rowan'),
    (7, '6560a000-0000-4000-8000-000000000001'::uuid, 'Recovery', 8, 'rowan'),
    (4, '6560a000-0000-4000-8000-000000000003'::uuid, 'Renewal prep', 25, 'taylor')
) v(n, playbook, name, ago, who)
JOIN ac a ON a.n = v.n
ON CONFLICT DO NOTHING;

INSERT INTO samsync.consultancy_tasks (id, playbook_run_id, assigned_user_id, task_name, status_code, booked_at, created_at, updated_at)
SELECT md5('demo-showcase-pbtask-' || v.n || '-' || v.k)::uuid, r.id, p.sam_support_user_id, v.task || ': ' || a.name, v.status,
       pg_temp.day(v.due)::timestamp AT TIME ZONE 'UTC', r.started_at, r.started_at
FROM (VALUES
    (6, 1, 'Review what pulled the health score down', 'Completed', -17), (6, 2, 'Call the customer', 'Completed', -15),
    (6, 3, 'Agree a recovery plan with the customer', 'Completed', -8), (6, 4, 'Check the health score again', 'New', 8),
    (7, 1, 'Review what pulled the health score down', 'Completed', -7), (7, 2, 'Call the customer', 'Completed', -5),
    (7, 3, 'Agree a recovery plan with the customer', 'In Progress', 2), (7, 4, 'Check the health score again', 'New', 22),
    (4, 1, 'Check licence use against what is up for renewal', 'Completed', -18), (4, 2, 'Review the renewal with the customer', 'Completed', -4),
    (4, 3, 'Confirm the quote and the decide-by date', 'In Progress', 14)
) v(n, k, task, status, due)
JOIN samsync.account_playbooks r ON r.id = md5('demo-showcase-run-' || v.n)::uuid
JOIN ac a ON a.n = v.n
JOIN samsync.account_profiles p ON p.account_id = a.id
ON CONFLICT DO NOTHING;

-- The consultancy seed's review dates that land on a day off
UPDATE samsync.account_plan_items SET review_date = pg_temp.day(review_date - pg_temp.today())
WHERE (extract(isodow FROM review_date) > 5 OR to_char(review_date, 'MM-DD') IN ('12-25', '12-26', '12-28', '01-01'))
  AND id IN (SELECT md5('demo-plan-' || n || '-' || k)::uuid FROM generate_series(1, 19) n, unnest(ARRAY['Goal', 'Objective', 'Risk', 'Opportunity', 'Stakeholder']) k);

-- ------------------------------------------------------------ licence positions that move (12 weeks, SLM customers)
INSERT INTO shared.licence_positions (account_id, source, publisher, snapshot_date, licences_owned, licences_required, shortfall)
SELECT a.id, 'SnowSLM', v.publisher, pg_temp.today() - w * 7, v.owned, r.required, greatest(r.required - v.owned, 0)
FROM ac a
CROSS JOIN LATERAL (VALUES ('Microsoft', 400 + a.n * 30, 3), ('Adobe', 60 + a.n * 4, 1), ('Oracle', 40 + a.n * 2, 2)) v(publisher, owned, seed)
CROSS JOIN generate_series(0, 11) w
CROSS JOIN LATERAL (SELECT round(v.owned * (0.86 + ((a.n + v.seed) % 5) * 0.04 - w * 0.006 * ((a.n + v.seed) % 3)))::int AS required) r
WHERE a.n BETWEEN 9 AND 18
ON CONFLICT DO NOTHING;

INSERT INTO shared.usage_anomalies (id, account_id, source, metric, value, usual, low, high, reading_date, detected_on)
SELECT md5('demo-showcase-anomaly-' || v.n || v.metric)::uuid, a.id, v.source, v.metric, v.value, v.usual, v.low, v.high, pg_temp.day(-v.ago), pg_temp.day(-v.ago)
FROM (VALUES
    ( 6, 'SnowAtlas', 'devices_reporting', 1490, 2100, 2040, 2180, 2),
    ( 7, 'SnowAtlas', 'devices_reporting',  290,  410,  395,  430, 3),
    (14, 'SnowSLM',   'devices_total',     1210,  985,  960, 1010, 1)
) v(n, source, metric, value, usual, low, high, ago)
JOIN ac a ON a.n = v.n
ON CONFLICT DO NOTHING;

INSERT INTO shared.risk_factors_known (account_id, factor, facts, reason, marked_by_user_id)
SELECT c.account_id, 'championQuiet', to_char(max(c.application_last_active_at) AT TIME ZONE 'UTC', 'YYYY-MM-DD'),
       'Champion is on long leave. Their deputy is covering.', (SELECT id FROM st WHERE who = 'taylor')
FROM shared.contacts c JOIN ac a ON a.id = c.account_id AND a.n = 14
WHERE c.stakeholder_role = 'Champion'
GROUP BY c.account_id HAVING max(c.application_last_active_at) IS NOT NULL
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ story 4: the audit
INSERT INTO samsync.vendor_audits (id, account_id, publisher, auditor, notice_date, scope, status, exposure_value, settled_value, created_by_user_id)
SELECT md5('demo-showcase-audit-' || v.n)::uuid, a.id, v.publisher, v.auditor, pg_temp.day(-v.ago), v.scope, v.status, v.exposure, v.settled, (SELECT id FROM st WHERE who = 'samira')
FROM (VALUES
    ( 1, 'Oracle', 'Publisher licence services', 24, 'Database Enterprise Edition and options on all production and test hosts', 'DataCollection', 184000, NULL::numeric),
    ( 9, 'Autodesk', 'Publisher compliance team', 190, 'Design products across two offices', 'Closed', 27000, 8400)
) v(n, publisher, auditor, ago, scope, status, exposure, settled)
JOIN ac a ON a.n = v.n
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.vendor_audit_milestones (id, audit_id, title, due_date, done_on)
SELECT md5('demo-showcase-milestone-' || v.n || '-' || v.k)::uuid, a.id, v.title, pg_temp.day(v.due), CASE WHEN v.done IS NOT NULL THEN pg_temp.day(v.done) END
FROM (VALUES
    (1, 1, 'Acknowledge the audit notice', -20, -21), (1, 2, 'Agree the scope in writing', -12, -12), (1, 3, 'Collect database host and option data', 6, NULL),
    (1, 4, 'Internal review of the position', 16, NULL), (1, 5, 'Send data to the auditor', 27, NULL), (1, 6, 'Review the draft findings', 55, NULL),
    (9, 1, 'Send inventory to the auditor', -160, -161), (9, 2, 'Settle and close', -100, -104)
) v(n, k, title, due, done)
JOIN samsync.vendor_audits a ON a.id = md5('demo-showcase-audit-' || v.n)::uuid
ON CONFLICT (id) DO NOTHING;

-- ============================================================ stage two: projects, calendar, documents, problems
-- ------------------------------------------------------------ the plain projects get tasks, time and notes
CREATE TEMP TABLE steps ON COMMIT DROP AS
SELECT * FROM (VALUES
    ('Healthcheck', 1, 0.25, 'Collect platform and server details'), ('Healthcheck', 2, 0.5, 'Review configuration and licence data'),
    ('Healthcheck', 3, 0.25, 'Write up findings and recommendations'),
    ('Buildsheet', 1, 0.5, 'Build and configure the servers'), ('Buildsheet', 2, 0.25, 'Set up connectors and users'), ('Buildsheet', 3, 0.25, 'Write the build sheet'),
    ('Upgrade', 1, 0.25, 'Back up and plan the upgrade'), ('Upgrade', 2, 0.5, 'Upgrade the platform'), ('Upgrade', 3, 0.25, 'Test and hand over'),
    ('Scoping', 1, 0.25, 'Scoping workshop'), ('Scoping', 2, 0.5, 'Size the work'), ('Scoping', 3, 0.25, 'Send the proposal')
) v(work_type, k, share, name);

CREATE TEMP TABLE pp ON COMMIT DROP AS
SELECT p.id, p.status_code, p.work_type_code, p.estimated_hours, a.n,
       (SELECT id FROM st WHERE who = (ARRAY['jordan', 'rowan', 'alex'])[1 + a.n % 3]) AS consultant
FROM ac a JOIN samsync.consultancy_projects p ON p.id = md5('demo-project-' || a.n)::uuid
WHERE a.n <= 18 AND p.status_code <> 'Cancelled';

UPDATE samsync.consultancy_projects p SET consultant_user_id = x.consultant,
       due_on = pg_temp.day(CASE x.status_code WHEN 'Completed' THEN -14 - x.n WHEN 'Awaiting Sign-Off' THEN 2 + x.n % 5 WHEN 'New' THEN 30 + x.n ELSE 6 + x.n END),
       booked_at = pg_temp.ts(CASE x.status_code WHEN 'New' THEN -5 - x.n ELSE -30 - x.n END, 10), updated_at = now(),
       waiting_on = CASE WHEN x.status_code = 'Awaiting Sign-Off' THEN 'the customer to sign off' ELSE p.waiting_on END,
       -- already told, so the hours check sends nothing
       time_alerted = CASE WHEN x.n = 13 THEN 'Over' ELSE p.time_alerted END
FROM pp x WHERE p.id = x.id AND p.due_on IS NULL;

INSERT INTO samsync.consultancy_tasks (id, project_id, assigned_user_id, task_name, status_code, estimated_hours, actual_hours, booked_at, sort_order, created_at, updated_at)
SELECT md5('demo-showcase-task-' || p.n || '-' || s.k)::uuid, p.id, p.consultant, s.name, t.status, round(p.estimated_hours * s.share, 2),
       CASE WHEN t.status = 'Completed' THEN round(p.estimated_hours * s.share * CASE WHEN p.n = 13 THEN 1.6 ELSE 0.9 END, 1)
            WHEN t.status = 'In Progress' AND p.n = 13 THEN round(p.estimated_hours * s.share * 0.9, 1) END,
       pg_temp.ts(CASE t.status WHEN 'Completed' THEN -28 + s.k * 6 - p.n % 5 WHEN 'In Progress' THEN 1 + p.n % 4 ELSE 8 + s.k * 3 + p.n % 7 END, 9),
       s.k * 10, pg_temp.ts(-35, 9), pg_temp.ts(-3, 9)
FROM pp p JOIN steps s ON s.work_type = p.work_type_code
CROSS JOIN LATERAL (SELECT CASE p.status_code WHEN 'Completed' THEN 'Completed' WHEN 'Awaiting Sign-Off' THEN 'Completed' WHEN 'New' THEN 'New'
                           ELSE (ARRAY['Completed', 'In Progress', 'New'])[s.k] END AS status) t
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ story 5: Lamna, set up from its statement of work
INSERT INTO samsync.consultancy_projects (id, account_id, consultant_user_id, cjt_user_id, project_name, status_code, work_type_code, is_chargeable,
    revenue, gross_profit, order_ref, booked_at, sow_required, sow_locked_at, due_on, created_at, updated_at, created_by_user_id)
SELECT md5('demo-showcase-project-19')::uuid, a.id, (SELECT id FROM st WHERE who = 'jordan'), (SELECT id FROM st WHERE who = 'noor'),
       a.name || ' Snow Atlas onboarding', 'In Progress', 'Implementation', true, 6800, 2900, 'ORD-DEMO-4100', pg_temp.ts(-21, 10), true, pg_temp.ts(-13, 15),
       pg_temp.day(32), pg_temp.ts(-22, 9), pg_temp.ts(-2, 9), (SELECT id FROM st WHERE who = 'jordan')
FROM ac a WHERE a.n = 19
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.sow_lines (id, project_id, version, kind, item_type, item, quantity, happened_on, agreed_by_contact_id, recorded_by_user_id)
SELECT md5('demo-showcase-sow-line-' || v.kind || v.item_type || v.item)::uuid, p.id, 1, v.kind, v.item_type, v.item, v.quantity, pg_temp.day(-v.ago),
       CASE WHEN v.kind = 'Signed' THEN md5('demo-contact-19')::uuid END, p.consultant_user_id
FROM (VALUES
    ('Agreed', 'Platform', 'Snow Atlas', NULL::int, 15), ('Agreed', 'SSO', 'Entra ID', NULL, 15), ('Agreed', 'Connector', 'Microsoft 365', NULL, 15),
    ('Agreed', 'Connector', 'Intune', NULL, 15), ('Agreed', 'Devices', '', 1400, 15), ('Signed', '', '', NULL, 13)
) v(kind, item_type, item, quantity, ago)
JOIN samsync.consultancy_projects p ON p.id = md5('demo-showcase-project-19')::uuid
ON CONFLICT (id) DO NOTHING;

-- The tasks SowRules.Tasks makes for those lines (DemoSeedTests checks it)
INSERT INTO samsync.consultancy_tasks (id, project_id, assigned_user_id, task_name, status_code, estimated_hours, actual_hours, booked_at, sort_order,
    sow_key, sow_version, sow_out_of_date, created_at, updated_at, created_by_user_id)
SELECT md5('demo-showcase-sow-task-' || v.key)::uuid, p.id, p.consultant_user_id, v.name, v.status, v.hours, v.actual,
       CASE WHEN v.booked IS NOT NULL THEN pg_temp.ts(v.booked, 9) END, v.sort, v.key, 1, false, pg_temp.ts(-21, 10), pg_temp.ts(-2, 9), p.consultant_user_id
FROM (VALUES
    ('sow', 'Create the statement of work', 'Completed', 2, 2::numeric, NULL::int, 10000),
    ('platform:snow atlas', 'Set up Snow Atlas', 'In Progress', 4, NULL, 0, 30000),
    ('sso:entra id', 'Set up single sign-on and user access (Entra ID)', 'New', 1, NULL, 3, 40000),
    ('connector:intune', 'Set up Intune connector', 'New', 1, NULL, 6, 60000),
    ('connector:microsoft 365', 'Set up Microsoft 365 connector', 'New', 1, NULL, 8, 60010),
    ('test:platform:snow atlas', 'Test Snow Atlas', 'New', 0.5, NULL, 14, 90000),
    ('test:sso', 'Test user access after single sign-on', 'New', 0.5, NULL, 15, 90010),
    ('test:connector:intune', 'Test Intune connector', 'New', 0.5, NULL, 16, 90020),
    ('test:connector:microsoft 365', 'Test Microsoft 365 connector', 'New', 0.5, NULL, 17, 90030),
    ('build', 'Create the build sheet', 'New', 2, NULL, 22, 100000)
) v(key, name, status, hours, actual, booked, sort)
JOIN samsync.consultancy_projects p ON p.id = md5('demo-showcase-project-19')::uuid
ON CONFLICT DO NOTHING;

UPDATE samsync.consultancy_projects c SET estimated_hours = (SELECT sum(estimated_hours) FROM samsync.consultancy_tasks t WHERE t.project_id = c.id)
WHERE c.id = md5('demo-showcase-project-19')::uuid AND c.estimated_hours = 0;

-- ------------------------------------------------------------ story 3: Alpine Ski House is nearly out of hours
UPDATE samsync.consultancy_tasks SET actual_hours = 9.5, updated_at = now()
WHERE id = md5('demo-sow-task-4-platform:snow license manager')::uuid AND actual_hours = 6;
UPDATE samsync.consultancy_projects SET due_on = pg_temp.day(6), time_alerted = 'AtRisk', waiting_on = 'agreement on extra time'
WHERE id = md5('demo-sow-project-4')::uuid AND time_alerted = '';

-- Lamna's and Alpine's hours, and the contract they come off
INSERT INTO samsync.contract_hours (account_id, hours_per_period, period_months, period_start)
SELECT a.id, v.hours, 3, pg_temp.today() - 50 FROM (VALUES (5, 24), (6, 32), (19, 40)) v(n, hours) JOIN ac a ON a.n = v.n
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO samsync.time_entries (id, account_id, user_id, entry_date, hours, note)
SELECT md5('demo-showcase-time-' || v.k)::uuid, a.id, s.id, pg_temp.day(-v.ago), v.hours, v.note
FROM (VALUES
    (1, 5, 'rowan', 27, 4, 'New server build'), (2, 5, 'rowan', 20, 6.5, 'Database restore and patching'), (3, 5, 'jordan', 13, 3, 'Connector rework'),
    (4, 5, 'rowan', 6, 5, 'Data update job tuning'), (5, 6, 'jordan', 17, 4, 'Collector moves'), (6, 6, 'rowan', 10, 3.5, 'Connector troubleshooting'),
    (7, 6, 'jordan', 3, 2, 'Weekly gap report'), (8, 19, 'noor', 12, 1.5, 'Kick-off'), (9, 19, 'jordan', 4, 3, 'Tenant setup'),
    (10, 4, 'taylor', 8, 2, 'Savings summary'), (11, 4, 'jordan', 22, 3, 'Quarterly licence reclaim'), (12, 1, 'samira', 2, 3.5, 'Audit data plan')
) v(k, n, who, ago, hours, note)
JOIN ac a ON a.n = v.n JOIN st s USING (who)
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.timeline_notes (id, entity_type, entity_id, author_user_id, body, created_at, updated_at)
SELECT md5('demo-showcase-pnote-' || v.k)::uuid, 'Project', p.id, s.id, v.body, pg_temp.ts(-v.ago, 15), pg_temp.ts(-v.ago, 15)
FROM (VALUES
    (1, 'demo-showcase-project-19', 'noor',   12, 'Kick-off held. Plan shared and dates agreed.'),
    (2, 'demo-showcase-project-19', 'jordan',  4, 'Tenant is ready. Waiting for their identity team before single sign-on.'),
    (3, 'demo-sow-project-4',       'rowan',   6, 'Database restore used most of the remaining time. Two connector tasks still to do.'),
    (4, 'demo-sow-project-4',       'rowan',   2, 'Account manager is agreeing extra time with their Head of IT.'),
    (5, 'demo-project-13',          'rowan',   5, 'Over the estimate: the old servers needed patching first.'),
    (6, 'demo-project-7',           'jordan', 18, 'Delivered inside the estimate and on the date.')
) v(k, project, who, ago, body)
JOIN samsync.consultancy_projects p ON p.id = md5(v.project)::uuid
JOIN st s USING (who)
ON CONFLICT (id) DO NOTHING;

-- Notes the consultancy seed put on the wrong story
UPDATE shared.timeline_notes n SET entity_id = a.id, body = 'Data centre move finished last month; inventory gaps being worked through.'
FROM ac a WHERE a.n = 6 AND n.id = md5('demo-note-4')::uuid AND n.body LIKE 'Data centre move finishes%';
UPDATE shared.timeline_notes SET body = 'Audit notice has arrived. One point of contact agreed on their side.'
WHERE id = md5('demo-note-1')::uuid AND body LIKE 'Kick-off booked.%';
UPDATE samsync.calendar_events e SET title = a.name || ': audit planning call', event_type = 'Call'
FROM ac a WHERE a.n = 1 AND e.id = md5('demo-event-1')::uuid AND e.title LIKE '%kick-off call';

-- ------------------------------------------------------------ the consultancy seed's dates that land on a day off
CREATE FUNCTION pg_temp.off(d date) RETURNS boolean LANGUAGE sql IMMUTABLE AS
$$ SELECT extract(isodow FROM d) > 5 OR to_char(d, 'MM-DD') IN ('12-25', '12-26', '12-28', '01-01') $$;

UPDATE samsync.calendar_events e SET scheduled_date = pg_temp.day(e.scheduled_date - pg_temp.today()),
       starts_at = (pg_temp.day(e.scheduled_date - pg_temp.today()) + (e.starts_at AT TIME ZONE 'Europe/London')::time) AT TIME ZONE 'Europe/London'
WHERE pg_temp.off(e.scheduled_date) AND e.id IN (SELECT md5('demo-event-' || n)::uuid FROM generate_series(1, 10) n);
UPDATE samsync.time_entries SET entry_date = pg_temp.day(entry_date - pg_temp.today())
WHERE pg_temp.off(entry_date) AND id IN (SELECT md5('demo-time-' || n)::uuid FROM generate_series(1, 7) n);
UPDATE samsync.consultancy_tasks t SET booked_at = (pg_temp.day((t.booked_at AT TIME ZONE 'Europe/London')::date - pg_temp.today()) + time '09:00') AT TIME ZONE 'Europe/London'
WHERE t.project_id IN (SELECT md5('demo-sow-project-' || k)::uuid FROM generate_series(1, 7) k) AND pg_temp.off((t.booked_at AT TIME ZONE 'Europe/London')::date);
UPDATE samsync.consultancy_projects SET due_on = pg_temp.day(due_on - pg_temp.today())
WHERE id IN (SELECT md5('demo-sow-project-' || k)::uuid FROM generate_series(1, 7) k) AND pg_temp.off(due_on);

-- ------------------------------------------------------------ a month of diary either side of today
CREATE TEMP TABLE days ON COMMIT DROP AS
SELECT d::date AS day, (row_number() OVER (ORDER BY d))::int AS i
FROM generate_series(pg_temp.today() - 30, pg_temp.today() + 32, interval '1 day') d
WHERE NOT pg_temp.off(d::date);

-- Two or three a day, each for a different person, at set hours
INSERT INTO samsync.calendar_events (id, account_id, title, event_type, scheduled_date, status, starts_at, duration_minutes, organiser_user_id, created_by_user_id)
SELECT md5('demo-showcase-event-' || d.i || '-' || k)::uuid, a.id, a.name || ': ' || m.title, m.type, d.day,
       CASE WHEN d.day < pg_temp.today() THEN CASE WHEN (d.i + k) % 17 = 0 THEN 'Cancelled' ELSE 'Completed' END WHEN (d.i + k) % 3 = 0 THEN 'Planned' ELSE 'Confirmed' END,
       (d.day + make_time(CASE k WHEN 1 THEN 9 + d.i % 2 WHEN 2 THEN 11 + d.i % 2 ELSE 14 + d.i % 2 END, CASE WHEN d.i % 3 = 0 THEN 30 ELSE 0 END, 0)) AT TIME ZONE 'Europe/London',
       m.minutes, s.id, s.id
FROM days d
CROSS JOIN generate_series(1, 3) k
JOIN LATERAL (SELECT (ARRAY['jordan', 'taylor', 'rowan', 'noor', 'samira', 'casey', 'alex'])[1 + (d.i * 3 + k) % 7] AS who) w ON true
JOIN st s ON s.who = w.who
JOIN ac a ON a.n = 1 + (d.i * 5 + k * 7) % 19
CROSS JOIN LATERAL (SELECT * FROM (VALUES
    (0, 'platform check', 'Check-in', 30), (1, 'catch-up call', 'Call', 30), (2, 'quarterly review', 'QBR', 90), (3, 'configuration session', 'Session', 60),
    (4, 'healthcheck', 'Healthcheck', 120), (5, 'working time', 'Consultancy', 120), (6, 'licence position workshop', 'Session', 90), (7, 'renewal call', 'Call', 45)
) t(j, title, type, minutes) WHERE t.j = (d.i + k * 3) % 8) m
WHERE (k < 3 OR d.i % 2 = 0)
  AND NOT EXISTS (SELECT 1 FROM samsync.calendar_events o WHERE o.organiser_user_id = s.id AND o.scheduled_date = d.day
                  AND o.id <> md5('demo-showcase-event-' || d.i || '-' || k)::uuid)
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ problems: root causes and their cases
INSERT INTO samsync.problems (id, title, description, status, owner_user_id, product, root_cause, workaround, created_at, resolved_at, created_by_user_id)
SELECT md5('demo-showcase-problem-' || v.k)::uuid, v.title, v.description, v.status, s.id, v.product, v.root_cause, v.workaround, pg_temp.ts(-v.ago, 11),
       CASE WHEN v.status = 'Resolved' THEN pg_temp.ts(-v.ago + 20, 16) END, s.id
FROM (VALUES
    (1, 'Virtual servers missing after a data centre move', 'Inventory drops when hosts move to a new management server.', 'Known error', 'rowan', 'Snow Atlas',
        'The virtualisation connector keeps the old management server address.', 'Update the connector address and rights as part of the move plan.', 15),
    (2, 'Core counts wrong on rebuilt virtual hosts', 'Rebuilt hosts report half their cores.', 'Investigating', 'jordan', 'Snow License Manager Core',
        '', 'Correct the figures by hand until the fix is released.', 6),
    (3, 'Data update jobs slow after a server rebuild', 'Nightly jobs take far longer on a rebuilt licence server.', 'Resolved', 'rowan', 'Snow License Manager Core',
        'Database maintenance jobs were not moved to the new server.', 'Recreate the maintenance jobs.', 120)
) v(k, title, description, status, who, product, root_cause, workaround, ago)
JOIN st s USING (who)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.problem_cases (problem_id, case_id)
SELECT md5('demo-showcase-problem-' || v.k)::uuid, c.id
FROM (VALUES (1, 16), (1, 17), (2, 66), (3, 13), (3, 90)) v(k, i) JOIN cs2 c USING (i)
ON CONFLICT DO NOTHING;
-- the sync-timeout problem had an agreements upload linked to it
DELETE FROM samsync.problem_cases WHERE problem_id = md5('demo-problem-2')::uuid AND case_id = md5('demo-case-9-2')::uuid;
INSERT INTO samsync.problem_cases (problem_id, case_id)
SELECT md5('demo-problem-2')::uuid, id FROM cs2 WHERE i = 25 ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ release notes: made-up samples, not any publisher's text
INSERT INTO shared.vendor_release_notes (id, vendor, url, product_slug, product_name, page_slug, title, content_text, content_html, content_sha256, first_seen_at, last_changed_at, last_checked_at)
SELECT md5('demo-showcase-release-' || v.slug)::uuid, 'Flexera', 'https://releases.example.com/' || v.slug || '/' || v.page || '/', v.slug, v.name, v.page,
       v.name || ' (made-up sample)', x.body, '', md5(x.body), pg_temp.ts(-60, 9), pg_temp.ts(-v.ago, 9), pg_temp.ts(-1, 9)
FROM (VALUES
    ('snow-atlas-demo', 'platform', 'Snow Atlas (demo)', '26.12.0', '26.11.0', 9, 'Scheduled reports can be sent to a shared mailbox.', 'Faster loading of the applications list.'),
    ('license-manager-demo', 'core', 'Snow License Manager (demo)', '9.40.0', '9.39.1', 24, 'Processor metrics show the hosts behind each total.', 'Fixes a data update job that could stop on a locked file.'),
    ('inventory-agent-demo', 'windows-agent', 'Snow Inventory Agent for Windows (demo)', '7.8.0', '7.7.2', 40, 'Smaller scan files on laptops.', 'Fixes an agent that stopped after upgrade on some builds.')
) v(slug, page, name, latest, previous, ago, news, fix)
CROSS JOIN LATERAL (SELECT v.latest || E'\nRelease date: ' || to_char(pg_temp.today() - v.ago, 'YYYY-MM-DD') || E'\nMade-up sample for the demo.\n' || v.news
    || E'\n' || v.previous || E'\nRelease date: ' || to_char(pg_temp.today() - v.ago - 75, 'YYYY-MM-DD') || E'\n' || v.fix AS body) x
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ documents
-- The consultancy seed's statements of work read as finished ones
UPDATE samsync.documents d SET assessment_metrics_json = jsonb_set(d.assessment_metrics_json::jsonb, '{answers,overview_text}',
           to_jsonb(a.name || ' has asked for help setting up and configuring its software asset management platform, connecting its main data sources and handing it over to the internal team.'))
FROM shared.accounts a
WHERE a.id = d.account_id AND d.assessment_metrics_json::jsonb #>> '{answers,overview_text}' = 'Made-up demo statement of work.';
UPDATE samsync.documents d SET status = 'Final', review_status = 'Approved', reviewed_at = pg_temp.ts(-10, 12), reviewed_by_user_id = (SELECT id FROM st WHERE who = 'rowan')
WHERE d.id IN (SELECT md5('demo-sow-doc-' || k)::uuid FROM unnest(ARRAY[3, 4, 5, 7]) k) AND d.review_status IS NULL AND d.status = 'Draft';

CREATE TEMP TABLE doc ON COMMIT DROP AS
SELECT md5('demo-showcase-doc-' || v.k)::uuid AS id, v.*, a.id AS account_id, a.name AS account_name
FROM (VALUES
    (1,  4,   'Atlas Healthcheck',        'annual healthcheck',   'Final', 'Approved',          12, 'jordan', 'demo-sow-project-4-none',  2100, 2150),
    (2,  102, 'Classic Snow Healthcheck', 'licence server healthcheck', 'Draft', 'In review',    3, 'casey',  'none',                     1850, 2000),
    (3,  19,  'Atlas Buildsheet',         'build sheet',          'Draft', NULL,                 1, 'jordan', 'demo-showcase-project-19', 620, 1400),
    (4,  11,  'Classic Snow BuildSheet',  'build sheet',          'Final', 'Approved',          45, 'rowan',  'none',                     940, 1000),
    (5,  6,   'Atlas Healthcheck',        'recovery healthcheck', 'Draft', 'Changes requested',  5, 'jordan', 'none',                     1490, 2200)
) v(k, n, format, label, status, review, ago, who, project, inventoried, licensed)
JOIN ac a ON a.n = v.n;

INSERT INTO samsync.documents (id, account_id, project_id, consultant_user_id, document_name, document_date, document_format, template_id, status, review_status,
    review_submitted_at, review_submitted_by_user_id, reviewed_at, reviewed_by_user_id, review_note, inventoried_devices, portal_url, portal_auth_method,
    compliant_applications, overlicensed_applications, underlicensed_applications, support_cases_12m,
    signoff_json, assessment_metrics_json, agents_json, currencies_json, section_flags_json, created_by_user_id, created_at, updated_at)
SELECT d.id, d.account_id, (SELECT id FROM samsync.consultancy_projects p WHERE p.id = md5(d.project)::uuid), s.id, d.account_name || ' ' || d.label,
       pg_temp.day(-d.ago), d.format,
       (SELECT t.id FROM shared.document_templates t WHERE t.name = d.format LIMIT 1), d.status, d.review,
       CASE WHEN d.review IS NOT NULL THEN pg_temp.ts(-d.ago, 16) END, CASE WHEN d.review IS NOT NULL THEN s.id END,
       CASE WHEN d.review IN ('Approved', 'Changes requested') THEN pg_temp.ts(-greatest(d.ago - 1, 0), 11) END,
       CASE WHEN d.review IN ('Approved', 'Changes requested') THEN (SELECT id FROM st WHERE who = 'alex') END,
       CASE WHEN d.review = 'Changes requested' THEN 'Add the figures from the new cluster before this goes out.' END,
       d.inventoried, 'https://portal.example.com', 'SSO', 112, 14, CASE WHEN d.n = 6 THEN 9 ELSE 3 END,
       (SELECT count(*) FROM shared.cases c WHERE c.account_id = d.account_id AND NOT c.is_vendor_case),
       jsonb_build_object('orderReference', 'ORD-DEMO-' || (5000 + d.k), 'purchaseOrderNumber', 'PO-DEMO-' || (7000 + d.k), 'scopeOfWorkName', d.account_name || ' ' || d.label,
           'detailsOfWork', 'Reviewed the platform, its connectors and the licence data with the customer''s asset team, and agreed the actions below.',
           'projectTasks', jsonb_build_array(
               jsonb_build_object('taskName', 'Platform and connector settings', 'version', '1.0', 'taskStatus', 'Completed'),
               jsonb_build_object('taskName', 'Inventory coverage and data quality', 'version', '1.0', 'taskStatus', 'Completed'),
               jsonb_build_object('taskName', 'Users and access', 'version', '1.0', 'taskStatus', CASE WHEN d.status = 'Final' THEN 'Completed' ELSE 'In Progress' END),
               jsonb_build_object('taskName', 'Handover to the customer', 'version', '1.0', 'taskStatus', CASE WHEN d.status = 'Final' THEN 'Completed' ELSE 'Not started' END))),
       jsonb_build_object('overviewLicensedDevices', d.licensed, 'overviewRenewalDate', to_char(pg_temp.day(200), 'YYYY-MM-DD'), 'overviewSupportCases12M', 8,
           'atlasSettings', jsonb_build_object('portalAuthMethod', 'SSO', 'externalAccess', 'Disabled', 'deviceQuarantineDays', 90, 'userQuarantineDays', 90,
               'adDiscoveryPeriodDays', 1, 'historicSoftwareUsageMeteringMonths', 12, 'saveIncompleteLicenses', false, 'licenseExternalIdUsed', true),
           'smaccSettings', jsonb_build_object('portalUrl', 'https://portal.example.com', 'portalAuthMethod', 'SSO', 'adDeviceDiscovery', true, 'adUserDiscovery', true,
               'adDiscoveryPeriodDays', 1, 'cloudAppMetering', true, 'complianceCleanupActive', true, 'complianceCleanupMonths', 12, 'deviceQuarantineActive', true,
               'deviceQuarantineDays', 90, 'userQuarantineActive', true, 'userQuarantineDays', 90, 'quarantineAction', 'Archive')),
       jsonb_build_array(
           jsonb_build_object('agentName', 'Windows workstations', 'operatingSystem', 'Windows', 'agentVersion', '7.8.0', 'endpointAddress', 'https://collect.example.com',
               'loggingLevel', 'Information', 'installationsCount', round(d.inventoried * 0.85)),
           jsonb_build_object('agentName', 'Servers', 'operatingSystem', 'Windows Server', 'agentVersion', '7.8.0', 'endpointAddress', 'https://collect.example.com',
               'loggingLevel', 'Information', 'installationsCount', round(d.inventoried * 0.15))),
       jsonb_build_array(
           jsonb_build_object('name', 'GBP', 'description', 'Pound sterling', 'rate', '1.00', 'base', 'Yes', 'rag', 'Green', 'comment', 'Base currency'),
           jsonb_build_object('name', 'USD', 'description', 'US dollar', 'rate', '0.79', 'base', 'No', 'rag', 'Amber', 'comment', 'Review the rate each quarter')),
       jsonb_build_object('includeCoverLogo', true, 'includeSignOff', true, 'includeCustomerOverview', true, 'includeSnowServers', true,
           'includeSmaccSettings', d.format LIKE 'Classic%', 'includeAtlasPlatformSettings', d.format LIKE 'Atlas%', 'includeCurrencyManagement', true,
           'includeSnowAgents', true, 'includeHealthcheckAdvice', d.format LIKE '%Healthcheck', 'includePlatformUtilisation', true),
       s.id, pg_temp.ts(-d.ago - 2, 10), pg_temp.ts(-greatest(d.ago - 1, 0), 11)
FROM doc d JOIN st s USING (who)
ON CONFLICT (id) DO NOTHING;

-- Lamna's statement of work, signed
INSERT INTO samsync.documents (id, account_id, project_id, consultant_user_id, document_name, document_date, document_format, template_id, status, review_status,
    reviewed_at, reviewed_by_user_id, assessment_metrics_json, created_by_user_id)
SELECT md5('demo-showcase-sow-doc-19')::uuid, p.account_id, p.id, p.consultant_user_id, p.project_name || ' SOW', pg_temp.day(-15), 'Statement of Work',
       (SELECT t.id FROM shared.document_templates t WHERE t.template_key = 'statement-of-work'), 'Final', 'Approved', pg_temp.ts(-14, 11),
       (SELECT id FROM st WHERE who = 'rowan'),
       jsonb_build_object('answers', jsonb_build_object('products', jsonb_build_array('Snow Atlas'), 'connectors', jsonb_build_array('Microsoft 365', 'Intune'),
           'sso_provider', 'Entra ID', 'overview_text', 'Lamna Healthcare is moving to Snow Atlas and has asked for help setting it up, connecting Microsoft 365 and Intune, turning on single sign-on and handing it over to the internal team.')),
       p.consultant_user_id
FROM samsync.consultancy_projects p WHERE p.id = md5('demo-showcase-project-19')::uuid
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.document_recommendations (id, document_id, severity, title, comment, sort_order, created_by_user_id)
SELECT md5('demo-showcase-rec-' || d.k || '-' || v.sort)::uuid, d.id, v.severity, v.title, v.comment, v.sort, (SELECT id FROM st WHERE who = d.who)
FROM doc d
CROSS JOIN (VALUES
    (1, 'High', 'Close the gap in device coverage', 'Some devices have not sent a scan for more than 30 days. Check the agent is installed and can reach the collection address.'),
    (2, 'Medium', 'Upgrade older agents', 'Several devices run an older agent version. Include the upgrade in the next maintenance window.'),
    (3, 'Medium', 'Review unused licences each quarter', 'Design and project tools show licences with no use in 90 days. Agree who reclaims them.'),
    (4, 'Low', 'Tidy inactive users', 'Remove portal accounts for people who have left and confirm there is a second administrator.')
) v(sort, severity, title, comment)
WHERE d.format LIKE '%Healthcheck'
ON CONFLICT (id) DO NOTHING;

-- Every blank the templates still had, so a document prints finished
UPDATE samsync.documents d SET custom_fields_json = '{"Agent_AdditionalPackagesRequired": "None", "Agent_MeteringDays": "Monday to Friday", "Agent_MeteringTimings": "07:00 to 19:00", "Agent_ProxyAddress": "Not used", "Agent_SSLCertificate": "Issued by the customers certificate authority", "Agent_SSLVerify": "Enabled", "Agent_SaaSMetering": "Enabled", "Agent_SiteName": "Head office", "Agent_SpecificExcludeLocations": "Temporary folders", "Agent_SpecificIncludeFileType": ".exe", "Agent_SpecificIncludeLocations": "Program Files", "Atlas_ADDiscoveryPeriod": "1 day", "Atlas_AllowlistFileExtensions": ".exe, .msi", "Atlas_CheckIfExternalLicenseIDUnique": "Enabled", "Atlas_DataVisibilityBasedOnOrgStructure": "Enabled", "Atlas_DataVisibilityBasedOnOrganizationStructure": "Enabled", "Atlas_DaysBeforeRemovingInactiveDatacenters": "30", "Atlas_DenylistFileExtensions": ".tmp, .log", "Atlas_DeviceQuarantineDays": "90", "Atlas_DeviceQuarantineDeleteAction": "Archive", "Atlas_DeviceQuarantineDeleteActive": "Enabled", "Atlas_DeviceQuarantineDeleteDays": "90", "Atlas_EnableAllowListApplications": "Enabled", "Atlas_EnableAnonymousUserManagement": "Enabled", "Atlas_ExcludeMostFrequentUser": "Enabled", "Atlas_ExcludeMostRecentUser": "Enabled", "Atlas_ExternalAccessEnabled": "Enabled", "Atlas_HistoricSoftwareUsageMetering": "12 months", "Atlas_HistoricUserLoginDataRetentionPeriod": "12 months", "Atlas_RemoteDeviceDeleteDays": "90", "Atlas_RemoteDeviceQuarantineDays": "90", "Atlas_RemoteDeviceQuarantineDelete": "Archive", "Atlas_SaveIncompleteLicenses": "Enabled", "Atlas_UserAccountExclusions": "Service and test accounts", "Atlas_UserQuarantineDays": "90", "Atlas_UserQuarantineDeleteActive": "Enabled", "Atlas_UserQuarantineDeleteDays": "90", "Document_AddressAndPort": "collect.example.com : 443", "Document_AllowlistedApplicationsUsage": "In use", "Document_ApplicationsInstalledOnDenylistCount": "6", "Document_ApplicationsShownWithinPortalCount": "1250", "Document_CloudApplicationMeteringUsage": "In use", "Document_CloudBasedApplicationsCount": "46", "Document_CustomCompareValuesUsage": "In use", "Document_CustomObjectsUsage": "In use", "Document_DeleteOldFiles": "Enabled", "Document_DenylistedApplicationsUsage": "In use", "Document_Domain": "example.com", "Document_EnableSoftwareRecognitionUpdates": "Enabled", "Document_ExpiredAgreementsCount": "3", "Document_InventoriedDataCentresCount": "2", "Document_InventoriedVirtualMachinesCount": "420", "Document_LoggingLevel": "Information", "Document_MaxFileSize": "100 MB", "Document_NonInventoriedDevicesCount": "37", "Document_NotInventoriedVirtualMachinesCount": "420", "Document_NotificationsUsage": "In use", "Document_OutOfSupportOperatingSystemsCount": "18", "Document_ProjectComments": "Reviewed with the asset team; actions agreed.", "Document_ProxyAddress": "Not used", "Document_SIMVersion": "7.8.0", "Document_SMACCAutoUpdates": "Enabled", "Document_SchedulingAggregation": "Daily at 02:00", "Document_Sitename": "Head office", "Document_SnowInventoryServerAutoUpdates": "Enabled", "Document_SnowLicenseManagerAutoUpdates": "Enabled", "Document_UniqueAgreementsCount": "38", "Document_UniqueLicensesCount": "214", "Document_UseDefaultProxySettings": "Enabled", "Document_UseOfflineMode": "Enabled", "Document_Username": "svc-inventory", "SLM_AutoGenerateDatacenters": "Enabled", "SLM_DeviceQuarantine_ManagementActionDays": "90", "SLM_Quarantine_DeleteActive": "Enabled", "SLM_Quarantine_DeleteDays": "90", "SLM_UserQuarantine_DeleteActive": "Enabled", "SLM_UserQuarantine_DeleteDays": "90"}'::jsonb
FROM shared.accounts a
WHERE a.id = d.account_id AND d.document_format <> 'Statement of Work' AND coalesce(d.custom_fields_json::text, '{}') = '{}';
UPDATE samsync.documents d SET assessment_metrics_json = jsonb_set(d.assessment_metrics_json::jsonb, '{answers}', d.assessment_metrics_json::jsonb -> 'answers' || jsonb_build_object(
    'objectives', 'One trusted view of installed software and licences, kept up to date by the customer''s own team.',
    'outcome_text', 'The platform set up, its main data sources connected and the team able to run it.',
    'days_atlas_ih', '6', 'days_journey_ih', '1'))
WHERE d.document_format = 'Statement of Work' AND d.assessment_metrics_json::jsonb #>> '{answers,overview_text}' IS NOT NULL
  AND d.assessment_metrics_json::jsonb #>> '{answers,objectives}' IS NULL;

-- ============================================================ stage three: ORBIT
-- What SAM Intelligence keeps for a managed customer, this month and last. Shape: OrbitStore.IsService
INSERT INTO orbit.intel_service (account_id, month, record)
SELECT a.id, to_char(x.at, 'YYYY-MM'), jsonb_build_object('m', to_char(x.at, 'YYYY-MM'),
    'did', CASE WHEN x.back = 1 THEN jsonb_build_object('report', to_char(x.at - 6, 'YYYY-MM-DD'), 'call', to_char(x.at - 3, 'YYYY-MM-DD'), 'second', to_char(x.at - 1, 'YYYY-MM-DD'))
                WHEN a.n % 3 = 0 THEN '{}'::jsonb
                ELSE jsonb_build_object('report', to_char(pg_temp.day(-1 - a.n % 4), 'YYYY-MM-DD')) END,
    'own', jsonb_build_object(
        'Unused licences to reclaim', CASE WHEN x.back = 1 THEN jsonb_build_object('done', to_char(x.at - 2, 'YYYY-MM-DD'))
                                          ELSE jsonb_build_object('who', 'Samira Patel', 'by', to_char(pg_temp.day(4 + a.n % 9), 'YYYY-MM-DD')) END,
        'Devices not reporting', jsonb_build_object('who', 'Jordan Reed', 'by', to_char(pg_temp.day(CASE WHEN x.back = 1 THEN -20 ELSE 2 + a.n % 7 END), 'YYYY-MM-DD'))),
    'next', CASE WHEN x.back = 1 THEN '' ELSE to_char(pg_temp.day(3 + a.n % 14), 'YYYY-MM-DD') END,
    'ws', NULL)
FROM ac a
CROSS JOIN (VALUES (0, pg_temp.today()), (1, (date_trunc('month', pg_temp.today()) - interval '3 days')::date)) x(back, at)
WHERE a.n IN (1, 2, 4, 5, 6, 8, 10, 12, 15, 16, 102)
ON CONFLICT DO NOTHING;

COMMIT;
