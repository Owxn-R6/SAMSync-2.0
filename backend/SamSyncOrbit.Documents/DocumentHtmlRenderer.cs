using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Documents;

public sealed record TocEntry(int Index, string Id, string Title, string ModuleKey, int Level = 0);

public sealed record RenderedDocumentBundle(
    string IndexHtml,
    string HeaderHtml,
    string FooterHtml,
    IReadOnlyList<TocEntry> TocEntries,
    string CombinedPreviewHtml);

public sealed partial class DocumentHtmlRenderer(SupplierDetails? supplier = null)
{
    private readonly SupplierDetails _supplier = supplier ?? new SupplierDetails();

    public RenderedDocumentBundle Render(
        DocumentTemplateSchema schema,
        DocumentTheme? theme,
        DocumentRenderContext context)
    {
        var palette = ResolvePalette(theme);
        var page = schema.PageSettings ?? new PageSettings();

        _supplier.ApplyTo(context);

        // Unanswered questions with a default print and match as that default.
        foreach (var question in schema.CustomFields.Where(f => f.Answer && !string.IsNullOrWhiteSpace(f.DefaultValue)))
        {
            if (context.Answers.TryGetValue(question.Key, out var given) && given.Count > 0) continue;
            context.Answers[question.Key] = [question.DefaultValue!];
            context.Scalars[$"answers.{question.Key}"] = question.DefaultValue!;
        }

        // 1. Evaluate section visibility BEFORE building Auto-TOC
        var visibleSections = new List<(DocumentSectionInstance Section, List<DocumentBlock> Blocks, string AnchorId, string ResolvedTitle)>();
        var tocEntries = new List<TocEntry>();
        var tocIndex = 1;
        var numbers = new int[3];

        foreach (var section in schema.Sections)
        {
            if (!IsSectionVisible(section, context))
            {
                continue;
            }

            // A section whose blocks are all hidden by their rules is left out, TOC entry included.
            var blocks = section.Blocks.Where(b => b.IsShown(context.Answers)).ToList();
            if (section.Blocks.Count > 0 && blocks.Count == 0)
            {
                continue;
            }

            var resolvedTitle = InterpolatePlain(section.Title, context);
            // Numbered after filtering, so hidden sections leave no gaps.
            var level = Math.Clamp(section.Level, 0, numbers.Length);
            if (level > 0)
            {
                numbers[level - 1]++;
                Array.Clear(numbers, level, numbers.Length - level);
                resolvedTitle = $"{string.Join('.', numbers.Take(level))} {resolvedTitle}";
            }
            var anchorId = $"sec-{visibleSections.Count + 1}-{Slugify(string.IsNullOrWhiteSpace(section.SectionKey) ? resolvedTitle : section.SectionKey)}";
            visibleSections.Add((section, blocks, anchorId, resolvedTitle));

            var isCoverOrTocOnly = blocks.Count > 0 &&
                                   blocks.All(b => b.Type is DocumentBlockType.CoverPage or DocumentBlockType.AutoToc or DocumentBlockType.PageBreak);

            if (section.IncludeInToc && !isCoverOrTocOnly && !string.IsNullOrWhiteSpace(resolvedTitle))
            {
                tocEntries.Add(new TocEntry(tocIndex++, anchorId, resolvedTitle, section.ModuleKey, level));
            }
        }

        var hasCoverPage = visibleSections.Any(s => s.Blocks.Any(b => b.Type == DocumentBlockType.CoverPage));

        // 2. Render cover blocks vs body blocks separately so cover page can remain full-bleed in both Gotenberg and CombinedPreviewHtml
        var coverSb = new StringBuilder();
        var bodySb = new StringBuilder();

        // Page breaks are only requested here and written in front of the next content, so two breaks in a row,
        // a break at the start of the body (the cover already ends its page) or one at the very end never make an empty page.
        var breakPending = false;
        var pageHasContent = false;
        void Append(string html, string? sectionOpen = null)
        {
            if (string.IsNullOrWhiteSpace(html)) return;
            if (breakPending && pageHasContent) bodySb.Append(PageBreakHtml);
            breakPending = false;
            pageHasContent = true;
            bodySb.Append(sectionOpen).Append(html);
        }

        foreach (var (section, blocks, anchorId, title) in visibleSections)
        {
            var sectionHasCover = blocks.Any(b => b.Type == DocumentBlockType.CoverPage);
            var breakBeforeSection = breakPending;
            if (section.PageBreakBefore && !sectionHasCover) breakPending = true;

            var sectionOpen = sectionHasCover
                ? null
                : $"<section id=\"{WebUtility.HtmlEncode(anchorId)}\" class=\"doc-section\" data-section-key=\"{WebUtility.HtmlEncode(section.SectionKey)}\">";
            var heading = Math.Clamp(section.Level, 0, numbers.Length);
            if (!sectionHasCover && heading > 0)
            {
                Append($"<h{heading}>{WebUtility.HtmlEncode(title)}</h{heading}>", sectionOpen);
                sectionOpen = null;
            }

            foreach (var block in blocks)
            {
                if (block.Type == DocumentBlockType.CoverPage)
                {
                    coverSb.Append(RenderBlock(block, context, palette, tocEntries));
                    continue;
                }
                if (block.Type == DocumentBlockType.PageBreak)
                {
                    breakPending = true;
                    continue;
                }

                var before = bodySb.Length;
                Append(RenderBlock(block, context, palette, tocEntries), sectionOpen);
                if (bodySb.Length > before) sectionOpen = null;
                if (block.Type == DocumentBlockType.AutoToc) breakPending = true;
            }

            // A section that rendered nothing leaves no empty wrapper, and no page break, behind.
            if (sectionHasCover) continue;
            if (sectionOpen is null) bodySb.AppendLine("</section>");
            else breakPending = breakBeforeSection;
        }

        // 3. Page header and footer live in the document itself (see BuildPageTable), so Gotenberg gets no header.html/footer.html:
        // Chromium paints those on every page, the cover included, and over the content when they are taller than the margin.
        var logoAsset = ResolveThemeLogo(theme, context);
        var headerSnippet = !string.IsNullOrWhiteSpace(theme?.HeaderHtml)
            ? HtmlSanitizer.Sanitize(InterpolateEncoded(theme.HeaderHtml, context))
            : BuildPreviewHeaderSnippet(page, palette, context, logoAsset);
        var customFooter = !string.IsNullOrWhiteSpace(theme?.FooterHtml)
            ? HtmlSanitizer.Sanitize(InterpolateEncoded(theme.FooterHtml, context))
            : null;
        var footerText = page.ShowFooter && customFooter is null
            ? InterpolatePlain("{{Customer_Name}} — {{document_sensitivity}}", context)
            : null;

        // 4. Build Gotenberg index.html: the cover sits outside the page table, so it gets no header; the footer text and
        // page numbers are @page margin boxes, which @page :first clears for the cover.
        var indexCss = BuildPrintCss(page, palette, hasCoverPage, isPreview: false, footerText);
        var indexHtml = $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <title>{{InterpolateEncoded("{{document_title}}", context)}}</title>
              <style>{{indexCss}}</style>
            </head>
            <body>
            {{coverSb}}
            {{BuildPageTable(headerSnippet, bodySb, customFooter)}}
            </body>
            </html>
            """;

        // 5. Build CombinedPreviewHtml (standalone browser iframe preview with repeating print table header)
        var previewCss = BuildPrintCss(page, palette, hasCoverPage, isPreview: true, footerText: null);
        var footerSnippet = customFooter ?? BuildPreviewFooterSnippet(page, palette, context);
        var combinedPreviewHtml = $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <title>{{InterpolateEncoded("{{document_title}}", context)}} — Preview</title>
              <style>{{previewCss}}</style>
            </head>
            <body class="preview-body">
            <div class="preview-sheet">
            {{coverSb}}
            {{BuildPageTable(headerSnippet, bodySb, footerSnippet)}}
            </div>
            </body>
            </html>
            """;

        return new RenderedDocumentBundle(indexHtml, string.Empty, string.Empty, tocEntries, combinedPreviewHtml);
    }

    private static bool IsSectionVisible(DocumentSectionInstance section, DocumentRenderContext ctx)
    {
        if (!ShowWhenRule.Matches(section.ShowWhen, ctx.Answers))
        {
            return false;
        }

        var rule = section.VisibilityRule;
        if (rule is null)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(rule.WhenFlag))
        {
            var flagVal = ctx.GetFlag(rule.WhenFlag, defaultValue: false);
            var passed = rule.NegateFlag ? !flagVal : flagVal;
            if (!passed)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.CollectionPath) && rule.MinRows > 0)
        {
            var count = ctx.GetCollection(rule.CollectionPath).Count;
            if (count < rule.MinRows)
            {
                return false;
            }
        }

        return true;
    }

    private string RenderBlock(
        DocumentBlock block,
        DocumentRenderContext ctx,
        ThemePalette palette,
        IReadOnlyList<TocEntry> tocEntries)
    {
        return block.Type switch
        {
            DocumentBlockType.CoverPage => RenderCoverPage(block, ctx, palette),
            DocumentBlockType.AutoToc => RenderAutoToc(block, tocEntries),
            DocumentBlockType.HeadingNarrative => RenderHeadingNarrative(block, ctx),
            DocumentBlockType.KeyValueTable => RenderKeyValueTable(block, ctx),
            DocumentBlockType.RepeatingTable => RenderRepeatingTable(block, ctx),
            DocumentBlockType.KpiGrid => RenderKpiGrid(block, ctx),
            DocumentBlockType.RecommendationsList => RenderRecommendationsList(block, ctx),
            DocumentBlockType.SignOffBlock => RenderSignOffBlock(block, ctx),
            DocumentBlockType.PageBreak => PageBreakHtml,
            DocumentBlockType.Divider => "<hr class=\"doc-divider\" />\n",
            DocumentBlockType.CustomHtml => RenderCustomHtml(block, ctx),
            _ => string.Empty
        };
    }

    private string RenderCoverPage(DocumentBlock block, DocumentRenderContext ctx, ThemePalette palette)
    {
        var bgAsset = ctx.ResolveAsset(block.BackgroundAssetKey) ?? ctx.ResolveAsset("softcat-cover-bg");
        var logoAsset = ctx.ResolveAsset(block.LogoAssetKey) ?? ctx.ResolveAsset("softcat-logo");

        var bgStyle = bgAsset is not null && HtmlSanitizer.IsSafeRasterDataUri(bgAsset.DataUri)
            ? $"background-color: {palette.Primary}; background-image: url('{bgAsset.DataUri}'); background-size: cover; background-position: center;"
            : $"background-color: {palette.Primary};";

        var title = InterpolateEncoded(string.IsNullOrWhiteSpace(block.Title) ? "{{document_title}}" : block.Title, ctx);
        var subtitle = InterpolateEncoded(string.IsNullOrWhiteSpace(block.Subtitle) ? "{{Customer_Name}}" : block.Subtitle, ctx);

        var pairs = block.MetadataPairs is { Count: > 0 }
            ? block.MetadataPairs
            :
            [
                new CoverMetadataPair { Label = "Author", ValueTemplate = "{{consultant_name}}" },
                new CoverMetadataPair { Label = "Date", ValueTemplate = "{{document_date}}" },
                new CoverMetadataPair { Label = "Document Status", ValueTemplate = "{{document_status}}" },
                new CoverMetadataPair { Label = "Version", ValueTemplate = "{{document_version}}" },
                new CoverMetadataPair { Label = "Sensitivity", ValueTemplate = "{{document_sensitivity}}" }
            ];

        var metaSb = new StringBuilder();
        metaSb.Append("<table class=\"cover-meta-table\"><tbody>");
        for (var i = 0; i < pairs.Count; i += 2)
        {
            metaSb.Append("<tr>");
            var left = pairs[i];
            metaSb.Append($"<td><div class=\"cover-meta-label\">{WebUtility.HtmlEncode(left.Label)}</div><div class=\"cover-meta-val\">{InterpolateEncoded(left.ValueTemplate, ctx)}</div></td>");
            if (i + 1 < pairs.Count)
            {
                var right = pairs[i + 1];
                metaSb.Append($"<td><div class=\"cover-meta-label\">{WebUtility.HtmlEncode(right.Label)}</div><div class=\"cover-meta-val\">{InterpolateEncoded(right.ValueTemplate, ctx)}</div></td>");
            }
            else
            {
                metaSb.Append("<td></td>");
            }
            metaSb.Append("</tr>");
        }
        metaSb.Append("</tbody></table>");

        // A background image is cover artwork that already carries the brand mark (the default one does), so a second logo is left off.
        var hasBackgroundImage = bgAsset is not null && HtmlSanitizer.IsSafeRasterDataUri(bgAsset.DataUri);
        var logoHtml = !hasBackgroundImage && ctx.GetFlag("includeCoverLogo", defaultValue: true) && logoAsset is not null && HtmlSanitizer.IsSafeRasterDataUri(logoAsset.DataUri)
            ? $"<div class=\"cover-logo-wrap\"><img src=\"{logoAsset.DataUri}\" alt=\"Brand Logo\" class=\"cover-logo\" /></div>"
            : string.Empty;

        return $"""
            <div class="cover-page" style="{bgStyle}">
              {logoHtml}
              <div class="cover-hero">
                <div class="cover-title">{title}</div>
                <div class="cover-customer">{subtitle}</div>
              </div>
              <div class="cover-meta-wrap">
                {metaSb}
              </div>
            </div>
            """;
    }

    private static string RenderAutoToc(DocumentBlock block, IReadOnlyList<TocEntry> tocEntries)
    {
        var heading = string.IsNullOrWhiteSpace(block.Title) ? "Table of Contents" : block.Title;
        var sb = new StringBuilder();
        sb.Append($"<div class=\"toc-block\"><h1>{WebUtility.HtmlEncode(heading)}</h1>");
        if (tocEntries.Count == 0)
        {
            sb.Append("<p class=\"muted\">No active sections in this document.</p>");
        }
        else if (tocEntries.Any(e => e.Level > 0))
        {
            // Numbered documents: indented, linked headings, no page numbers or module column.
            sb.Append("<ul class=\"toc-list\">");
            foreach (var entry in tocEntries)
            {
                sb.Append($"<li class=\"toc-level-{entry.Level}\"><a href=\"#{WebUtility.HtmlEncode(entry.Id)}\" class=\"toc-link\">{WebUtility.HtmlEncode(entry.Title)}</a></li>");
            }
            sb.Append("</ul>");
        }
        else
        {
            sb.Append("<table class=\"doc-table toc-table\"><thead><tr><th style=\"width:48px;\">#</th><th>Section</th><th>Module</th></tr></thead><tbody>");
            foreach (var entry in tocEntries)
            {
                sb.Append($"<tr><td>{entry.Index}</td><td><a href=\"#{WebUtility.HtmlEncode(entry.Id)}\" class=\"toc-link\">{WebUtility.HtmlEncode(entry.Title)}</a></td><td class=\"muted\">{WebUtility.HtmlEncode(entry.ModuleKey)}</td></tr>");
            }
            sb.Append("</tbody></table>");
        }
        sb.Append("</div>");
        return sb.ToString();
    }

    private string RenderHeadingNarrative(DocumentBlock block, DocumentRenderContext ctx)
    {
        var sb = new StringBuilder();
        sb.Append("<div class=\"narrative-block\">");
        if (!string.IsNullOrWhiteSpace(block.Title))
        {
            sb.Append($"<h1>{InterpolateEncoded(block.Title, ctx)}</h1>");
        }
        if (!string.IsNullOrWhiteSpace(block.Subtitle))
        {
            sb.Append($"<p class=\"subtitle\">{InterpolateEncoded(block.Subtitle, ctx)}</p>");
        }
        if (!string.IsNullOrWhiteSpace(block.BodyTemplate))
        {
            var encodedBody = InterpolateEncoded(block.BodyTemplate, ctx);
            var paragraphs = encodedBody.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in paragraphs)
            {
                sb.Append($"<p>{p.Replace("\n", "<br />")}</p>");
            }
        }
        sb.Append("</div>");
        return sb.ToString();
    }

    private string RenderKeyValueTable(DocumentBlock block, DocumentRenderContext ctx)
    {
        var rows = block.Rows ?? [];
        var hasSuggested = !string.IsNullOrWhiteSpace(block.SuggestedHeaderLabel) || rows.Any(r => !string.IsNullOrWhiteSpace(r.SuggestedValueTemplate));
        var hasRag = !string.IsNullOrWhiteSpace(block.RagHeaderLabel) || rows.Any(r => !string.IsNullOrWhiteSpace(r.RagField));
        var hasComment = !string.IsNullOrWhiteSpace(block.CommentHeaderLabel) || rows.Any(r => !string.IsNullOrWhiteSpace(r.CommentTemplate));

        var col1 = string.IsNullOrWhiteSpace(block.PrimaryHeaderLabel) ? "Setting" : block.PrimaryHeaderLabel;
        var col2 = string.IsNullOrWhiteSpace(block.ValueHeaderLabel) ? "Value" : block.ValueHeaderLabel;
        var col3 = string.IsNullOrWhiteSpace(block.SuggestedHeaderLabel) ? "Suggested Value" : block.SuggestedHeaderLabel;
        var colRag = string.IsNullOrWhiteSpace(block.RagHeaderLabel) ? "Status" : block.RagHeaderLabel;
        var colComment = string.IsNullOrWhiteSpace(block.CommentHeaderLabel) ? "Comments" : block.CommentHeaderLabel;

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(block.Title))
        {
            sb.Append($"<h2>{InterpolateEncoded(block.Title, ctx)}</h2>");
        }
        sb.Append("<table class=\"doc-table kv-table\"><thead><tr>");
        sb.Append($"<th>{WebUtility.HtmlEncode(col1)}</th>");
        sb.Append($"<th>{WebUtility.HtmlEncode(col2)}</th>");
        if (hasSuggested) sb.Append($"<th>{WebUtility.HtmlEncode(col3)}</th>");
        if (hasRag) sb.Append($"<th style=\"width:90px;\">{WebUtility.HtmlEncode(colRag)}</th>");
        if (hasComment) sb.Append($"<th>{WebUtility.HtmlEncode(colComment)}</th>");
        sb.Append("</tr></thead><tbody>");

        foreach (var row in rows)
        {
            sb.Append("<tr>");
            sb.Append($"<td class=\"kv-label\">{InterpolateEncoded(row.Label, ctx)}</td>");
            sb.Append($"<td>{InterpolateEncoded(row.ValueTemplate, ctx)}</td>");
            if (hasSuggested)
            {
                sb.Append($"<td>{InterpolateEncoded(row.SuggestedValueTemplate, ctx)}</td>");
            }
            if (hasRag)
            {
                var ragVal = string.IsNullOrWhiteSpace(row.RagField) ? string.Empty : ctx.ResolveScalar(row.RagField, row.RagField);
                sb.Append($"<td class=\"rag-cell\">{RenderRagBadge(ragVal)}</td>");
            }
            if (hasComment)
            {
                sb.Append($"<td>{InterpolateEncoded(row.CommentTemplate, ctx)}</td>");
            }
            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private string RenderRepeatingTable(DocumentBlock block, DocumentRenderContext ctx)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(block.Title))
        {
            sb.Append($"<h2>{InterpolateEncoded(block.Title, ctx)}</h2>");
        }

        // Columns with a failing rule are dropped from the header, cells and totals alike.
        var columns = (block.Columns ?? []).Where(c => ShowWhenRule.Matches(c.ShowWhen, ctx.Answers)).ToList();
        if (block.StaticRows is { Count: > 0 })
        {
            return sb.Append(RenderTemplateRows(block, columns, ctx)).ToString();
        }

        var rows = ctx.GetCollection(block.CollectionPath);
        if (rows.Count == 0)
        {
            var emptyMsg = string.IsNullOrWhiteSpace(block.EmptyMessage) ? "No records recorded." : block.EmptyMessage;
            sb.Append($"<p class=\"muted empty-msg\">{WebUtility.HtmlEncode(emptyMsg)}</p>");
            return sb.ToString();
        }

        if (columns.Count == 0)
        {
            return sb.ToString();
        }

        // Check if any column itself embeds a nested collection, or block has NestedCollectionPath
        var nestedPath = block.NestedCollectionPath;
        var nestedCols = block.NestedColumns;

        AppendTableHead(sb, columns);

        foreach (var row in rows)
        {
            sb.Append("<tr>");
            foreach (var col in columns)
            {
                if (!string.IsNullOrWhiteSpace(col.NestedCollectionPath) && col.NestedColumns is { Count: > 0 })
                {
                    row.NestedCollections.TryGetValue(col.NestedCollectionPath, out var colNestedRows);
                    sb.Append("<td>");
                    sb.Append(RenderNestedSubTable(colNestedRows ?? [], col.NestedColumns));
                    sb.Append("</td>");
                }
                else if (!string.IsNullOrWhiteSpace(col.RagField))
                {
                    var ragRaw = row.Get(col.RagField, row.Get(col.Field));
                    sb.Append($"<td class=\"rag-cell\">{RenderRagBadge(ragRaw)}</td>");
                }
                else
                {
                    var rawVal = col.Field.Contains("{{", StringComparison.Ordinal)
                        ? InterpolateEncoded(col.Field, ctx, row)
                        : WebUtility.HtmlEncode(row.Get(col.Field));
                    sb.Append($"<td>{rawVal}</td>");
                }
            }
            sb.Append("</tr>");

            // Row-level nested collection (e.g. Rows_ServerPurposeVersions beneath each server row)
            if (!string.IsNullOrWhiteSpace(nestedPath) && nestedCols is { Count: > 0 } &&
                row.NestedCollections.TryGetValue(nestedPath, out var subRows) && subRows.Count > 0)
            {
                sb.Append($"<tr class=\"nested-row\"><td colspan=\"{columns.Count}\">");
                if (!string.IsNullOrWhiteSpace(block.NestedTitleTemplate))
                {
                    sb.Append($"<div class=\"nested-title\">{InterpolateEncoded(block.NestedTitleTemplate, ctx, row)}</div>");
                }
                sb.Append(RenderNestedSubTable(subRows, nestedCols));
                sb.Append("</td></tr>");
            }

            if (!string.IsNullOrWhiteSpace(block.RowFooterTemplate))
            {
                sb.Append($"<tr class=\"row-footer\"><td colspan=\"{columns.Count}\">{InterpolateEncoded(block.RowFooterTemplate, ctx, row)}</td></tr>");
            }
        }

        var totalIdx = string.IsNullOrWhiteSpace(block.TotalField)
            ? -1
            : columns.FindIndex(c => string.Equals(c.Field, block.TotalField, StringComparison.OrdinalIgnoreCase));
        if (totalIdx >= 0)
        {
            var total = rows.Sum(r => decimal.TryParse(r.Get(block.TotalField!), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m);
            var label = string.IsNullOrWhiteSpace(block.TotalLabel) ? "Total" : block.TotalLabel;
            sb.Append("<tr class=\"total-row\">");
            for (var i = 0; i < columns.Count; i++)
            {
                var cell = i == totalIdx
                    ? total.ToString("0.##", CultureInfo.InvariantCulture)
                    : i == 0 ? WebUtility.HtmlEncode(label) : string.Empty;
                sb.Append($"<td><strong>{cell}</strong></td>");
            }
            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private static void AppendTableHead(StringBuilder sb, IReadOnlyList<RepeatingTableColumn> columns)
    {
        sb.Append("<table class=\"doc-table repeating-table\"><thead><tr>");
        foreach (var col in columns)
        {
            var trimmedWidth = col.Width?.Trim();
            var styleAttr = !string.IsNullOrEmpty(trimmedWidth) && SafeColumnWidthRegex().IsMatch(trimmedWidth)
                ? $" style=\"width:{trimmedWidth};\""
                : string.Empty;
            sb.Append($"<th{styleAttr}>{WebUtility.HtmlEncode(col.Header)}</th>");
        }
        sb.Append("</tr></thead><tbody>");
    }

    private string RenderTemplateRows(DocumentBlock block, IReadOnlyList<RepeatingTableColumn> columns, DocumentRenderContext ctx)
    {
        if (columns.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        AppendTableHead(sb, columns);
        var totals = new decimal[columns.Count];
        var number = 0;

        foreach (var row in block.StaticRows!.Where(r => r is not null && ShowWhenRule.Matches(r.ShowWhen, ctx.Answers)))
        {
            if (row.Band is not null)
            {
                sb.Append($"<tr class=\"band-row\"><td colspan=\"{columns.Count}\"><strong>{InterpolateEncoded(row.Band, ctx)}</strong></td></tr>");
                continue;
            }

            number++;
            sb.Append("<tr>");
            for (var i = 0; i < columns.Count; i++)
            {
                var field = columns[i].Field;
                var value = !string.IsNullOrWhiteSpace(block.RefPrefix) && field == "ref"
                    ? $"{block.RefPrefix}{number:000}"
                    : InterpolatePlain(row.Cells?.GetValueOrDefault(field), ctx);
                if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) totals[i] += d;
                sb.Append($"<td>{WebUtility.HtmlEncode(value).Replace("\n", "<br />")}</td>");
            }
            sb.Append("</tr>");
        }

        bool IsTotalled(RepeatingTableColumn c) => c.Total || string.Equals(c.Field, block.TotalField, StringComparison.OrdinalIgnoreCase);
        if (columns.Any(IsTotalled))
        {
            var label = string.IsNullOrWhiteSpace(block.TotalLabel) ? "Total" : block.TotalLabel;
            sb.Append("<tr class=\"total-row\">");
            for (var i = 0; i < columns.Count; i++)
            {
                var cell = IsTotalled(columns[i])
                    ? totals[i].ToString("0.##", CultureInfo.InvariantCulture)
                    : i == 0 ? WebUtility.HtmlEncode(label) : string.Empty;
                sb.Append($"<td><strong>{cell}</strong></td>");
            }
            sb.Append("</tr>");
        }

        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private string RenderNestedSubTable(IReadOnlyList<DocumentRowContext> subRows, IReadOnlyList<RepeatingTableColumn> nestedCols)
    {
        if (subRows.Count == 0)
        {
            return "<span class=\"muted\">None</span>";
        }

        var sb = new StringBuilder();
        sb.Append("<table class=\"doc-table nested-subtable\"><thead><tr>");
        foreach (var col in nestedCols)
        {
            sb.Append($"<th>{WebUtility.HtmlEncode(col.Header)}</th>");
        }
        sb.Append("</tr></thead><tbody>");
        foreach (var sr in subRows)
        {
            sb.Append("<tr>");
            foreach (var col in nestedCols)
            {
                if (!string.IsNullOrWhiteSpace(col.RagField))
                {
                    var ragVal = sr.Get(col.RagField, sr.Get(col.Field));
                    sb.Append($"<td class=\"rag-cell\">{RenderRagBadge(ragVal)}</td>");
                }
                else
                {
                    sb.Append($"<td>{WebUtility.HtmlEncode(sr.Get(col.Field))}</td>");
                }
            }
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private string RenderKpiGrid(DocumentBlock block, DocumentRenderContext ctx)
    {
        var items = block.Items ?? [];
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(block.Title))
        {
            sb.Append($"<h2>{InterpolateEncoded(block.Title, ctx)}</h2>");
        }

        sb.Append("<div class=\"kpi-grid\">");
        foreach (var item in items)
        {
            var rag = string.IsNullOrWhiteSpace(item.RagField) ? string.Empty : ctx.ResolveScalar(item.RagField, item.RagField);
            var badge = string.IsNullOrWhiteSpace(rag) ? string.Empty : $"<div class=\"kpi-rag\">{RenderRagBadge(rag)}</div>";
            var sub = string.IsNullOrWhiteSpace(item.SubLabelTemplate)
                ? string.Empty
                : $"<div class=\"kpi-sub\">{InterpolateEncoded(item.SubLabelTemplate, ctx)}</div>";

            sb.Append($"""
                <div class="kpi-card">
                  <div class="kpi-label">{WebUtility.HtmlEncode(item.Label)}</div>
                  <div class="kpi-value">{InterpolateEncoded(item.ValueTemplate, ctx)}</div>
                  {sub}
                  {badge}
                </div>
                """);
        }
        sb.Append("</div>");
        return sb.ToString();
    }

    private string RenderRecommendationsList(DocumentBlock block, DocumentRenderContext ctx)
    {
        var sb = new StringBuilder();
        var title = string.IsNullOrWhiteSpace(block.Title) ? "Recommendations & Advice" : block.Title;
        sb.Append($"<h2>{InterpolateEncoded(title, ctx)}</h2>");

        var allowed = block.IncludeSeverities is { Count: > 0 }
            ? new HashSet<string>(block.IncludeSeverities.Select(DocumentDataResolver.NormalizeSeverity), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(["High", "Medium", "Low"], StringComparer.OrdinalIgnoreCase);

        var filtered = ctx.Recommendations
            .Where(r => allowed.Contains(DocumentDataResolver.NormalizeSeverity(r.Severity)))
            .OrderBy(r => r.SortOrder)
            .ToList();

        if (filtered.Count == 0)
        {
            var empty = string.IsNullOrWhiteSpace(block.EmptyMessage) ? "No recommendations recorded for this review." : block.EmptyMessage;
            sb.Append($"<p class=\"muted\">{WebUtility.HtmlEncode(empty)}</p>");
            return sb.ToString();
        }

        var buckets = new (string Severity, string Heading, string Rag)[]
        {
            ("High", "Priority Improvements Required", "Red"),
            ("Medium", "Enhanced Utilisation Opportunities", "Amber"),
            ("Low", "Best Practice Adjustments", "Green")
        };

        foreach (var (sev, heading, rag) in buckets)
        {
            if (!allowed.Contains(sev)) continue;
            var group = filtered.Where(r => DocumentDataResolver.NormalizeSeverity(r.Severity) == sev).ToList();
            if (group.Count == 0) continue;

            sb.Append($"<div class=\"rec-group\"><h3>{RenderRagBadge(rag)} {WebUtility.HtmlEncode(heading)}</h3>");
            sb.Append("<table class=\"doc-table rec-table\"><thead><tr><th style=\"width:32%;\">Finding</th><th>Recommendation / Detail</th></tr></thead><tbody>");
            foreach (var item in group)
            {
                sb.Append($"<tr><td class=\"kv-label\">{WebUtility.HtmlEncode(item.Title)}</td><td>{WebUtility.HtmlEncode(item.Comment)}</td></tr>");
            }
            sb.Append("</tbody></table></div>");
        }

        return sb.ToString();
    }

    private string RenderSignOffBlock(DocumentBlock block, DocumentRenderContext ctx)
    {
        var title = string.IsNullOrWhiteSpace(block.Title) ? "Project Sign-Off" : block.Title;
        var consultantName = InterpolateEncoded(block.ConsultantNameTemplate ?? "{{Document_ConsultantName}}", ctx);
        var consultantDate = InterpolateEncoded(block.ConsultantDateTemplate ?? "{{Document_ConsultantDate}}", ctx);
        var projectedDays = InterpolateEncoded(block.ProjectedDaysTemplate ?? "{{Document_DaysProjected}}", ctx);
        var actualDates = InterpolateEncoded(block.ActualDatesTemplate ?? "{{Document_DatesActual}}", ctx);
        var comments = InterpolateEncoded(block.CommentsTemplate ?? "{{Document_ProjectComments}}", ctx);
        var sigRaw = ctx.ResolveScalar(UnwrapToken(block.ConsultantSignatureTemplate ?? "{{Document_ConsultantSignature}}"));
        var sigHtml = HtmlSanitizer.IsSafeRasterDataUri(sigRaw)
            ? $"<img src=\"{WebUtility.HtmlEncode(sigRaw.Trim())}\" alt=\"Signature\" style=\"max-height:40px;\" />"
            : $"<span class=\"sig-text\">{WebUtility.HtmlEncode(sigRaw)}</span>";

        var customerSigRow = block.ShowSignatureLine
            ? "<tr><td class=\"kv-label\">Customer Representative</td><td>______________________________</td><td>Date: ______________</td></tr>"
            : string.Empty;

        return $"""
            <div class="signoff-block">
              <h2>{InterpolateEncoded(title, ctx)}</h2>
              <table class="doc-table">
                <thead>
                  <tr><th>Consultancy Metric</th><th>Value</th><th>Notes</th></tr>
                </thead>
                <tbody>
                  <tr><td class="kv-label">Projected Consultancy Days</td><td>{projectedDays}</td><td>Contracted allocation</td></tr>
                  <tr><td class="kv-label">Actual Delivery Dates</td><td>{actualDates}</td><td>{comments}</td></tr>
                </tbody>
              </table>
              <table class="doc-table" style="margin-top:10px;">
                <thead>
                  <tr><th>Sign-Off Party</th><th>Name / Signature</th><th>Date</th></tr>
                </thead>
                <tbody>
                  <tr><td class="kv-label">Softcat Consultant</td><td>{consultantName}<br />{sigHtml}</td><td>{consultantDate}</td></tr>
                  {customerSigRow}
                </tbody>
              </table>
            </div>
            """;
    }

    private string RenderCustomHtml(DocumentBlock block, DocumentRenderContext ctx)
    {
        if (string.IsNullOrWhiteSpace(block.HtmlContent))
        {
            return string.Empty;
        }

        // First interpolate {{tokens}} with HTML-encoded scalar values, then sanitize the resulting HTML strictly
        var interpolated = InterpolateEncoded(block.HtmlContent, ctx);
        var sanitized = HtmlSanitizer.Sanitize(interpolated);
        return $"<div class=\"custom-html-block\">{sanitized}</div>";
    }

    public static string RenderRagBadge(string? ragValue)
    {
        var norm = (ragValue ?? string.Empty).Trim();
        if (norm.Equals("Red", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("High", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Critical", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Fail", StringComparison.OrdinalIgnoreCase))
        {
            return $"<span class=\"rag-badge rag-red\">{WebUtility.HtmlEncode(string.IsNullOrEmpty(norm) ? "Red" : norm)}</span>";
        }

        if (norm.Equals("Amber", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Medium", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Warning", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Partial", StringComparison.OrdinalIgnoreCase))
        {
            return $"<span class=\"rag-badge rag-amber\">{WebUtility.HtmlEncode(string.IsNullOrEmpty(norm) ? "Amber" : norm)}</span>";
        }

        if (norm.Equals("Green", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Low", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Healthy", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Pass", StringComparison.OrdinalIgnoreCase) ||
            norm.Equals("Active", StringComparison.OrdinalIgnoreCase))
        {
            return $"<span class=\"rag-badge rag-green\">{WebUtility.HtmlEncode(string.IsNullOrEmpty(norm) ? "Green" : norm)}</span>";
        }

        return $"<span class=\"rag-badge rag-neutral\">{WebUtility.HtmlEncode(string.IsNullOrEmpty(norm) ? "N/A" : norm)}</span>";
    }

    private string InterpolateEncoded(string? template, DocumentRenderContext ctx, DocumentRowContext? row = null)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        return TokenRegex().Replace(template, match =>
        {
            var key = match.Groups[1].Value.Trim();
            string resolved;
            if (row is not null && row.Fields.TryGetValue(key, out var rowVal) && !string.IsNullOrEmpty(rowVal))
            {
                resolved = rowVal;
            }
            else
            {
                resolved = ctx.ResolveScalar(key);
            }

            return WebUtility.HtmlEncode(resolved);
        });
    }

    private static string InterpolatePlain(string? template, DocumentRenderContext ctx)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        return TokenRegex().Replace(template, match =>
        {
            var key = match.Groups[1].Value.Trim();
            return ctx.ResolveScalar(key);
        });
    }

    private static string UnwrapToken(string input)
    {
        var m = TokenRegex().Match(input);
        return m.Success ? m.Groups[1].Value.Trim() : input.Trim();
    }

    private const string PageBreakHtml = "<div class=\"page-break\"></div>\n";

    // thead repeats on every printed page and takes up real space, so the header never overlaps the content.
    private static string BuildPageTable(string headerSnippet, StringBuilder body, string? footerSnippet) => $"""
        <table class="print-container-table">
          <thead><tr><td class="page-header-cell">{headerSnippet}</td></tr></thead>
          <tbody><tr><td class="page-content-cell"><main class="doc-body">
        {body}
          </main></td></tr></tbody>
        {(string.IsNullOrWhiteSpace(footerSnippet) ? string.Empty : $"<tfoot><tr><td class=\"page-footer-cell\">{footerSnippet}</td></tr></tfoot>")}
        </table>
        """;

    private string BuildPreviewHeaderSnippet(
        PageSettings page,
        ThemePalette palette,
        DocumentRenderContext ctx,
        DocumentAssetData? logoAsset)
    {
        if (!page.ShowHeaderLogo)
        {
            return $"<div class=\"hdr-row\"><span class=\"hdr-title\">{InterpolateEncoded("{{document_title}}", ctx)}</span><span class=\"hdr-meta\">{InterpolateEncoded("{{Customer_Name}}", ctx)}</span></div>";
        }

        var logoHtml = logoAsset is not null && HtmlSanitizer.IsSafeRasterDataUri(logoAsset.DataUri)
            ? $"<img class=\"logo-header\" src=\"{logoAsset.DataUri}\" alt=\"Logo\" />"
            : $"<span class=\"hdr-title\">{InterpolateEncoded("{{document_title}}", ctx)}</span>";

        return $"""
            <div class="hdr-row">
              <div>{logoHtml}</div>
              <div class="hdr-meta">
                <div class="hdr-title">{InterpolateEncoded("{{document_title}}", ctx)}</div>
                <div>{InterpolateEncoded("{{Customer_Name}} | {{document_date}}", ctx)}</div>
              </div>
            </div>
            """;
    }

    private string BuildPreviewFooterSnippet(PageSettings page, ThemePalette palette, DocumentRenderContext ctx)
    {
        if (!page.ShowFooter)
        {
            return string.Empty;
        }

        var sensitivity = InterpolateEncoded("{{Customer_Name}} — {{document_sensitivity}}", ctx);
        var status = InterpolateEncoded("{{document_status}}", ctx);
        var version = ctx.Scalars.TryGetValue("document_version", out var v) && !string.IsNullOrWhiteSpace(v) ? $" · Version {InterpolateEncoded("{{document_version}}", ctx)}" : string.Empty;
        return $"<div class=\"ftr-row\"><span>{sensitivity}</span><span>Status: {status}{version}</span></div>";
    }

    private static DocumentAssetData? ResolveThemeLogo(DocumentTheme? theme, DocumentRenderContext ctx)
    {
        if (theme?.HeaderLogoAssetId is Guid lid)
        {
            var byId = ctx.ResolveAsset(lid.ToString());
            if (byId is not null) return byId;
        }
        return ctx.ResolveAsset("softcat-logo");
    }

    private static ThemePalette ResolvePalette(DocumentTheme? theme) => new(
        Primary: SafeColor(theme?.PrimaryColor, "#6b3f6b"),
        Secondary: SafeColor(theme?.SecondaryColor, "#4a254a"),
        Accent: SafeColor(theme?.AccentColor, "#8b5a8b"),
        Text: SafeColor(theme?.TextColor, "#1f2937"),
        Muted: SafeColor(theme?.MutedColor, "#555555"),
        FontFamily: string.IsNullOrWhiteSpace(theme?.FontFamily)
            ? "\"Avenir Next LT Pro\", \"Segoe UI\", \"Helvetica Neue\", Arial, sans-serif"
            : HtmlSanitizer.SanitizeCss(theme.FontFamily),
        CustomCss: HtmlSanitizer.SanitizeCss(theme?.CustomCss));

    private static string SafeColor(string? color, string fallback)
    {
        if (string.IsNullOrWhiteSpace(color)) return fallback;
        var trimmed = color.Trim();
        return HexColorRegex().IsMatch(trimmed) ? trimmed : fallback;
    }

    private static string BuildPrintCss(PageSettings page, ThemePalette palette, bool hasCoverPage, bool isPreview, string? footerText)
    {
        var size = ValidatePageSize(page.Size);
        var orientation = string.Equals(page.Orientation, "landscape", StringComparison.OrdinalIgnoreCase) ? "landscape" : "portrait";
        var firstPageRule = hasCoverPage
            ? "@page :first { margin: 0mm; @bottom-left { content: none; } @bottom-center { content: none; } @bottom-right { content: none; } }"
            : string.Empty;
        // Footer text and page numbers as margin boxes: they sit in the bottom margin, so they never cover content.
        var marginBoxStyle = $"font-family: {palette.FontFamily}; font-size: 9px; color: {palette.Muted}; vertical-align: top; padding-top: 3mm; border-top: 1px solid #d1d5db;";
        var marginBoxes = isPreview || (footerText is null && !page.ShowPageNumbers)
            ? string.Empty
            : $$"""
                @bottom-left { content: {{CssString(footerText ?? string.Empty)}}; text-align: left; {{marginBoxStyle}} }
                @bottom-center { content: ""; {{marginBoxStyle}} }
                @bottom-right { content: {{(page.ShowPageNumbers ? "\"Page \" counter(page) \" of \" counter(pages)" : "\"\"")}}; text-align: right; {{marginBoxStyle}} }
              """;

        var marginTop = FormatSafeMargin(page.MarginTopMm, 16);
        var marginRight = FormatSafeMargin(page.MarginRightMm, 12);
        var marginBottom = FormatSafeMargin(page.MarginBottomMm, 18);
        var marginLeft = FormatSafeMargin(page.MarginLeftMm, 12);

        return $$"""
            {{firstPageRule}}
            @page {
              size: {{size}} {{orientation}};
              margin: {{marginTop}}mm {{marginRight}}mm {{marginBottom}}mm {{marginLeft}}mm;
            {{marginBoxes}}
            }
            * {
              box-sizing: border-box;
              -webkit-print-color-adjust: exact !important;
              print-color-adjust: exact !important;
            }
            html, body {
              margin: 0;
              padding: 0;
              font-family: {{palette.FontFamily}};
              color: {{palette.Text}};
              background: #ffffff;
              font-size: 12px;
              line-height: 1.45;
            }
            .preview-body {
              background: #e5e7eb;
              padding: 16px;
            }
            .preview-sheet {
              width: 210mm;
              margin: 0 auto;
              background: #ffffff;
              box-shadow: 0 4px 20px rgba(0, 0, 0, 0.15);
            }
            .print-container-table {
              width: 100%;
              border-collapse: collapse;
            }
            .print-container-table thead { display: table-header-group; }
            .print-container-table tfoot { display: table-footer-group; }
            .page-header-cell { padding: {{(isPreview ? "10mm 12mm 4mm 12mm" : "0 0 4mm 0")}}; }
            .page-content-cell { padding: {{(isPreview ? "4mm 12mm 8mm 12mm" : "0")}}; vertical-align: top; }
            .page-footer-cell { padding: 4mm 12mm 8mm 12mm; font-size: 10px; color: {{palette.Muted}}; }
            .hdr-row {
              display: flex;
              align-items: center;
              justify-content: space-between;
              border-bottom: 2px solid {{palette.Primary}};
              padding-bottom: 6px;
            }
            .hdr-meta { text-align: right; font-size: 10px; color: {{palette.Muted}}; }
            .hdr-title { font-weight: 700; color: {{palette.Primary}}; font-size: 11px; }
            .ftr-row {
              display: flex;
              justify-content: space-between;
              border-top: 1px solid #d1d5db;
              padding-top: 6px;
            }
            /* Sized by height and never stretched past 4cm, so a small raster is not blown up; a larger logo asset is scaled down crisply. */
            .logo-header { display: block; height: 1cm; width: auto; max-width: 4cm; object-fit: contain; }
            .cover-page {
              width: 100%;
              min-height: {{(isPreview ? "297mm" : "100vh")}};
              height: 297mm;
              padding: 24mm 20mm;
              display: flex;
              flex-direction: column;
              justify-content: space-between;
              color: #ffffff;
              page-break-after: always;
              break-after: page;
              page-break-inside: avoid;
              break-inside: avoid;
            }
            .cover-logo-wrap { text-align: right; }
            .cover-logo { max-width: 180px; max-height: 60px; background: rgba(255,255,255,0.92); padding: 6px 10px; border-radius: 4px; }
            .cover-hero { text-align: right; margin-top: 40mm; }
            .cover-title { font-size: 36px; font-weight: 700; line-height: 1.15; color: #ffffff; }
            .cover-customer { font-size: 28px; font-weight: 600; margin-top: 14px; color: #f3e8ff; }
            .cover-meta-wrap { margin-top: auto; }
            .cover-meta-table { width: 100%; border-collapse: collapse; background: rgba(25, 12, 32, 0.72); border: 1px solid rgba(255,255,255,0.3); }
            .cover-meta-table td { padding: 10px 14px; width: 50%; border: 1px solid rgba(255,255,255,0.22); vertical-align: top; }
            .cover-meta-label { font-size: 10px; text-transform: uppercase; letter-spacing: 0.05em; color: #e9d5ff; }
            .cover-meta-val { font-size: 13px; font-weight: 600; color: #ffffff; margin-top: 3px; }
            h1 { font-size: 18px; color: {{palette.Primary}}; margin: 16px 0 8px 0; border-bottom: 2px solid {{palette.Primary}}; padding-bottom: 4px; page-break-after: avoid; break-after: avoid; break-inside: avoid; }
            h2 { font-size: 14px; color: {{palette.Secondary}}; margin: 14px 0 6px 0; page-break-after: avoid; break-after: avoid; break-inside: avoid; }
            h3 { font-size: 13px; color: {{palette.Text}}; margin: 10px 0 6px 0; page-break-after: avoid; break-after: avoid; break-inside: avoid; }
            p { margin: 0 0 8px 0; }
            .subtitle { color: {{palette.Muted}}; font-size: 12px; margin-bottom: 8px; }
            .muted { color: {{palette.Muted}}; }
            .doc-section { margin-bottom: 14px; }
            /* Separate borders drawn inside each cell: a collapsed border puts half its width outside the table,
               where the page margin clips the right-hand edge. */
            .doc-table { width: 100%; max-width: 100%; border-collapse: separate; border-spacing: 0; border-left: 1px solid #1f2937; margin-bottom: 10px; font-size: 11px; }
            .doc-table th, .doc-table td {
              padding: 5px 8px;
              border: 0;
              border-right: 1px solid #1f2937;
              border-bottom: 1px solid #1f2937;
              vertical-align: top;
              text-align: left;
              overflow-wrap: break-word;
            }
            .doc-table thead th { border-top: 1px solid #1f2937; }
            .doc-table th {
              background-color: {{palette.Primary}};
              color: #ffffff;
              font-weight: 600;
            }
            .doc-table tr { page-break-inside: avoid; break-inside: avoid; }
            .kv-label { font-weight: 600; background-color: #f9fafb; width: 32%; }
            .nested-subtable { margin: 4px 0 0 0; font-size: 10.5px; }
            .nested-subtable th { background-color: {{palette.Secondary}}; }
            .nested-title { font-weight: 600; color: {{palette.Primary}}; margin-bottom: 4px; font-size: 11px; }
            .band-row td { background-color: #f3f4f6; }
            .row-footer td { background-color: #f8fafc; font-size: 11px; color: {{palette.Muted}}; }
            .kpi-grid { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; margin-bottom: 12px; }
            .kpi-card { border: 1px solid #d1d5db; border-top: 3px solid {{palette.Primary}}; padding: 8px 10px; background: #f9fafb; page-break-inside: avoid; break-inside: avoid; }
            .kpi-label { font-size: 10px; text-transform: uppercase; color: {{palette.Muted}}; font-weight: 600; }
            .kpi-value { font-size: 18px; font-weight: 700; color: {{palette.Text}}; margin-top: 2px; }
            .kpi-sub { font-size: 10px; color: {{palette.Muted}}; margin-top: 2px; }
            .kpi-rag { margin-top: 4px; }
            .rag-cell { text-align: center; white-space: nowrap; }
            .rag-badge { display: inline-block; padding: 2px 8px; border-radius: 3px; font-weight: 700; font-size: 10px; text-transform: uppercase; }
            .rag-red { background-color: #cc0000; color: #ffffff; }
            .rag-amber { background-color: #ffbf00; color: #111827; }
            .rag-green { background-color: #00cc00; color: #111827; }
            .rag-neutral { background-color: #e5e7eb; color: #374151; }
            .toc-link { color: {{palette.Primary}}; text-decoration: none; font-weight: 500; }
            .toc-list { list-style: none; margin: 0; padding: 0; }
            .toc-list li { margin: 3px 0; }
            .toc-level-1 { font-weight: 700; margin-top: 8px !important; }
            .toc-level-2 { padding-left: 18px; }
            .toc-level-3 { padding-left: 36px; }
            /* The break goes before the next content, so a break that lands at the bottom of a full page cannot spill into an empty one. */
            .page-break { page-break-before: always; break-before: page; height: 0; }
            .doc-divider { border: 0; border-top: 1.5px solid {{palette.Accent}}; margin: 14px 0; }
            .signoff-block { page-break-inside: avoid; break-inside: avoid; }
            {{palette.CustomCss}}
            """;
    }

    // Quoted CSS string; < and > are hex-escaped so a value can never close the <style> element.
    private static string CssString(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '"' or '\\' or '<' or '>' || char.IsControl(c)) sb.Append($"\\{(int)c:X} ");
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    private static string ValidatePageSize(string? size)
    {
        if (string.IsNullOrWhiteSpace(size))
        {
            return "A4";
        }

        var trimmed = size.Trim();
        if (trimmed.Equals("A4", StringComparison.OrdinalIgnoreCase)) return "A4";
        if (trimmed.Equals("A3", StringComparison.OrdinalIgnoreCase)) return "A3";
        if (trimmed.Equals("A5", StringComparison.OrdinalIgnoreCase)) return "A5";
        if (trimmed.Equals("Letter", StringComparison.OrdinalIgnoreCase)) return "Letter";
        if (trimmed.Equals("Legal", StringComparison.OrdinalIgnoreCase)) return "Legal";

        return SafePageDimensionRegex().IsMatch(trimmed) ? trimmed : "A4";
    }

    private static string FormatSafeMargin(double value, double fallback)
    {
        var safe = double.IsFinite(value) && value is >= 0 and <= 100 ? value : fallback;
        return safe.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string Slugify(string input)
    {
        var chars = input.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        return Regex.Replace(new string(chars), "-+", "-").Trim('-');
    }

    [GeneratedRegex(@"\{\{\s*([^{}]+?)\s*\}\}", RegexOptions.Compiled)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^\d+(?:\.\d+)?(?:px|%|mm|cm|em|rem)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SafeColumnWidthRegex();

    [GeneratedRegex(@"^\d+(?:\.\d+)?(?:mm|cm|in|px)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SafePageDimensionRegex();

    private sealed record ThemePalette(
        string Primary,
        string Secondary,
        string Accent,
        string Text,
        string Muted,
        string FontFamily,
        string CustomCss);
}
