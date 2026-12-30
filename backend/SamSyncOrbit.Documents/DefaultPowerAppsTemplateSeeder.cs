using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Documents;

public sealed record DefaultSeedBundle(
    IReadOnlyList<DocumentAsset> Assets,
    DocumentTheme DefaultTheme,
    IReadOnlyList<DocumentSectionBlock> Sections,
    IReadOnlyList<DocumentTemplate> Templates);

public static class DefaultPowerAppsTemplateSeeder
{
    public static readonly Guid LogoAssetId = Guid.Parse("70000000-0000-0000-0000-000000000001");
    public static readonly Guid BackgroundAssetId = Guid.Parse("70000000-0000-0000-0000-000000000002");
    public static readonly Guid SoftcatThemeId = Guid.Parse("71000000-0000-0000-0000-000000000001");

    public static async Task SeedDatabaseAsync(PlatformDbContext db, CancellationToken ct = default)
    {
        var bundle = BuildDefaultSeedData();

        // Phase 1: Assets (document_themes FKs reference document_assets)
        var existingAssets = await db.DocumentAssets.AsNoTracking()
            .Select(a => new { a.AssetKey, a.Id })
            .ToListAsync(ct);
        var assetIdsByKey = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingAssets)
        {
            assetIdsByKey.TryAdd(existing.AssetKey, existing.Id);
        }

        foreach (var asset in bundle.Assets)
        {
            if (!assetIdsByKey.ContainsKey(asset.AssetKey))
            {
                db.DocumentAssets.Add(asset);
                assetIdsByKey[asset.AssetKey] = asset.Id;
            }
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }

        // Phase 2: Default Theme (document_templates FKs reference document_themes)
        var existingThemeId = await db.DocumentThemes.AsNoTracking()
            .Where(t => t.Slug == bundle.DefaultTheme.Slug)
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync(ct);

        Guid? resolvedThemeId = existingThemeId;
        if (!existingThemeId.HasValue)
        {
            if (assetIdsByKey.TryGetValue("softcat-logo", out var logoId))
            {
                bundle.DefaultTheme.HeaderLogoAssetId = logoId;
            }
            if (assetIdsByKey.TryGetValue("softcat-cover-bg", out var bgId))
            {
                bundle.DefaultTheme.CoverBackgroundAssetId = bgId;
            }

            db.DocumentThemes.Add(bundle.DefaultTheme);
            await db.SaveChangesAsync(ct);
            resolvedThemeId = bundle.DefaultTheme.Id;
        }

        // Phase 3: Reusable Section Blocks & Document Templates
        var existingSectionKeys = await db.DocumentSectionBlocks.AsNoTracking()
            .Select(s => s.SectionKey)
            .ToListAsync(ct);
        var sectionKeySet = new HashSet<string>(existingSectionKeys, StringComparer.OrdinalIgnoreCase);

        foreach (var sec in bundle.Sections)
        {
            if (!sectionKeySet.Contains(sec.SectionKey))
            {
                db.DocumentSectionBlocks.Add(sec);
            }
        }

        var existingTemplateKeys = await db.DocumentTemplates.AsNoTracking()
            .Select(t => t.TemplateKey)
            .ToListAsync(ct);
        var templateKeySet = new HashSet<string>(existingTemplateKeys, StringComparer.OrdinalIgnoreCase);

        foreach (var tpl in bundle.Templates)
        {
            if (!templateKeySet.Contains(tpl.TemplateKey))
            {
                tpl.ThemeId = resolvedThemeId;
                db.DocumentTemplates.Add(tpl);
            }
        }

        await AddSowVatLineAsync(db, ct);

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }

    // SOW templates are only inserted when missing, so ones already stored need the VAT line added. The admin's other edits stay.
    private static async Task AddSowVatLineAsync(PlatformDbContext db, CancellationToken ct)
    {
        var stored = await db.DocumentTemplates
            .Where(t => t.TemplateKey == "statement-of-work" || t.TemplateKey == SowClauseLibrary.TemplateKey)
            .ToListAsync(ct);
        foreach (var tpl in stored.Where(t => !t.SchemaJson.Contains("supplier_vat_number")))
        {
            var schema = DocumentSchemaJson.DeserializeTemplate(tpl.SchemaJson);
            var agreement = schema.Sections.FirstOrDefault(s => s.SectionKey == "sow-agreement");
            if (agreement is null) continue;

            var vat = SowTemplate.VatTable(SowTemplate.Build().Sections.Single(s => s.SectionKey == "sow-agreement"));
            var details = agreement.Blocks.FirstOrDefault(b => b.StaticRows?.Any(r => r.Cells.Values.Any(c => c.Contains("answers.supplier_registered"))) == true);
            if (details is null) agreement.Blocks.Add(vat);
            else details.StaticRows!.AddRange(vat.StaticRows!);
            tpl.SchemaJson = DocumentSchemaJson.SerializeTemplate(schema);
            tpl.UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    public static Task SeedAsync(PlatformDbContext db, CancellationToken ct = default)
        => SeedDatabaseAsync(db, ct);

    public static DefaultSeedBundle BuildDefaultSeedData()
    {
        var now = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

        var logoBytes = LoadEmbeddedBytes("SamSyncOrbit.Documents.Assets.Logo.png");
        var bgBytes = LoadEmbeddedBytes("SamSyncOrbit.Documents.Assets.Background2.png");

        var logoAsset = new DocumentAsset
        {
            Id = LogoAssetId,
            AssetKey = "softcat-logo",
            Name = "Softcat Header Logo",
            FileName = "Logo.png",
            ContentType = "image/png",
            SizeBytes = logoBytes.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(logoBytes)),
            WidthPx = 136,
            HeightPx = 43,
            ContentBytes = logoBytes,
            CreatedAt = now,
            UpdatedAt = now
        };

        var bgAsset = new DocumentAsset
        {
            Id = BackgroundAssetId,
            AssetKey = "softcat-cover-bg",
            Name = "Softcat Cover Background",
            FileName = "Background2.png",
            ContentType = "image/png",
            SizeBytes = bgBytes.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(bgBytes)),
            WidthPx = 1828,
            HeightPx = 2585,
            ContentBytes = bgBytes,
            CreatedAt = now,
            UpdatedAt = now
        };

        var theme = new DocumentTheme
        {
            Id = SoftcatThemeId,
            Slug = "softcat-standard",
            Name = "Softcat Standard",
            Description = "Official Softcat Purple (#6b3f6b) A4 print and PDF theme migrated from PowerAppsDocumentDesign.",
            PrimaryColor = "#6b3f6b",
            SecondaryColor = "#4a254a",
            AccentColor = "#8b5a8b",
            TextColor = "#1f2937",
            MutedColor = "#555555",
            FontFamily = "\"Avenir Next LT Pro\", \"Segoe UI\", \"Helvetica Neue\", Arial, sans-serif",
            HeaderLogoAssetId = LogoAssetId,
            CoverBackgroundAssetId = BackgroundAssetId,
            CustomCss = string.Empty,
            HeaderHtml = string.Empty,
            FooterHtml = string.Empty,
            IsDefault = true,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };

        var sectionDefs = BuildAllSectionDefinitions();
        var sectionEntities = sectionDefs.Select((def, idx) => new DocumentSectionBlock
        {
            Id = DeterministicGuid(0x72, idx + 1),
            SectionKey = def.SectionKey,
            ModuleKey = def.ModuleKey,
            Variant = def.Variant,
            Title = def.Title,
            Description = def.Description,
            SortOrder = (idx + 1) * 10,
            LegacyTag = def.LegacyTag,
            VisibilityRuleJson = DocumentSchemaJson.SerializeVisibilityRule(def.VisibilityRule),
            BlocksJson = DocumentSchemaJson.SerializeBlocks(def.Blocks),
            IsSystem = true,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        }).ToList();

        var byKey = sectionDefs.ToDictionary(s => s.SectionKey, StringComparer.OrdinalIgnoreCase);

        var templates = new List<DocumentTemplate>
        {
            BuildTemplate(
                id: DeterministicGuid(0x73, 1),
                key: "classic-snow-healthcheck",
                name: "Classic Snow Healthcheck",
                docType: "Classic Snow Healthcheck",
                targetApp: "samsync",
                description: "Annual/periodic Snow License Manager & Inventory healthcheck report.",
                isDefault: true,
                themeId: SoftcatThemeId,
                now: now,
                sectionKeys:
                [
                    "cover-page", "auto-toc", "introduction",
                    "customer-overview",
                    "project-checklist-header", "project-checklist-table", "project-checklist-comments", "project-checklist-signoff",
                    "recommendations-advice",
                    "server-list-header", "server-list-healthcheck",
                    "snow-platform-config-header", "snow-platform-config-healthcheck",
                    "currency-management-header", "currency-management-healthcheck",
                    "snow-platform-users-header", "snow-platform-users-healthcheck",
                    "snow-product-utilisation-table",
                    "snow-apps-licenses-header", "snow-apps-licenses-apptable", "snow-apps-licenses-licensetable",
                    "snow-agent-overview-header", "snow-inventory-overview-healthcheck", "snow-agents-overview-healthcheck",
                    "sim-connector-config-healthcheck"
                ],
                byKey: byKey),

            BuildTemplate(
                id: DeterministicGuid(0x73, 2),
                key: "classic-snow-buildsheet",
                name: "Classic Snow BuildSheet",
                docType: "Classic Snow BuildSheet",
                targetApp: "samsync",
                description: "New or upgraded Snow SLM, Inventory, SIM, and SUS handover buildsheet.",
                isDefault: false,
                themeId: SoftcatThemeId,
                now: now,
                sectionKeys:
                [
                    "cover-page", "auto-toc", "introduction",
                    "customer-overview",
                    "project-checklist-header", "project-checklist-table", "project-checklist-comments", "project-checklist-signoff",
                    "server-list-header", "server-list-buildtable",
                    "snow-platform-config-header", "snow-platform-config-buildtable",
                    "currency-management-header", "currency-management-buildtable",
                    "snow-platform-users-header", "snow-platform-users-buildtable",
                    "snow-agent-overview-header", "snow-agent-overview-buildtable", "snow-agent-record-buildtable",
                    "sim-config-header", "sim-config-buildtable", "sim-connector-config-buildtable",
                    "sus-config-header", "sus-config-buildtable"
                ],
                byKey: byKey),

            BuildTemplate(
                id: DeterministicGuid(0x73, 3),
                key: "atlas-healthcheck",
                name: "Atlas Healthcheck",
                docType: "Atlas Healthcheck",
                targetApp: "samsync",
                description: "Snow Atlas SaaS tenant health and optimisation review.",
                isDefault: false,
                themeId: SoftcatThemeId,
                now: now,
                sectionKeys:
                [
                    "cover-page", "auto-toc", "introduction",
                    "customer-overview",
                    "project-checklist-header", "project-checklist-table", "project-checklist-comments", "project-checklist-signoff",
                    "recommendations-advice",
                    "snow-atlas-config-header", "snow-atlas-config-healthcheck",
                    "currency-management-header", "currency-management-healthcheck",
                    "snow-platform-users-header", "snow-platform-users-healthcheck",
                    "snow-product-utilisation-table",
                    "snow-apps-licenses-header", "snow-apps-licenses-apptable", "snow-apps-licenses-licensetable",
                    "snow-agent-overview-header", "snow-inventory-overview-healthcheck", "snow-agents-overview-healthcheck",
                    "sim-connector-config-healthcheck"
                ],
                byKey: byKey),

            BuildTemplate(
                id: DeterministicGuid(0x73, 4),
                key: "atlas-buildsheet",
                name: "Atlas Buildsheet",
                docType: "Atlas Buildsheet",
                targetApp: "samsync",
                description: "Snow Atlas SaaS onboarding, agent deployment, and SIM connector handover.",
                isDefault: false,
                themeId: SoftcatThemeId,
                now: now,
                sectionKeys:
                [
                    "cover-page", "auto-toc", "introduction",
                    "customer-overview",
                    "project-checklist-header", "project-checklist-table", "project-checklist-comments", "project-checklist-signoff",
                    "snow-atlas-config-header", "snow-atlas-config-buildtable",
                    "currency-management-header", "currency-management-buildtable",
                    "snow-platform-users-header", "snow-platform-users-buildtable",
                    "snow-agent-overview-header", "snow-agent-overview-buildtable", "snow-agent-record-buildtable",
                    "sim-config-header", "sim-config-buildtable", "sim-connector-config-buildtable"
                ],
                byKey: byKey),

            BuildTemplate(
                id: DeterministicGuid(0x73, 5),
                key: "standard-consultancy",
                name: "Standard Consultancy",
                docType: "Standard Consultancy",
                targetApp: "samsync",
                description: "General SAM consultancy scope, recommendations, and sign-off pack.",
                isDefault: false,
                themeId: SoftcatThemeId,
                now: now,
                sectionKeys:
                [
                    "cover-page", "auto-toc", "introduction",
                    "customer-overview",
                    "project-checklist-header", "project-checklist-table", "project-checklist-comments", "project-checklist-signoff",
                    "recommendations-advice",
                    "server-list-header", "server-list-healthcheck"
                ],
                byKey: byKey),

            BuildTemplate(
                id: DeterministicGuid(0x73, 6),
                key: "orbit-qbr-pack",
                name: "ORBIT QBR Pack",
                docType: "ORBIT QBR Pack",
                targetApp: "orbit",
                description: "Quarterly Business Review pack powered by live ORBIT platform checks, signals, and device health metrics.",
                isDefault: true,
                themeId: SoftcatThemeId,
                now: now,
                sectionKeys:
                [
                    "cover-page", "auto-toc", "introduction",
                    "orbit-executive-kpis",
                    "orbit-platform-checks",
                    "orbit-open-signals",
                    "orbit-daily-metrics",
                    "customer-overview",
                    "recommendations-advice",
                    "project-checklist-signoff"
                ],
                byKey: byKey),

            // Its sections aren't in the reusable library: that has no section rules or heading levels.
            new()
            {
                Id = DeterministicGuid(0x73, 7),
                TemplateKey = "statement-of-work",
                Name = "Statement of Work",
                DocumentType = "Statement of Work",
                TargetApp = "samsync",
                Description = "Question-driven Statement of Work with effort in days and no prices.",
                ThemeId = SoftcatThemeId,
                Version = 1,
                Status = "Published",
                SchemaJson = DocumentSchemaJson.SerializeTemplate(SowTemplate.Build()),
                PublishedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            },

            // A second template, so documents already on the generic SOW keep their wording.
            new()
            {
                Id = DeterministicGuid(0x73, 8),
                TemplateKey = SowClauseLibrary.TemplateKey,
                Name = "Statement of Work (by type)",
                DocumentType = "Statement of Work",
                TargetApp = "samsync",
                Description = "Installation, migration, upgrade, connectors or platform SOW from the clause library. Effort in days, no prices.",
                ThemeId = SoftcatThemeId,
                Version = 1,
                Status = "Published",
                SchemaJson = DocumentSchemaJson.SerializeTemplate(SowClauseLibrary.Load().Build()),
                PublishedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            }
        };

        return new DefaultSeedBundle([logoAsset, bgAsset], theme, sectionEntities, templates);
    }

    private static DocumentTemplate BuildTemplate(
        Guid id,
        string key,
        string name,
        string docType,
        string targetApp,
        string description,
        bool isDefault,
        Guid themeId,
        DateTimeOffset now,
        string[] sectionKeys,
        Dictionary<string, SectionDef> byKey)
    {
        var schema = new DocumentTemplateSchema
        {
            PageSettings = new PageSettings(),
            Sections = sectionKeys
                .Where(byKey.ContainsKey)
                .Select(k => byKey[k].ToSectionInstance())
                .ToList()
        };

        return new DocumentTemplate
        {
            Id = id,
            TemplateKey = key,
            Name = name,
            DocumentType = docType,
            TargetApp = targetApp,
            Description = description,
            ThemeId = themeId,
            Version = 1,
            Status = "Published",
            IsDefault = isDefault,
            SchemaJson = DocumentSchemaJson.SerializeTemplate(schema),
            PublishedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static List<SectionDef> BuildAllSectionDefinitions()
    {
        var list = new List<SectionDef>
        {
            // Core Cover, Auto-TOC, Introduction
            new("cover-page", "Cover", "Shared", "Cover Page", "Full-bleed A4 Softcat cover page with title, customer name, and 2x2 metadata.", null,
                new VisibilityRule(), pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.CoverPage,
                        Title = "{{document_title}}",
                        Subtitle = "{{Customer_Name}}",
                        LogoAssetKey = "softcat-logo",
                        BackgroundAssetKey = "softcat-cover-bg",
                        MetadataPairs =
                        [
                            new() { Label = "Author", ValueTemplate = "{{consultant_name}}" },
                            new() { Label = "Date", ValueTemplate = "{{document_date}}" },
                            new() { Label = "Document Status", ValueTemplate = "{{document_status}}" },
                            new() { Label = "Version", ValueTemplate = "{{document_version}}" },
                            new() { Label = "Sensitivity", ValueTemplate = "{{document_sensitivity}}" }
                        ]
                    }
                ]),

            new("auto-toc", "TableOfContents", "Shared", "Table of Contents", "Dynamic Table of Contents computed from visible sections.", "Section_Document_TableOfContents_Rows",
                new VisibilityRule(), pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock { Type = DocumentBlockType.AutoToc, Title = "Table of Contents" }
                ]),

            new("introduction", "Introduction", "Shared", "Executive Introduction", "Opening narrative and document summary.", null,
                new VisibilityRule(), pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "Executive Introduction",
                        Subtitle = "{{Customer_Name}} — {{Platform_Type}}",
                        BodyTemplate = "{{Document_Introduction}}"
                    }
                ]),

            // 1. Section_Document_CustomerOverview
            new("customer-overview", "CustomerOverview", "Shared", "{{Customer_Name}} Overview", "Customer platform profile, license completeness, support cases, and active products.", "Section_Document_CustomerOverview",
                new VisibilityRule { WhenFlag = "includeCustomerOverview" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "{{Customer_Name}} Overview",
                        BodyTemplate = "Platform: {{Platform_Type}} | Next Renewal: {{Renewal_Date}}"
                    },
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KpiGrid,
                        Items =
                        [
                            new() { Label = "Contracted Devices", ValueTemplate = "{{Device_Count}}" },
                            new() { Label = "Inventoried Devices", ValueTemplate = "{{Inventoried_Devices}}" },
                            new() { Label = "Licensed Devices", ValueTemplate = "{{Licensed_Devices}}" },
                            new() { Label = "License Completeness", ValueTemplate = "{{License_Completeness}}" },
                            new() { Label = "12m Support Cases", ValueTemplate = "{{Support_Cases}}" },
                            new() { Label = "Platform Type", ValueTemplate = "{{Platform_Type}}" }
                        ]
                    },
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Components / Services",
                        CollectionPath = "Rows_CustomerOverview_Products",
                        EmptyMessage = "No Snow components recorded for this customer.",
                        Columns =
                        [
                            new() { Header = "Components / Services", Field = "ProductName" },
                            new() { Header = "State", Field = "Product_State" },
                            new() { Header = "Quick Stats", Field = "QuickStats" }
                        ]
                    }
                ]),

            // 2. Section_Document_ProjectChecklist_Header
            new("project-checklist-header", "ProjectChecklist", "Shared", "Project Checklist", "Section header for Project Checklist & Sign-Off.", "Section_Document_ProjectChecklist_Header",
                new VisibilityRule { WhenFlag = "includeSignOff" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "Project Checklist",
                        BodyTemplate = "Summary of project tasks, delivery notes, and stakeholder sign-off."
                    }
                ]),

            // 3. Section_Document_ProjectChecklist_Table
            new("project-checklist-table", "ProjectChecklist", "Shared", "Project Tasks", "Repeating table of consultancy checklist tasks.", "Section_Document_ProjectChecklist_Table",
                new VisibilityRule { WhenFlag = "includeSignOff" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Project Overview",
                        CollectionPath = "Rows_ProjectChecklist_Tasks",
                        EmptyMessage = "No project tasks recorded.",
                        Columns =
                        [
                            new() { Header = "Task", Field = "Document_Task" },
                            new() { Header = "Version / Effort", Field = "Document_TaskVersion" },
                            new() { Header = "Completed", Field = "status" }
                        ]
                    }
                ]),

            // 4. Section_Document_ProjectChecklist_Comments
            new("project-checklist-comments", "ProjectChecklist", "Shared", "Project Comments", "Project delivery commentary table.", "Section_Document_ProjectChecklist_Comments",
                new VisibilityRule { WhenFlag = "includeSignOff" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        PrimaryHeaderLabel = "Project Comments",
                        ValueHeaderLabel = "Details",
                        Rows =
                        [
                            new() { Label = "Delivery Notes", ValueTemplate = "{{Document_ProjectComments}}" }
                        ]
                    }
                ]),

            // 5. Section_Document_ProjectChecklist_SignOff
            new("project-checklist-signoff", "ProjectChecklist", "Shared", "Project Sign-Off", "Consultant and customer sign-off table.", "Section_Document_ProjectChecklist_SignOff",
                new VisibilityRule { WhenFlag = "includeSignOff" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.SignOffBlock,
                        Title = "Project Sign-Off",
                        ShowSignatureLine = true,
                        ConsultantNameTemplate = "{{Document_ConsultantName}}",
                        ConsultantDateTemplate = "{{Document_ConsultantDate}}",
                        ConsultantSignatureTemplate = "{{Document_ConsultantSignature}}",
                        ProjectedDaysTemplate = "{{Document_DaysProjected}}",
                        ActualDatesTemplate = "{{Document_DatesActual}}",
                        CommentsTemplate = "{{Document_ProjectComments}}"
                    }
                ]),

            // 6. Section_Document_Recommendations_Advice
            new("recommendations-advice", "Recommendations", "Healthcheck", "Recommendations & Advice", "RAG-categorised recommendations (High, Medium, Low).", "Section_Document_Recommendations_Advice",
                new VisibilityRule { WhenFlag = "includeHealthcheckAdvice" }, pageBreakBefore: true, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RecommendationsList,
                        Title = "Recommendations & Advice",
                        IncludeSeverities = ["High", "Medium", "Low"],
                        EmptyMessage = "No outstanding recommendations."
                    }
                ]),

            // 7. Section_Document_ServerList_Header
            new("server-list-header", "ServerList", "Shared", "Snow Applications & Hosting", "Section header for Snow hosting servers.", "Section_Document_ServerList_Header",
                new VisibilityRule { WhenFlag = "includeSnowServers" }, pageBreakBefore: true, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW APPLICATIONS AND HOSTING",
                        BodyTemplate = "Hosting architecture, server sizing, and application version posture."
                    }
                ]),

            // 8. Section_Document_ServerList_BuildTable
            new("server-list-buildtable", "ServerList", "BuildSheet", "Server Specifications (Buildsheet)", "Repeating server build specifications table.", "Section_Document_ServerList_BuildTable",
                new VisibilityRule { WhenFlag = "includeSnowServers" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Server Specifications",
                        CollectionPath = "Rows_Server_Buildtable",
                        EmptyMessage = "No Snow servers recorded.",
                        Columns =
                        [
                            new() { Header = "Server Name", Field = "Document_ServerName" },
                            new() { Header = "Purpose", Field = "Document_ServerPurpose" },
                            new() { Header = "App Version", Field = "Document_ApplicationVersion" },
                            new() { Header = "Operating System", Field = "Document_OperatingSystem" },
                            new() { Header = "vCPU", Field = "Document_vCPU" },
                            new() { Header = "RAM", Field = "Document_RAM" },
                            new() { Header = "Drive Storage", Field = "Document_DriveStorage" }
                        ]
                    }
                ]),

            // 9. Section_Document_ServerList_Healthcheck
            new("server-list-healthcheck", "ServerList", "Healthcheck", "Server Specifications & Versions (Healthcheck)", "Server healthcheck table with nested Rows_ServerPurposeVersions and RAG indicators.", "Section_Document_ServerList_Healthcheck",
                new VisibilityRule { WhenFlag = "includeSnowServers" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Server Specifications and Versions",
                        CollectionPath = "Rows_Server_Healthcheck",
                        EmptyMessage = "No Snow servers recorded.",
                        Columns =
                        [
                            new() { Header = "Server Name", Field = "Document_ServerName" },
                            new() { Header = "Hardware Spec", Field = "Document_ServerSpecifications" },
                            new() { Header = "HW RAG", Field = "Document_ServerSpecificationRAG", RagField = "Document_ServerSpecificationRAG" },
                            new() { Header = "Spec Comment", Field = "Document_ServerSpecificationsComment" }
                        ],
                        NestedCollectionPath = "Rows_ServerPurposeVersions",
                        NestedTitleTemplate = "Installed Snow Components — {{Document_ServerName}}",
                        NestedColumns =
                        [
                            new() { Header = "Purpose / Component", Field = "Document_ServerPurpose" },
                            new() { Header = "Version", Field = "Document_ServerApplicationVersion" },
                            new() { Header = "Version RAG", Field = "rag", RagField = "rag" },
                            new() { Header = "Comments", Field = "Document_ServerVersionComment" }
                        ]
                    }
                ]),

            // 10. Section_Document_SnowPlatformConfigurations_Header
            new("snow-platform-config-header", "SmaccSettings", "Shared", "Snow Platform Configurations (SMACC)", "Section header for SMACC / SLM configuration.", "Section_Document_SnowPlatformConfigurations_Header",
                new VisibilityRule { WhenFlag = "includeSmaccSettings" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW Platform Configurations",
                        BodyTemplate = "Snow Management and Configuration Center (SMACC) settings for {{Customer_Name}}."
                    }
                ]),

            // 11. Section_Document_SnowPlatformConfigurations_BuildTable
            new("snow-platform-config-buildtable", "SmaccSettings", "BuildSheet", "Settings in SMACC (Buildsheet)", "19 SMACC build configuration parameters.", "Section_Document_SnowPlatformConfigurations_BuildTable",
                new VisibilityRule { WhenFlag = "includeSmaccSettings" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Settings in SMACC",
                        PrimaryHeaderLabel = "Setting name",
                        ValueHeaderLabel = "Setting value",
                        Rows =
                        [
                            new() { Label = "SLM Portal URL", ValueTemplate = "{{SLM_PortalURL}}" },
                            new() { Label = "Portal Authentication", ValueTemplate = "{{SLM_PortalAuthentication}}" },
                            new() { Label = "AD Discovery", ValueTemplate = "{{SLM_AD_Discovery}}" },
                            new() { Label = "Cloud Application Metering", ValueTemplate = "{{SLM_CloudMetering}}" },
                            new() { Label = "Compliance Cleanup Active", ValueTemplate = "{{SLM_ComplianceCleanup_Active}}" },
                            new() { Label = "Compliance Cleanup Months", ValueTemplate = "{{SLM_ComplianceCleanup_Months}}" },
                            new() { Label = "Quarantine Active", ValueTemplate = "{{SLM_Quarantine_Active}}" },
                            new() { Label = "Quarantine Days", ValueTemplate = "{{SLM_Quarantine_Days}}" },
                            new() { Label = "Quarantine Delete Active", ValueTemplate = "{{SLM_Quarantine_DeleteActive}}" },
                            new() { Label = "Quarantine Delete Days", ValueTemplate = "{{SLM_Quarantine_DeleteDays}}" },
                            new() { Label = "Quarantine Delete Action", ValueTemplate = "{{SLM_Quarantine_DeleteAction}}" },
                            new() { Label = "Device Quarantine Active", ValueTemplate = "{{SLM_DeviceQuarantine_Active}}" },
                            new() { Label = "Device Quarantine Days", ValueTemplate = "{{SLM_DeviceQuarantine_Days}}" },
                            new() { Label = "Device Quarantine Management Action", ValueTemplate = "{{SLM_DeviceQuarantine_ManagementAction}}" },
                            new() { Label = "Device Quarantine Management Action Days", ValueTemplate = "{{SLM_DeviceQuarantine_ManagementActionDays}}" },
                            new() { Label = "User Quarantine Active", ValueTemplate = "{{SLM_UserQuarantine_Active}}" },
                            new() { Label = "User Quarantine Days", ValueTemplate = "{{SLM_UserQuarantine_Days}}" },
                            new() { Label = "User Quarantine Delete Active", ValueTemplate = "{{SLM_UserQuarantine_DeleteActive}}" },
                            new() { Label = "User Quarantine Delete Days", ValueTemplate = "{{SLM_UserQuarantine_DeleteDays}}" }
                        ]
                    }
                ]),

            // 12. Section_Document_SnowPlatformConfigurations_Healthcheck
            new("snow-platform-config-healthcheck", "SmaccSettings", "Healthcheck", "Settings in SMACC (Healthcheck)", "21 SMACC healthcheck settings with Softcat suggested values.", "Section_Document_SnowPlatformConfigurations_Healthcheck",
                new VisibilityRule { WhenFlag = "includeSmaccSettings" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Settings in SMACC",
                        PrimaryHeaderLabel = "Setting name",
                        ValueHeaderLabel = "Setting value",
                        SuggestedHeaderLabel = "Suggested value",
                        Rows =
                        [
                            new() { Label = "Portal Authentication", ValueTemplate = "{{SLMPortalAuthentication}}", SuggestedValueTemplate = "SSO / SAML 2.0" },
                            new() { Label = "AD Device Discovery", ValueTemplate = "{{SLM_AD_DeviceDiscovery}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "AD User Discovery", ValueTemplate = "{{SLM_AD_UserDiscovery}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "AD Discovery Period", ValueTemplate = "{{SLM_AD_DiscoveryPeriod}}", SuggestedValueTemplate = "Daily" },
                            new() { Label = "Auto-Generate Datacenters", ValueTemplate = "{{SLM_AutoGenerateDatacenters}}", SuggestedValueTemplate = "Enabled (Min hosts: {{SLM_MinimumHostsToAutoGenerateAsDataCentre}})" },
                            new() { Label = "Cloud Application Metering", ValueTemplate = "{{SLM_CloudMetering}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "Compliance Cleanup Active", ValueTemplate = "{{SLM_ComplianceCleanup_Active}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "Compliance Cleanup Months", ValueTemplate = "{{SLM_ComplianceCleanup_Months}}", SuggestedValueTemplate = "12" },
                            new() { Label = "Quarantine Active", ValueTemplate = "{{SLM_Quarantine_Active}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "Quarantine Days", ValueTemplate = "{{SLM_Quarantine_Days}}", SuggestedValueTemplate = "90" },
                            new() { Label = "Quarantine Delete Active", ValueTemplate = "{{SLM_Quarantine_DeleteActive}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "Quarantine Delete Days", ValueTemplate = "{{SLM_Quarantine_DeleteDays}}", SuggestedValueTemplate = "180" },
                            new() { Label = "Quarantine Delete Action", ValueTemplate = "{{SLM_Quarantine_DeleteAction}}", SuggestedValueTemplate = "Archive" },
                            new() { Label = "Device Quarantine Active", ValueTemplate = "{{SLM_DeviceQuarantine_Active}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "Device Quarantine Days", ValueTemplate = "{{SLM_DeviceQuarantine_Days}}", SuggestedValueTemplate = "90" },
                            new() { Label = "Device Quarantine Management Action", ValueTemplate = "{{SLM_DeviceQuarantine_ManagementAction}}", SuggestedValueTemplate = "Archive" },
                            new() { Label = "Device Quarantine Management Action Days", ValueTemplate = "{{SLM_DeviceQuarantine_ManagementActionDays}}", SuggestedValueTemplate = "180" },
                            new() { Label = "User Quarantine Active", ValueTemplate = "{{SLM_UserQuarantine_Active}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "User Quarantine Days", ValueTemplate = "{{SLM_UserQuarantine_Days}}", SuggestedValueTemplate = "90" },
                            new() { Label = "User Quarantine Delete Active", ValueTemplate = "{{SLM_UserQuarantine_DeleteActive}}", SuggestedValueTemplate = "Enabled" },
                            new() { Label = "User Quarantine Delete Days", ValueTemplate = "{{SLM_UserQuarantine_DeleteDays}}", SuggestedValueTemplate = "180" }
                        ]
                    }
                ]),

            // 13. Section_Document_SnowAtlasPlatformConfigurations_Header
            new("snow-atlas-config-header", "AtlasSettings", "Shared", "Snow Atlas Platform Configurations", "Section header for Snow Atlas SaaS settings.", "Section_Document_SnowAtlasPlatformConfigurations_Header",
                new VisibilityRule { WhenFlag = "includeAtlasPlatformSettings" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW Atlas Platform Configurations",
                        BodyTemplate = "Snow Atlas SaaS configuration settings for {{Customer_Name}}."
                    }
                ]),

            // 14. Section_Document_SnowAtlasPlatformConfigurations_BuildTable
            new("snow-atlas-config-buildtable", "AtlasSettings", "BuildSheet", "Settings in Snow Atlas (Buildsheet)", "26 Snow Atlas buildsheet settings.", "Section_Document_SnowAtlasPlatformConfigurations_BuildTable",
                new VisibilityRule { WhenFlag = "includeAtlasPlatformSettings" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Settings in Snow Atlas",
                        PrimaryHeaderLabel = "Setting name",
                        ValueHeaderLabel = "Setting value",
                        Rows = BuildAtlasRows(includeSuggested: false, useHealthcheckNames: false)
                    }
                ]),

            // 15. Section_Document_SnowAtlasPlatformConfigurations_Healthcheck
            new("snow-atlas-config-healthcheck", "AtlasSettings", "Healthcheck", "Settings in Snow Atlas (Healthcheck)", "26 Snow Atlas healthcheck settings with suggested baseline.", "Section_Document_SnowAtlasPlatformConfigurations_Healthcheck",
                new VisibilityRule { WhenFlag = "includeAtlasPlatformSettings" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Settings in Snow Atlas",
                        PrimaryHeaderLabel = "Setting name",
                        ValueHeaderLabel = "Setting value",
                        SuggestedHeaderLabel = "Suggested value",
                        Rows = BuildAtlasRows(includeSuggested: true, useHealthcheckNames: true)
                    }
                ]),

            // 16. Section_Document_CurrencyManagement_Header
            new("currency-management-header", "CurrencyManagement", "Shared", "Snow Currency Management", "Section header for Currency Management.", "Section_Document_CurrencyManagement_Header",
                new VisibilityRule { WhenFlag = "includeCurrencyManagement" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW Currency Management",
                        BodyTemplate = "Configured platform currencies and exchange rate baselines."
                    }
                ]),

            // 17. Section_Document_CurrencyManagement_BuildTable
            new("currency-management-buildtable", "CurrencyManagement", "BuildSheet", "Currency Management (Buildsheet)", "Configured Snow currencies (buildsheet).", "Section_Document_CurrencyManagement_BuildTable",
                new VisibilityRule { WhenFlag = "includeCurrencyManagement" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Snow Platform Currency Management",
                        CollectionPath = "Rows_Currency_Buildtable",
                        EmptyMessage = "No custom currencies configured.",
                        Columns =
                        [
                            new() { Header = "Currency Name", Field = "Document_CurrencyName" },
                            new() { Header = "Description", Field = "Document_CurrencyDescription" },
                            new() { Header = "Currency Rate", Field = "Document_CurrencyRate" }
                        ]
                    }
                ]),

            // 18. Section_Document_CurrencyManagement_Healthcheck
            new("currency-management-healthcheck", "CurrencyManagement", "Healthcheck", "Currency Management (Healthcheck)", "Configured Snow currencies with base currency and RAG review.", "Section_Document_CurrencyManagement_Healthcheck",
                new VisibilityRule { WhenFlag = "includeCurrencyManagement" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Snow Platform Currency Management",
                        CollectionPath = "Rows_Currency_Healthcheck",
                        EmptyMessage = "No custom currencies configured.",
                        Columns =
                        [
                            new() { Header = "Currency Name", Field = "Document_CurrencyName" },
                            new() { Header = "Description", Field = "Document_CurrencyDescription" },
                            new() { Header = "Currency Rate", Field = "Document_CurrencyRate" },
                            new() { Header = "Base Currency", Field = "Document_CurrencyBase" },
                            new() { Header = "RAG", Field = "Document_CurrencyRAG", RagField = "Document_CurrencyRAG" }
                        ]
                    }
                ]),

            // 19. Section_Document_SnowPlatformUsers_Header
            new("snow-platform-users-header", "Users", "Shared", "Snow Platform Users", "Section header for Snow platform users.", "Section_Document_SnowPlatformUsers_Header",
                new VisibilityRule { WhenFlag = "includeUsers" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW Platform Users",
                        BodyTemplate = "Administrative and operational user accounts configured in Snow."
                    }
                ]),

            // 20. Section_Document_SnowPlatformUsers_BuildTable
            new("snow-platform-users-buildtable", "Users", "BuildSheet", "System Users in Snow (Buildsheet)", "Snow platform users table (buildsheet).", "Section_Document_SnowPlatformUsers_BuildTable",
                new VisibilityRule { WhenFlag = "includeUsers" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "System Users in Snow",
                        CollectionPath = "users_rows",
                        EmptyMessage = "No Snow users recorded.",
                        Columns =
                        [
                            new() { Header = "Username", Field = "users_username" },
                            new() { Header = "Role", Field = "users_role" },
                            new() { Header = "Status", Field = "users_status" }
                        ]
                    }
                ]),

            // 21. Section_Document_SnowPlatformUsers_Healthcheck
            new("snow-platform-users-healthcheck", "Users", "Healthcheck", "System Users in Snow (Healthcheck)", "Snow platform users table with RAG review.", "Section_Document_SnowPlatformUsers_Healthcheck",
                new VisibilityRule { WhenFlag = "includeUsers" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "System Users in Snow",
                        CollectionPath = "users_rows",
                        EmptyMessage = "No Snow users recorded.",
                        Columns =
                        [
                            new() { Header = "Username", Field = "users_username" },
                            new() { Header = "Role", Field = "users_role" },
                            new() { Header = "Status", Field = "users_status" },
                            new() { Header = "RAG", Field = "rag", RagField = "rag" }
                        ]
                    }
                ]),

            // 22. Section_Document_SnowProductUtilisation_Table
            new("snow-product-utilisation-table", "PlatformUtilisation", "Healthcheck", "Snow Product Utilisation", "12 Snow product feature adoption and count metrics.", "Section_Document_SnowProductUtilisation_Table",
                new VisibilityRule { WhenFlag = "includePlatformUtilisation" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Snow Product Utilisation",
                        PrimaryHeaderLabel = "Feature / Capability",
                        ValueHeaderLabel = "Adoption Status",
                        SuggestedHeaderLabel = "Count / Scope",
                        Rows =
                        [
                            new() { Label = "Allowlisted Applications", ValueTemplate = "{{Document_AllowlistedApplicationsUsage}}", SuggestedValueTemplate = "{{Document_AllowlistedApplicationsUsageCount}}" },
                            new() { Label = "Denylisted Applications", ValueTemplate = "{{Document_DenylistedApplicationsUsage}}", SuggestedValueTemplate = "{{Document_DenylistedApplicationsUsageCount}}" },
                            new() { Label = "Cloud Application Metering", ValueTemplate = "{{Document_CloudApplicationMeteringUsage}}", SuggestedValueTemplate = "{{Document_CloudApplicationMeteringUsageCount}}" },
                            new() { Label = "Custom Compare Values", ValueTemplate = "{{Document_CustomCompareValuesUsage}}", SuggestedValueTemplate = "{{Document_CustomCompareValuesUsageCount}}" },
                            new() { Label = "Custom Objects", ValueTemplate = "{{Document_CustomObjectsUsage}}", SuggestedValueTemplate = "{{Document_CustomObjectsUsageCount}}" },
                            new() { Label = "Notifications", ValueTemplate = "{{Document_NotificationsUsage}}", SuggestedValueTemplate = "{{Document_NotificationsUsageCount}}" }
                        ]
                    }
                ]),

            // 23. Section_Document_SnowApplicationsLicensesAgreements_Header
            new("snow-apps-licenses-header", "PlatformUtilisation", "Healthcheck", "Applications, Licenses & Agreements", "Section header for application & license compliance metrics.", "Section_Document_SnowApplicationsLicensesAgreements_Header",
                new VisibilityRule { WhenFlag = "includePlatformUtilisation" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW APPLICATIONS, LICENSES AND AGREEMENTS",
                        BodyTemplate = "Overview of application compliance, denylist exposure, and agreement coverage."
                    }
                ]),

            // 24. Section_Document_SnowApplicationsLicensesAgreements_AppTable
            new("snow-apps-licenses-apptable", "PlatformUtilisation", "Healthcheck", "Snow Application Overview", "6 application compliance & portal metrics.", "Section_Document_SnowApplicationsLicensesAgreements_AppTable",
                new VisibilityRule { WhenFlag = "includePlatformUtilisation" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Snow Application Overview",
                        PrimaryHeaderLabel = "Metric",
                        ValueHeaderLabel = "Count",
                        Rows =
                        [
                            new() { Label = "Compliant Applications", ValueTemplate = "{{Document_CompliantApplicationsCount}}" },
                            new() { Label = "Over-Licensed Applications", ValueTemplate = "{{Document_OverLicensedApplicationsCount}}" },
                            new() { Label = "Under-Licensed Applications", ValueTemplate = "{{Document_UnderLicensedApplicationsCount}}" },
                            new() { Label = "Applications Shown Within Portal", ValueTemplate = "{{Document_ApplicationsShownWithinPortalCount}}" },
                            new() { Label = "Cloud-Based Applications", ValueTemplate = "{{Document_CloudBasedApplicationsCount}}" },
                            new() { Label = "Applications Installed on Denylist", ValueTemplate = "{{Document_ApplicationsInstalledOnDenylistCount}}" }
                        ]
                    }
                ]),

            // 25. Section_Document_SnowApplicationsLicensesAgreements_LicenseTable
            new("snow-apps-licenses-licensetable", "PlatformUtilisation", "Healthcheck", "Snow License & Agreement Overview", "3 license & agreement count metrics.", "Section_Document_SnowApplicationsLicensesAgreements_LicenseTable",
                new VisibilityRule { WhenFlag = "includePlatformUtilisation" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Snow License & Agreement Overview",
                        PrimaryHeaderLabel = "Metric",
                        ValueHeaderLabel = "Count",
                        Rows =
                        [
                            new() { Label = "Unique Licenses", ValueTemplate = "{{Document_UniqueLicensesCount}}" },
                            new() { Label = "Unique Agreements", ValueTemplate = "{{Document_UniqueAgreementsCount}}" },
                            new() { Label = "Expired Agreements", ValueTemplate = "{{Document_ExpiredAgreementsCount}}" }
                        ]
                    }
                ]),

            // 26. Section_Document_SnowAgentOverview_Header
            new("snow-agent-overview-header", "SnowAgents", "Shared", "Snow Devices, Datacentres & Agents", "Section header for Snow Inventory & Agents.", "Section_Document_SnowAgentOverview_Header",
                new VisibilityRule { WhenFlag = "includeSnowAgents" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "SNOW DEVICES, DATACENTRES AND VMs",
                        BodyTemplate = "Inventory coverage, agent versions, and endpoint configuration."
                    }
                ]),

            // 27. Section_Document_SnowInventoryOverview_HealthcheckTable
            new("snow-inventory-overview-healthcheck", "SnowAgents", "Healthcheck", "Inventoried Device Overview", "6 inventoried device, VM, datacentre, and OOS OS counts.", "Section_Document_SnowInventoryOverview_HealthcheckTable",
                new VisibilityRule { WhenFlag = "includeSnowAgents" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Snow Inventoried Device Overview",
                        PrimaryHeaderLabel = "Inventory Metric",
                        ValueHeaderLabel = "Count",
                        Rows =
                        [
                            new() { Label = "Inventoried Devices", ValueTemplate = "{{Document_InventoriedDevicesCount}}" },
                            new() { Label = "Non-Inventoried Devices", ValueTemplate = "{{Document_NonInventoriedDevicesCount}}" },
                            new() { Label = "Inventoried Virtual Machines", ValueTemplate = "{{Document_InventoriedVirtualMachinesCount}}" },
                            new() { Label = "Not Inventoried Virtual Machines", ValueTemplate = "{{Document_NotInventoriedVirtualMachinesCount}}" },
                            new() { Label = "Inventoried Datacentres", ValueTemplate = "{{Document_InventoriedDataCentresCount}}" },
                            new() { Label = "Out-of-Support Operating Systems", ValueTemplate = "{{Document_OutOfSupportOperatingSystemsCount}}" }
                        ]
                    }
                ]),

            // 28. Section_Document_SnowAgentsOverview_Healthcheck
            new("snow-agents-overview-healthcheck", "SnowAgents", "Healthcheck", "Snow Agent Version Overview", "Deployed vs supported Snow agent versions.", "Section_Document_SnowAgentsOverview_Healthcheck",
                new VisibilityRule { WhenFlag = "includeSnowAgents" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Snow Agent Version Overview",
                        CollectionPath = "agent_rows",
                        EmptyMessage = "No Snow agents recorded.",
                        Columns =
                        [
                            new() { Header = "Agent Name", Field = "Document_AgentName" },
                            new() { Header = "Supported Release", Field = "Document_SupportedAgentValue" },
                            new() { Header = "Deployed Installations", Field = "Document_AgentInstallationsCount" }
                        ]
                    }
                ]),

            // 29. Section_Document_SnowAgentOverview_BuildTable
            new("snow-agent-overview-buildtable", "SnowAgents", "BuildSheet", "Snow Agent Overview (Buildsheet)", "Summary table of configured Snow agent packages.", "Section_Document_SnowAgentOverview_BuildTable",
                new VisibilityRule { WhenFlag = "includeSnowAgents" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Snow Agent Overview",
                        CollectionPath = "agent_rows",
                        EmptyMessage = "No Snow agent packages recorded.",
                        Columns =
                        [
                            new() { Header = "OS", Field = "Agent_OS_Name" },
                            new() { Header = "Config Name", Field = "Agent_ConfigName" },
                            new() { Header = "Site Name", Field = "Agent_SiteName" },
                            new() { Header = "Endpoint Address", Field = "Agent_EndpointAddress" },
                            new() { Header = "Logging", Field = "Agent_LoggingLevel" },
                            new() { Header = "SaaS Metering", Field = "Agent_SaaSMetering" }
                        ]
                    }
                ]),

            // 30. Section_Document_SnowAgentRecord_BuildTable
            new("snow-agent-record-buildtable", "SnowAgents", "BuildSheet", "Snow Agent Detail Record", "Detailed 15-field Snow Agent configuration baseline.", "Section_Document_SnowAgentRecord_BuildTable",
                new VisibilityRule { WhenFlag = "includeSnowAgents" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "{{Agent_OS_Name}} Agent Configuration",
                        PrimaryHeaderLabel = "Agent Parameter",
                        ValueHeaderLabel = "Configured Value",
                        Rows =
                        [
                            new() { Label = "Operating System", ValueTemplate = "{{Agent_OS_Name}}" },
                            new() { Label = "Config Name", ValueTemplate = "{{Agent_ConfigName}}" },
                            new() { Label = "Site Name", ValueTemplate = "{{Agent_SiteName}}" },
                            new() { Label = "Endpoint Address", ValueTemplate = "{{Agent_EndpointAddress}}" },
                            new() { Label = "Proxy Address", ValueTemplate = "{{Agent_ProxyAddress}}" },
                            new() { Label = "SSL Certificate", ValueTemplate = "{{Agent_SSLCertificate}}" },
                            new() { Label = "SSL Verify", ValueTemplate = "{{Agent_SSLVerify}}" },
                            new() { Label = "Logging Level", ValueTemplate = "{{Agent_LoggingLevel}}" },
                            new() { Label = "SaaS Metering", ValueTemplate = "{{Agent_SaaSMetering}}" },
                            new() { Label = "Metering Days", ValueTemplate = "{{Agent_MeteringDays}}" },
                            new() { Label = "Metering Timings", ValueTemplate = "{{Agent_MeteringTimings}}" },
                            new() { Label = "Specific Include Locations", ValueTemplate = "{{Agent_SpecificIncludeLocations}}" },
                            new() { Label = "Specific Include File Types", ValueTemplate = "{{Agent_SpecificIncludeFileType}}" },
                            new() { Label = "Specific Exclude Locations", ValueTemplate = "{{Agent_SpecificExcludeLocations}}" },
                            new() { Label = "Additional Packages Required", ValueTemplate = "{{Agent_AdditionalPackagesRequired}}" }
                        ]
                    }
                ]),

            // 31. Section_Document_SIMConfiguration_Header
            new("sim-config-header", "SimConnectors", "Shared", "Snow Integration Manager Configuration", "Section header for SIM configuration.", "Section_Document_SIMConfiguration_Header",
                new VisibilityRule { WhenFlag = "includeSimConnectors" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "Snow Integration Manager Configuration",
                        BodyTemplate = "SIM server settings, scheduling, and connector health."
                    }
                ]),

            // 32. Section_Document_SIMConfiguration_BuildTable
            new("sim-config-buildtable", "SimConnectors", "BuildSheet", "SIM Server Configuration (Buildsheet)", "10 SIM build configuration parameters.", "Section_Document_SIMConfiguration_BuildTable",
                new VisibilityRule { WhenFlag = "includeSimConnectors" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Snow Integration Manager Configuration",
                        PrimaryHeaderLabel = "SIM Parameter",
                        ValueHeaderLabel = "Configured Value",
                        Rows =
                        [
                            new() { Label = "SIM Version", ValueTemplate = "{{Document_SIMVersion}}" },
                            new() { Label = "Address & Port", ValueTemplate = "{{Document_AddressAndPort}}" },
                            new() { Label = "Site Name", ValueTemplate = "{{Document_Sitename}}" },
                            new() { Label = "Domain", ValueTemplate = "{{Document_Domain}}" },
                            new() { Label = "Username", ValueTemplate = "{{Document_Username}}" },
                            new() { Label = "Proxy Address", ValueTemplate = "{{Document_ProxyAddress}}" },
                            new() { Label = "Logging Level", ValueTemplate = "{{Document_LoggingLevel}}" },
                            new() { Label = "Max File Size", ValueTemplate = "{{Document_MaxFileSize}}" },
                            new() { Label = "Delete Old Files", ValueTemplate = "{{Document_DeleteOldFiles}}" },
                            new() { Label = "Scheduling & Aggregation", ValueTemplate = "{{Document_SchedulingAggregation}}" }
                        ]
                    }
                ]),

            // 33. Section_Document_SIMConnectorConfiguration_BuildTable
            new("sim-connector-config-buildtable", "SimConnectors", "BuildSheet", "SIM Connectors (Buildsheet)", "Configured SIM connectors and verification tests.", "Section_Document_SIMConnectorConfiguration_BuildTable",
                new VisibilityRule { WhenFlag = "includeSimConnectors" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Snow Integration Manager Connector Configuration",
                        CollectionPath = "connector_rows",
                        EmptyMessage = "No SIM connectors configured.",
                        Columns =
                        [
                            new() { Header = "Connector", Field = "Document_ConnectorName" },
                            new() { Header = "Schedule", Field = "Document_Schedule" },
                            new() { Header = "SLM Test", Field = "Document_SLMTest", RagField = "Document_SLMTest" },
                            new() { Header = "Aggregation Test", Field = "Document_AggregationTest", RagField = "Document_AggregationTest" }
                        ]
                    }
                ]),

            // 34. Section_Document_SIMConnectorConfiguration_Healthcheck
            new("sim-connector-config-healthcheck", "SimConnectors", "Healthcheck", "SIM Connectors (Healthcheck)", "SIM connectors healthcheck with RAG status and comments.", "Section_Document_SIMConnectorConfiguration_Healthcheck",
                new VisibilityRule { WhenFlag = "includeSimConnectors" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Snow Integration Manager Connectors",
                        CollectionPath = "connector_rows",
                        EmptyMessage = "No SIM connectors recorded.",
                        Columns =
                        [
                            new() { Header = "Connector", Field = "Document_ConnectorName" },
                            new() { Header = "Schedule", Field = "Document_Schedule" },
                            new() { Header = "Last Ran", Field = "Document_LastRan" },
                            new() { Header = "SLM Test", Field = "Document_SLMTest", RagField = "Document_SLMTest" },
                            new() { Header = "Aggregation Test", Field = "Document_AggregationTest", RagField = "Document_AggregationTest" },
                            new() { Header = "Comments", Field = "Document_ConnectorComment" }
                        ]
                    }
                ]),

            // 35. Section_Document_SUSConfiguration_Header
            new("sus-config-header", "AdditionalModules", "Shared", "Snow Update Service", "Section header for Snow Update Service (SUS).", "Section_Document_SUSConfiguration_Header",
                new VisibilityRule { WhenFlag = "includeAdditionalModules" }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.HeadingNarrative,
                        Title = "Snow Update Service",
                        BodyTemplate = "Automated update, proxy, and SRS recognition settings."
                    }
                ]),

            // 36. Section_Document_SUSConfiguration_BuildTable
            new("sus-config-buildtable", "AdditionalModules", "BuildSheet", "SUS Configuration (Buildsheet)", "6 Snow Update Service configuration parameters.", "Section_Document_SUSConfiguration_BuildTable",
                new VisibilityRule { WhenFlag = "includeAdditionalModules" }, pageBreakBefore: false, includeInToc: false,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Title = "Snow Update Service Configuration",
                        PrimaryHeaderLabel = "Setting",
                        ValueHeaderLabel = "Value",
                        Rows =
                        [
                            new() { Label = "SMACC Auto Updates", ValueTemplate = "{{Document_SMACCAutoUpdates}}" },
                            new() { Label = "Snow Inventory Server Auto Updates", ValueTemplate = "{{Document_SnowInventoryServerAutoUpdates}}" },
                            new() { Label = "Snow License Manager Auto Updates", ValueTemplate = "{{Document_SnowLicenseManagerAutoUpdates}}" },
                            new() { Label = "Enable Software Recognition Updates", ValueTemplate = "{{Document_EnableSoftwareRecognitionUpdates}}" },
                            new() { Label = "Use Default Proxy Settings", ValueTemplate = "{{Document_UseDefaultProxySettings}}" },
                            new() { Label = "Use Offline Mode", ValueTemplate = "{{Document_UseOfflineMode}}" }
                        ]
                    }
                ]),

            // ORBIT QBR Pack Sections
            new("orbit-executive-kpis", "OrbitQbr", "Orbit", "ORBIT Telemetry Summary", "Executive KPI snapshot from ORBIT platform checks and daily metrics.", "Section_Orbit_Summary",
                new VisibilityRule(), pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KpiGrid,
                        Title = "ORBIT Executive Telemetry",
                        Items =
                        [
                            new() { Label = "Latest Check Status", ValueTemplate = "{{orbit.latestCheck.status}}", RagField = "orbit.latestCheck.rag", SubLabelTemplate = "{{orbit.latestCheck.sourcePlatform}}" },
                            new() { Label = "Tech Health Score", ValueTemplate = "{{orbit.metrics.techHealthScore}}", SubLabelTemplate = "Metric Date: {{orbit.metrics.metricDate}}" },
                            new() { Label = "Engagement Score", ValueTemplate = "{{orbit.metrics.engagementScore}}" },
                            new() { Label = "Total Devices", ValueTemplate = "{{orbit.metrics.totalDeviceCount}}", SubLabelTemplate = "Active: {{orbit.metrics.activeDeviceCount}}" },
                            new() { Label = "Stale Devices", ValueTemplate = "{{orbit.latestCheck.staleDeviceCount}}" },
                            new() { Label = "Open ORBIT Signals", ValueTemplate = "{{orbit.openSignalsCount}}" }
                        ]
                    }
                ]),

            new("orbit-platform-checks", "OrbitQbr", "Orbit", "ORBIT Platform Checks", "Recent automated platform health checks across Snow Atlas / SLM.", null,
                new VisibilityRule { CollectionPath = "orbitPlatformChecks", MinRows = 0 }, pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Platform Health Checks",
                        CollectionPath = "orbitPlatformChecks",
                        EmptyMessage = "No recent ORBIT platform checks recorded.",
                        Columns =
                        [
                            new() { Header = "Platform", Field = "sourcePlatform" },
                            new() { Header = "Status", Field = "rag", RagField = "rag" },
                            new() { Header = "Checked At", Field = "checkedAt" },
                            new() { Header = "Stale Devices", Field = "staleDeviceCount" },
                            new() { Header = "Quarantined", Field = "quarantineCount" }
                        ]
                    }
                ]),

            new("orbit-open-signals", "OrbitQbr", "Orbit", "ORBIT Actionable Signals", "Open and recent operational telemetry signals requiring review.", null,
                new VisibilityRule(), pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Actionable Telemetry Signals",
                        CollectionPath = "orbitSignals",
                        EmptyMessage = "No open ORBIT signals.",
                        Columns =
                        [
                            new() { Header = "Severity", Field = "rag", RagField = "rag" },
                            new() { Header = "Signal", Field = "title" },
                            new() { Header = "Status", Field = "status" },
                            new() { Header = "Recommended Action", Field = "recommendedAction" },
                            new() { Header = "Detected", Field = "detectedAt" }
                        ]
                    }
                ]),

            new("orbit-daily-metrics", "OrbitQbr", "Orbit", "ORBIT Device & Health Trend", "Daily device inventory and engagement metrics snapshot.", null,
                new VisibilityRule(), pageBreakBefore: false, includeInToc: true,
                [
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.RepeatingTable,
                        Title = "Daily Health Metrics",
                        CollectionPath = "orbitMetrics",
                        EmptyMessage = "No daily metrics recorded.",
                        Columns =
                        [
                            new() { Header = "Date", Field = "metricDate" },
                            new() { Header = "Platform", Field = "sourcePlatform" },
                            new() { Header = "Total Devices", Field = "totalDeviceCount" },
                            new() { Header = "Active Devices", Field = "activeDeviceCount" },
                            new() { Header = "Stale Devices", Field = "staleDeviceCount" }
                        ]
                    }
                ])
        };

        return list;
    }

    private static List<KeyValueTableRow> BuildAtlasRows(bool includeSuggested, bool useHealthcheckNames)
    {
        var dataVisibilityTag = useHealthcheckNames
            ? "{{Atlas_DataVisibilityBasedOnOrganizationStructure}}"
            : "{{Atlas_DataVisibilityBasedOnOrgStructure}}";
        var externalLicenseTag = useHealthcheckNames
            ? "{{Atlas_CheckIfExternalLicenseIDUnique}}"
            : "{{Atlas_ExternalLicenseIDUnique}}";

        var items = new (string Label, string Tag, string Suggested)[]
        {
            ("Portal Authentication", "{{Atlas_PortalAuthentication}}", "Entra ID OIDC"),
            ("External Access Enabled", "{{Atlas_ExternalAccessEnabled}}", "Reviewed"),
            ("AD Discovery Period", "{{Atlas_ADDiscoveryPeriod}}", "Daily"),
            ("Data Visibility Based on Org Structure", dataVisibilityTag, "Configured"),
            ("Days Before Removing Inactive Datacenters", "{{Atlas_DaysBeforeRemovingInactiveDatacenters}}", "90"),
            ("Device Quarantine Days", "{{Atlas_DeviceQuarantineDays}}", "90"),
            ("Device Quarantine Delete Active", "{{Atlas_DeviceQuarantineDeleteActive}}", "Enabled"),
            ("Device Quarantine Delete Days", "{{Atlas_DeviceQuarantineDeleteDays}}", "180"),
            ("Device Quarantine Delete Action", "{{Atlas_DeviceQuarantineDeleteAction}}", "Archive"),
            ("Remote Device Quarantine Days", "{{Atlas_RemoteDeviceQuarantineDays}}", "90"),
            ("Remote Device Quarantine Delete", "{{Atlas_RemoteDeviceQuarantineDelete}}", "Enabled"),
            ("Remote Device Delete Days", "{{Atlas_RemoteDeviceDeleteDays}}", "180"),
            ("User Quarantine Days", "{{Atlas_UserQuarantineDays}}", "90"),
            ("User Quarantine Delete Active", "{{Atlas_UserQuarantineDeleteActive}}", "Enabled"),
            ("User Quarantine Delete Days", "{{Atlas_UserQuarantineDeleteDays}}", "180"),
            ("Enable Anonymous User Management", "{{Atlas_EnableAnonymousUserManagement}}", "Disabled"),
            ("User Account Exclusions", "{{Atlas_UserAccountExclusions}}", "Service accounts excluded"),
            ("Exclude Most Frequent User", "{{Atlas_ExcludeMostFrequentUser}}", "Disabled"),
            ("Exclude Most Recent User", "{{Atlas_ExcludeMostRecentUser}}", "Disabled"),
            ("Historic Software Usage Metering", "{{Atlas_HistoricSoftwareUsageMetering}}", "Enabled"),
            ("Historic User Login Data Retention Period", "{{Atlas_HistoricUserLoginDataRetentionPeriod}}", "12 months"),
            ("Enable AllowList Applications", "{{Atlas_EnableAllowListApplications}}", "Enabled"),
            ("Allowlist File Extensions", "{{Atlas_AllowlistFileExtensions}}", "Standard"),
            ("Denylist File Extensions", "{{Atlas_DenylistFileExtensions}}", "Standard"),
            ("Check If External License ID Unique", externalLicenseTag, "Enabled"),
            ("Save Incomplete Licenses", "{{Atlas_SaveIncompleteLicenses}}", "Disabled")
        };

        return items.Select(i => new KeyValueTableRow
        {
            Label = i.Label,
            ValueTemplate = i.Tag,
            SuggestedValueTemplate = includeSuggested ? i.Suggested : null
        }).ToList();
    }

    private static byte[] LoadEmbeddedBytes(string resourceName)
    {
        var asm = typeof(DefaultPowerAppsTemplateSeeder).Assembly;
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' not found.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static Guid DeterministicGuid(byte prefix, int index)
        => Guid.Parse($"{prefix:x2}000000-0000-0000-0000-{index:x12}");

    private sealed class SectionDef(
        string sectionKey,
        string moduleKey,
        string variant,
        string title,
        string description,
        string? legacyTag,
        VisibilityRule visibilityRule,
        bool pageBreakBefore,
        bool includeInToc,
        List<DocumentBlock> blocks)
    {
        public string SectionKey { get; } = sectionKey;
        public string ModuleKey { get; } = moduleKey;
        public string Variant { get; } = variant;
        public string Title { get; } = title;
        public string Description { get; } = description;
        public string? LegacyTag { get; } = legacyTag;
        public VisibilityRule VisibilityRule { get; } = visibilityRule;
        public bool PageBreakBefore { get; } = pageBreakBefore;
        public bool IncludeInToc { get; } = includeInToc;
        public List<DocumentBlock> Blocks { get; } = blocks;

        public DocumentSectionInstance ToSectionInstance() => new()
        {
            Id = SectionKey,
            SectionKey = SectionKey,
            ModuleKey = ModuleKey,
            Title = Title,
            LegacyTag = LegacyTag,
            VisibilityRule = VisibilityRule,
            PageBreakBefore = PageBreakBefore,
            IncludeInToc = IncludeInToc,
            Blocks = Blocks
        };
    }
}
