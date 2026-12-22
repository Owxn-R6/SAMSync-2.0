using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class DocumentHtmlRendererTests
{
    private readonly DocumentDataResolver _resolver = new();
    private readonly DocumentHtmlRenderer _renderer = new();

    [Fact]
    public void Render_AllNineVisualBlockTypesPlusSanitizedCustomHtml()
    {
        var input = DocumentDataResolver.CreateSampleModelInput();
        var ctx = _resolver.ResolveFromModel(input);
        var bundleData = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData();

        var schema = new DocumentTemplateSchema
        {
            PageSettings = new PageSettings(),
            Sections =
            [
                new DocumentSectionInstance
                {
                    SectionKey = "cover",
                    ModuleKey = "Cover",
                    Title = "Cover",
                    IncludeInToc = false,
                    Blocks =
                    [
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.CoverPage,
                            Title = "{{document_title}}",
                            Subtitle = "{{Customer_Name}}",
                            LogoAssetKey = "softcat-logo",
                            BackgroundAssetKey = "softcat-cover-bg"
                        }
                    ]
                },
                new DocumentSectionInstance
                {
                    SectionKey = "toc",
                    ModuleKey = "TableOfContents",
                    Title = "Table of Contents",
                    IncludeInToc = false,
                    Blocks = [new DocumentBlock { Type = DocumentBlockType.AutoToc, Title = "Table of Contents" }]
                },
                new DocumentSectionInstance
                {
                    SectionKey = "all-blocks",
                    ModuleKey = "Demo",
                    Title = "All Visual Blocks",
                    Blocks =
                    [
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.HeadingNarrative,
                            Title = "Executive Summary",
                            Subtitle = "{{Customer_Name}}",
                            BodyTemplate = "Paragraph one.\n\nParagraph two."
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.KeyValueTable,
                            Title = "SMACC Key Values",
                            Rows =
                            [
                                new() { Label = "Portal Auth", ValueTemplate = "{{SLM_PortalAuthentication}}", SuggestedValueTemplate = "SSO", RagField = "Green", CommentTemplate = "Verified" }
                            ]
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.RepeatingTable,
                            Title = "Servers & Versions",
                            CollectionPath = "Rows_Server_Healthcheck",
                            Columns =
                            [
                                new() { Header = "Server", Field = "Document_ServerName" },
                                new() { Header = "HW RAG", Field = "Document_ServerSpecificationRAG", RagField = "Document_ServerSpecificationRAG" }
                            ],
                            NestedCollectionPath = "Rows_ServerPurposeVersions",
                            NestedTitleTemplate = "Purposes for {{Document_ServerName}}",
                            NestedColumns =
                            [
                                new() { Header = "Purpose", Field = "Document_ServerPurpose" },
                                new() { Header = "Version", Field = "Document_ServerApplicationVersion" },
                                new() { Header = "RAG", Field = "rag", RagField = "rag" }
                            ]
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.KpiGrid,
                            Title = "Key Metrics",
                            Items =
                            [
                                new() { Label = "Devices", ValueTemplate = "{{Device_Count}}", SubLabelTemplate = "Contracted", RagField = "Green" }
                            ]
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.RecommendationsList,
                            Title = "Recommendations",
                            IncludeSeverities = ["High", "Medium", "Low"]
                        },
                        new DocumentBlock { Type = DocumentBlockType.Divider },
                        new DocumentBlock { Type = DocumentBlockType.PageBreak },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.SignOffBlock,
                            Title = "Project Sign-Off",
                            ShowSignatureLine = true
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.CustomHtml,
                            HtmlContent = "<p>Custom block for {{Customer_Name}}</p><script>alert(1)</script><img src=\"javascript:alert(2)\" onerror=\"alert(3)\" />"
                        }
                    ]
                }
            ]
        };

        var rendered = _renderer.Render(schema, bundleData.DefaultTheme, ctx);

        // Cover, TOC, Narrative, KV, Repeating, Nested Repeating, KPI, Recommendations, Divider, PageBreak, SignOff, CustomHtml
        Assert.Contains("class=\"cover-page\"", rendered.IndexHtml);
        Assert.Contains("class=\"toc-block\"", rendered.IndexHtml);
        Assert.Contains("All Visual Blocks", rendered.IndexHtml);
        Assert.Contains("class=\"narrative-block\"", rendered.IndexHtml);
        Assert.Contains("kv-table", rendered.IndexHtml);
        Assert.Contains("repeating-table", rendered.IndexHtml);
        Assert.Contains("nested-subtable", rendered.IndexHtml);
        Assert.Contains("LON-SLM-APP01", rendered.IndexHtml);
        Assert.Contains("Snow Update Service", rendered.IndexHtml);
        Assert.Contains("class=\"kpi-grid\"", rendered.IndexHtml);
        Assert.Contains("rec-table", rendered.IndexHtml);
        Assert.Contains("class=\"doc-divider\"", rendered.IndexHtml);
        Assert.Contains("class=\"page-break\"", rendered.IndexHtml);
        Assert.Contains("class=\"signoff-block\"", rendered.IndexHtml);
        Assert.Contains("class=\"custom-html-block\"", rendered.IndexHtml);
        Assert.Contains("Custom block for Contoso Health NHS Trust", rendered.IndexHtml);

        // CustomHtml dangerous elements stripped
        Assert.DoesNotContain("<script>", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror=", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);

        // Embedded Logo.png & Background2.png inlined as base64 data URIs
        Assert.Contains("data:image/png;base64,", rendered.IndexHtml);
        Assert.Contains("class=\"logo-header\"", rendered.IndexHtml);
        Assert.Contains("data:image/png;base64,", rendered.CombinedPreviewHtml);

        // Header and footer are part of index.html, so Gotenberg gets no header.html/footer.html
        Assert.Empty(rendered.HeaderHtml);
        Assert.Empty(rendered.FooterHtml);
        Assert.Single(rendered.TocEntries);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Render_CoverLogoFollowsIncludeCoverLogoFlag(bool? flag, bool expectLogo)
    {
        var ctx = _resolver.ResolveFromModel(DocumentDataResolver.CreateSampleModelInput());
        if (flag is { } value) ctx.Flags["includeCoverLogo"] = value;
        ctx.Assets.Remove("softcat-cover-bg"); // the flag applies to a plain-colour cover; artwork carries its own logo
        var schema = new DocumentTemplateSchema
        {
            Sections =
            [
                new DocumentSectionInstance
                {
                    SectionKey = "cover",
                    ModuleKey = "Cover",
                    Title = "Cover",
                    IncludeInToc = false,
                    Blocks = [new DocumentBlock { Type = DocumentBlockType.CoverPage, LogoAssetKey = "softcat-logo" }]
                }
            ]
        };

        var rendered = _renderer.Render(schema, DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().DefaultTheme, ctx);

        Assert.Equal(expectLogo, rendered.IndexHtml.Contains("class=\"cover-logo-wrap\""));
        Assert.Contains("class=\"cover-title\"", rendered.IndexHtml);
        Assert.Contains("class=\"logo-header\"", rendered.IndexHtml); // the page header keeps its logo either way
    }

    [Fact]
    public void Render_HtmlEncodesScalarInjectionAttempts()
    {
        var input = new DocumentModelInput
        {
            DocumentTitle = "<script>alert('title')</script>",
            CustomerName = "<img src=x onerror=alert('cust')>",
            IntroductionText = "<b>Safe?</b> & \"quotes\""
        };
        var ctx = _resolver.ResolveFromModel(input);

        var schema = new DocumentTemplateSchema
        {
            Sections =
            [
                new DocumentSectionInstance
                {
                    SectionKey = "intro",
                    ModuleKey = "Intro",
                    Title = "{{Customer_Name}}",
                    Blocks =
                    [
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.HeadingNarrative,
                            Title = "{{document_title}}",
                            BodyTemplate = "{{Document_Introduction}}"
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.CustomHtml,
                            HtmlContent = "<p>{{Customer_Name}}</p>"
                        }
                    ]
                }
            ]
        };

        var rendered = _renderer.Render(schema, theme: null, ctx);

        Assert.DoesNotContain("<script>alert", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img src=x", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(&#39;title&#39;)&lt;/script&gt;", rendered.IndexHtml);
        Assert.Contains("&lt;img src=x onerror=alert(&#39;cust&#39;)&gt;", rendered.IndexHtml);
        Assert.Contains("&lt;b&gt;Safe?&lt;/b&gt; &amp; &quot;quotes&quot;", rendered.IndexHtml);
    }

    [Fact]
    public void Render_VisibilityRulesHideSectionsAndOmitFromAutoToc()
    {
        var input = DocumentDataResolver.CreateSampleModelInput();
        input.Flags["includeSnowServers"] = false;
        input.Flags["includeUsers"] = true;
        input.Agents.Clear(); // 0 agents -> MinRows = 1 fails

        var ctx = _resolver.ResolveFromModel(input);

        var schema = new DocumentTemplateSchema
        {
            Sections =
            [
                new DocumentSectionInstance
                {
                    SectionKey = "toc",
                    ModuleKey = "TableOfContents",
                    Title = "Table of Contents",
                    IncludeInToc = false,
                    Blocks = [new DocumentBlock { Type = DocumentBlockType.AutoToc }]
                },
                new DocumentSectionInstance
                {
                    SectionKey = "servers",
                    ModuleKey = "ServerList",
                    Title = "Hidden Servers Section",
                    VisibilityRule = new VisibilityRule { WhenFlag = "includeSnowServers" },
                    Blocks = [new DocumentBlock { Type = DocumentBlockType.HeadingNarrative, Title = "Should Not Render" }]
                },
                new DocumentSectionInstance
                {
                    SectionKey = "agents",
                    ModuleKey = "SnowAgents",
                    Title = "Hidden Empty Agents Section",
                    VisibilityRule = new VisibilityRule { CollectionPath = "agent_rows", MinRows = 1 },
                    Blocks = [new DocumentBlock { Type = DocumentBlockType.HeadingNarrative, Title = "No Agents Should Render" }]
                },
                new DocumentSectionInstance
                {
                    SectionKey = "users",
                    ModuleKey = "Users",
                    Title = "Visible Users Section",
                    VisibilityRule = new VisibilityRule { WhenFlag = "includeUsers", CollectionPath = "users_rows", MinRows = 1 },
                    Blocks = [new DocumentBlock { Type = DocumentBlockType.HeadingNarrative, Title = "Active Users Present" }]
                }
            ]
        };

        var rendered = _renderer.Render(schema, theme: null, ctx);

        Assert.Single(rendered.TocEntries);
        Assert.Equal("Visible Users Section", rendered.TocEntries[0].Title);
        Assert.DoesNotContain("Hidden Servers Section", rendered.IndexHtml);
        Assert.DoesNotContain("Hidden Empty Agents Section", rendered.IndexHtml);
        Assert.DoesNotContain("Should Not Render", rendered.IndexHtml);
        Assert.DoesNotContain("No Agents Should Render", rendered.IndexHtml);
        Assert.Contains("Visible Users Section", rendered.IndexHtml);
        Assert.Contains("Active Users Present", rendered.IndexHtml);
    }

    [Fact]
    public void Render_RendersRagRedAmberGreenColorsAndClasses()
    {
        var input = DocumentDataResolver.CreateSampleModelInput();
        var ctx = _resolver.ResolveFromModel(input);

        var schema = new DocumentTemplateSchema
        {
            Sections =
            [
                new DocumentSectionInstance
                {
                    SectionKey = "rag-test",
                    ModuleKey = "Test",
                    Title = "RAG Test",
                    Blocks =
                    [
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.KeyValueTable,
                            Rows =
                            [
                                new() { Label = "Critical", ValueTemplate = "Failed", RagField = "Red" },
                                new() { Label = "Warning", ValueTemplate = "Degraded", RagField = "Amber" },
                                new() { Label = "Healthy", ValueTemplate = "OK", RagField = "Green" }
                            ]
                        }
                    ]
                }
            ]
        };

        var rendered = _renderer.Render(schema, theme: null, ctx);

        Assert.Contains(".rag-red { background-color: #cc0000;", rendered.IndexHtml);
        Assert.Contains(".rag-amber { background-color: #ffbf00;", rendered.IndexHtml);
        Assert.Contains(".rag-green { background-color: #00cc00;", rendered.IndexHtml);

        Assert.Contains("class=\"rag-badge rag-red\">Red</span>", rendered.IndexHtml);
        Assert.Contains("class=\"rag-badge rag-amber\">Amber</span>", rendered.IndexHtml);
        Assert.Contains("class=\"rag-badge rag-green\">Green</span>", rendered.IndexHtml);
    }

    [Fact]
    public void Render_HardensPageSizeColumnWidthAndSvgSignatureDataUri()
    {
        var input = DocumentDataResolver.CreateSampleModelInput();
        input.ConsultantSignature = "data:image/svg+xml;base64,PHN2Zz4=";
        var ctx = _resolver.ResolveFromModel(input);

        var schema = new DocumentTemplateSchema
        {
            PageSettings = new PageSettings
            {
                Size = "A4; } </style><script>alert(1)</script><style>"
            },
            Sections =
            [
                new DocumentSectionInstance
                {
                    SectionKey = "hardening",
                    ModuleKey = "Security",
                    Title = "Hardening Checks",
                    Blocks =
                    [
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.RepeatingTable,
                            CollectionPath = "Rows_CustomerOverview_Products",
                            Columns =
                            [
                                new()
                                {
                                    Header = "Product",
                                    Field = "ProductName",
                                    Width = "50px; background:url(https://evil.test/leak)"
                                }
                            ]
                        },
                        new DocumentBlock
                        {
                            Type = DocumentBlockType.SignOffBlock,
                            Title = "Sign-Off"
                        }
                    ]
                }
            ]
        };

        var rendered = _renderer.Render(schema, theme: null, ctx);

        // PageSize falls back cleanly to A4 and strips injected </style><script>
        Assert.Contains("size: A4 portrait;", rendered.IndexHtml);
        Assert.DoesNotContain("<script>alert(1)</script>", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);

        // Invalid CSS width is omitted entirely
        Assert.DoesNotContain("evil.test", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("width:50px;", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);

        // SVG data URI signature is rendered as escaped text, NOT an <img> element
        Assert.DoesNotContain("<img src=\"data:image/svg+xml", rendered.IndexHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sig-text", rendered.IndexHtml);
    }

    private static DocumentSectionInstance Sec(string key, bool breakBefore, params DocumentBlock[] blocks) => new()
    {
        SectionKey = key, ModuleKey = "Demo", Title = key, PageBreakBefore = breakBefore, Blocks = [.. blocks]
    };

    private static DocumentBlock Para(string text) => new() { Type = DocumentBlockType.HeadingNarrative, BodyTemplate = text };

    private static readonly DocumentBlock CoverBlock = new() { Type = DocumentBlockType.CoverPage, LogoAssetKey = "softcat-logo", BackgroundAssetKey = "softcat-cover-bg" };

    private RenderedDocumentBundle RenderSections(params DocumentSectionInstance[] sections) =>
        _renderer.Render(
            new DocumentTemplateSchema { Sections = [.. sections] },
            DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().DefaultTheme,
            _resolver.ResolveFromModel(DocumentDataResolver.CreateSampleModelInput()));

    private static string PageContent(string html)
    {
        var start = html.IndexOf("<main class=\"doc-body\">", StringComparison.Ordinal) + "<main class=\"doc-body\">".Length;
        return html[start..html.IndexOf("</main>", start, StringComparison.Ordinal)].Trim();
    }

    [Fact]
    public void Render_CoverHasNoPageHeaderFooterOrSecondLogo()
    {
        var rendered = RenderSections(Sec("cover", false, CoverBlock), Sec("body", false, Para("Body text.")));
        var html = rendered.IndexHtml;

        // The page header is a repeating table header that starts after the cover, never inside it.
        var coverStart = html.IndexOf("<div class=\"cover-page\"", StringComparison.Ordinal);
        var table = html.IndexOf("<table class=\"print-container-table\">", StringComparison.Ordinal);
        Assert.InRange(coverStart, 0, table);
        Assert.DoesNotContain("hdr-row", html[coverStart..table]);
        Assert.Contains("<thead><tr><td class=\"page-header-cell\">", html[table..]);
        Assert.Contains("class=\"logo-header\"", html[table..]);

        // The footer margin boxes are cleared on the cover page, and Chromium gets no header/footer templates.
        Assert.Contains("@page :first { margin: 0mm; @bottom-left { content: none; }", html);
        Assert.Empty(rendered.HeaderHtml);
        Assert.Empty(rendered.FooterHtml);

        // The background artwork carries the logo, so no second one is drawn.
        Assert.DoesNotContain("class=\"cover-logo-wrap\"", html);
    }

    [Fact]
    public void Render_WritesNoEmptyPageBreaks()
    {
        var pageBreak = new DocumentBlock { Type = DocumentBlockType.PageBreak };
        var rendered = RenderSections(
            Sec("cover", false, CoverBlock),
            Sec("lead-break", true, pageBreak, Para("First page.")), // break straight after the cover
            Sec("toc", false, new DocumentBlock { Type = DocumentBlockType.AutoToc }),
            Sec("after-toc", true, Para("After the contents.")),    // TOC break + section break
            Sec("doubled", false, pageBreak, pageBreak, Para("After two breaks.")),
            Sec("empty", true, new DocumentBlock { Type = DocumentBlockType.CustomHtml, HtmlContent = "" }),
            Sec("last", false, Para("Last page."), pageBreak));     // trailing break

        var body = PageContent(rendered.IndexHtml);
        const string br = "<div class=\"page-break\"></div>";
        Assert.False(body.StartsWith(br, StringComparison.Ordinal), "no break at the start of the body");
        Assert.False(body.EndsWith(br, StringComparison.Ordinal), "no break at the end of the body");
        Assert.DoesNotContain("data-section-key=\"empty\"", body);
        // Breaks only before "After the contents." and "After two breaks.": one each.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(body, "page-break").Count);
        Assert.Matches(@"page-break""></div>\s*<section[^>]*data-section-key=""after-toc""", body);
        Assert.Equal(PageContent(rendered.CombinedPreviewHtml), body);
    }

    [Fact]
    public void Render_PrintCssKeepsTablesInsideTheMarginAndBreaksBeforeContent()
    {
        var html = RenderSections(Sec("body", false, Para("Body."))).IndexHtml;

        Assert.Contains(".doc-table { width: 100%; max-width: 100%; border-collapse: separate; border-spacing: 0;", html);
        Assert.DoesNotContain("border-collapse: collapse; margin-bottom: 10px", html);
        Assert.Contains("border-right: 1px solid #1f2937;", html);
        Assert.Contains(".page-break { page-break-before: always; break-before: page; height: 0; }", html);
        Assert.Contains("counter(page)", html);
        // Headings stay with what follows them; table rows never split.
        Assert.Matches(@"h3 \{[^}]*break-after: avoid; break-inside: avoid; \}", html);
        Assert.Contains(".doc-table tr { page-break-inside: avoid; break-inside: avoid; }", html);
        Assert.DoesNotContain("@page :first", html); // no cover: the first page keeps its header and footer
    }

    [Fact]
    public void Render_FooterTextCannotEscapeTheStyleElement()
    {
        var ctx = _resolver.ResolveFromModel(new DocumentModelInput { CustomerName = "Evil\" } </style><script>alert(1)</script>" });
        var html = _renderer.Render(new DocumentTemplateSchema { Sections = [Sec("body", false, Para("Body."))] }, null, ctx).IndexHtml;

        var style = html[html.IndexOf("<style>", StringComparison.Ordinal)..html.IndexOf("</style>", StringComparison.Ordinal)];
        Assert.Contains("@bottom-left { content: \"Evil\\22  } \\3C /style\\3E \\3C script\\3E alert(1)\\3C /script\\3E  —", style);
        Assert.DoesNotContain("<script>", html);
    }
}
