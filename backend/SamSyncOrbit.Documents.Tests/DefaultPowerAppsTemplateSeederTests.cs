using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class DefaultPowerAppsTemplateSeederTests
{
    [Fact]
    public void BuildDefaultSeedData_SeedsThemeAssets36LegacySectionsAndAll8Templates()
    {
        var seed = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData();

        // Brand Theme: Softcat Standard #6b3f6b
        Assert.Equal("softcat-standard", seed.DefaultTheme.Slug);
        Assert.Equal("Softcat Standard", seed.DefaultTheme.Name);
        Assert.Equal("#6b3f6b", seed.DefaultTheme.PrimaryColor);
        Assert.True(seed.DefaultTheme.IsDefault);

        // Embedded Assets: Logo.png (4514 B) & Background2.png (41753 B)
        Assert.Equal(2, seed.Assets.Count);
        var logo = Assert.Single(seed.Assets, a => a.AssetKey == "softcat-logo");
        var bg = Assert.Single(seed.Assets, a => a.AssetKey == "softcat-cover-bg");
        Assert.Equal(4514, logo.SizeBytes);
        Assert.Equal("7C3A614F10C7B0E4C1FA73FDF7AB171616490FF44D792AB16EA301D800133A19", logo.Sha256);
        Assert.Equal(41753, bg.SizeBytes);
        Assert.Equal("4A48EEC7DA1E39EE76D2A9EFF2B1022FF25284AB013F34D58E24421EDE81E72B", bg.Sha256);

        // All 36 legacy PowerApps sub-sections (having Section_Document_* legacy tags excluding TOC)
        var legacySubSections = seed.Sections
            .Where(s => !string.IsNullOrWhiteSpace(s.LegacyTag) &&
                        s.LegacyTag.StartsWith("Section_Document_", StringComparison.Ordinal) &&
                        s.LegacyTag != "Section_Document_TableOfContents_Rows")
            .ToList();
        Assert.Equal(36, legacySubSections.Count);

        // Cover 12 modules across the 36 sub-sections
        var modules = legacySubSections.Select(s => s.ModuleKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.Equal(12, modules.Count);
        Assert.Contains("CustomerOverview", modules);
        Assert.Contains("ProjectChecklist", modules);
        Assert.Contains("Recommendations", modules);
        Assert.Contains("ServerList", modules);
        Assert.Contains("SmaccSettings", modules);
        Assert.Contains("AtlasSettings", modules);
        Assert.Contains("CurrencyManagement", modules);
        Assert.Contains("Users", modules);
        Assert.Contains("PlatformUtilisation", modules);
        Assert.Contains("SnowAgents", modules);
        Assert.Contains("SimConnectors", modules);
        Assert.Contains("AdditionalModules", modules);

        // 5 SAMSync templates + ORBIT QBR Pack = 6 published templates
        Assert.Equal(8, seed.Templates.Count);
        var expectedTemplates = new[]
        {
            "Classic Snow Healthcheck",
            "Classic Snow BuildSheet",
            "Atlas Healthcheck",
            "Atlas Buildsheet",
            "Standard Consultancy",
            "ORBIT QBR Pack"
        };

        foreach (var name in expectedTemplates)
        {
            var tpl = Assert.Single(seed.Templates, t => t.Name == name);
            Assert.Equal("Published", tpl.Status);
            var schema = DocumentSchemaJson.DeserializeTemplate(tpl.SchemaJson);
            Assert.NotEmpty(schema.Sections);
        }

        var orbitTpl = Assert.Single(seed.Templates, t => t.Name == "ORBIT QBR Pack");
        Assert.Equal("orbit", orbitTpl.TargetApp);
    }

    [Fact]
    public async Task SeedDatabaseAsync_AddsTheVatLineToStoredSowTemplates()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"doc-seeder-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SamSyncDbContext(options);
        await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db);

        // As stored before the VAT number: the generic SOW without the row, the by-type SOW without the table.
        var sows = await db.DocumentTemplates.Where(t => t.DocumentType == "Statement of Work").ToListAsync();
        foreach (var tpl in sows)
        {
            var schema = DocumentSchemaJson.DeserializeTemplate(tpl.SchemaJson);
            var agreement = schema.Sections.Single(s => s.SectionKey == "sow-agreement");
            foreach (var block in agreement.Blocks) block.StaticRows?.RemoveAll(r => r.Cells.Values.Any(c => c.Contains("supplier_vat_number")));
            agreement.Blocks.RemoveAll(b => b.StaticRows is { Count: 0 });
            tpl.SchemaJson = DocumentSchemaJson.SerializeTemplate(schema);
            Assert.DoesNotContain("supplier_vat_number", tpl.SchemaJson);
        }
        await db.SaveChangesAsync();

        await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db);
        await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db);

        Assert.Equal(2, sows.Count);
        foreach (var tpl in await db.DocumentTemplates.Where(t => t.DocumentType == "Statement of Work").ToListAsync())
        {
            var input = new DocumentModelInput();
            var ctx = new DocumentDataResolver().ResolveFromModel(input);
            var html = new DocumentHtmlRenderer(new SupplierDetails(VatNumber: "GB 000 0000 00"))
                .Render(DocumentSchemaJson.DeserializeTemplate(tpl.SchemaJson), null, ctx).IndexHtml;
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "GB 000 0000 00"));
        }
    }

    [Fact]
    public async Task SeedDatabaseAsync_IsIdempotentAcrossRepeatedRuns()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"doc-seeder-{Guid.NewGuid():N}")
            .Options;

        await using var db = new SamSyncDbContext(options);

        await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db);
        var firstAssetCount = await db.DocumentAssets.CountAsync();
        var firstThemeCount = await db.DocumentThemes.CountAsync();
        var firstSectionCount = await db.DocumentSectionBlocks.CountAsync();
        var firstTemplateCount = await db.DocumentTemplates.CountAsync();

        await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db);

        Assert.Equal(2, firstAssetCount);
        Assert.Equal(1, firstThemeCount);
        Assert.Equal(43, firstSectionCount); // 3 core + 36 legacy + 4 ORBIT sections
        Assert.Equal(8, firstTemplateCount);

        Assert.Equal(firstAssetCount, await db.DocumentAssets.CountAsync());
        Assert.Equal(firstThemeCount, await db.DocumentThemes.CountAsync());
        Assert.Equal(firstSectionCount, await db.DocumentSectionBlocks.CountAsync());
        Assert.Equal(firstTemplateCount, await db.DocumentTemplates.CountAsync());
    }
}
