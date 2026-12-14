using System.Text;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class HtmlSanitizerAndImageValidationTests
{
    [Theory]
    [InlineData("<p>Hello</p><script>alert(1)</script>", "<script")]
    [InlineData("<iframe src=\"https://evil.test\"></iframe><p>Ok</p>", "<iframe")]
    [InlineData("<svg onload=\"alert(1)\"><circle r=\"10\"/></svg><p>Ok</p>", "<svg")]
    [InlineData("<img src=\"x\" onerror=\"alert(1)\" />", "onerror")]
    [InlineData("<div onclick=alert(1)>Click</div>", "onclick")]
    [InlineData("<a href=\"javascript:alert(1)\">Link</a>", "javascript:")]
    [InlineData("<a href=\"JaVaScRiPt:alert(1)\">Link</a>", "javascript:")]
    [InlineData("<a href=\"data:text/html,<script>alert(1)</script>\">Link</a>", "data:text/html")]
    [InlineData("<p style=\"width:expression(alert(1));background:url(http://evil.test/x.png)\">Text</p>", "expression(")]
    [InlineData("<p style=\"background-image:url('https://evil.test/track.png')\">Text</p>", "https://evil.test")]
    public void Sanitize_StripsDangerousElementsAttributesUrisAndCss(string maliciousHtml, string forbiddenSubstring)
    {
        var sanitized = HtmlSanitizer.Sanitize(maliciousHtml);
        Assert.DoesNotContain(forbiddenSubstring, sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<scr<iframe></iframe>ipt>alert(1)</scr<iframe></iframe>ipt>")]
    [InlineData("<scr<style>ipt>alert(1)</script>")]
    public void Sanitize_DefeatsCrossTagNestedReconstruction(string payload)
    {
        var sanitized = HtmlSanitizer.Sanitize(payload);
        Assert.DoesNotContain("<script", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitize_DefeatsQuotedGtAttributeBypassAndSemicolonlessEntityBypass()
    {
        var quotedGt = HtmlSanitizer.Sanitize("<img alt=\">\" src=\"https://evil.test/leak\" onerror=\"alert(1)\">");
        Assert.DoesNotContain("onerror", quotedGt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://evil.test", quotedGt, StringComparison.OrdinalIgnoreCase);

        var entityBypass = HtmlSanitizer.Sanitize("<a href=\"&#x6aavascript:alert(1)\">click</a>");
        Assert.DoesNotContain("javascript:", entityBypass, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert(1)", entityBypass, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("</styl</stylee><script>alert(1)</script><style>")]
    [InlineData(@"\3c/style\3e<script>alert(1)</script>")]
    public void SanitizeCss_NeutralizesStyleBreakoutsAndAngleBrackets(string maliciousCss)
    {
        var cleaned = HtmlSanitizer.SanitizeCss(maliciousCss);
        Assert.DoesNotContain("<", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain(">", cleaned, StringComparison.Ordinal);
        Assert.DoesNotContain("</style", cleaned, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", cleaned, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SanitizeAndSanitizeCss_BlocksUnclosedCssUrlAtEof()
    {
        var sanitizedHtml = HtmlSanitizer.Sanitize("<p style=\"background:url(https://evil.test/leak\">x</p>");
        Assert.DoesNotContain("evil.test", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", sanitizedHtml, StringComparison.OrdinalIgnoreCase);

        var sanitizedCss = HtmlSanitizer.SanitizeCss("body{background:url(https://evil.test/leak");
        Assert.DoesNotContain("evil.test", sanitizedCss, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", sanitizedCss, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SanitizeCss_BlocksImageSetAndSrcFunctions_WhilePreservingValidRasterDataUri()
    {
        var blockedImageSet = HtmlSanitizer.SanitizeCss("body{background-image:image-set(\"https://evil.test/leak.png\" 1x);}");
        Assert.DoesNotContain("evil.test", blockedImageSet, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", blockedImageSet, StringComparison.OrdinalIgnoreCase);

        var blockedWebkitImageSet = HtmlSanitizer.SanitizeCss("body{background-image:-webkit-image-set(\"https://evil.test/leak.png\" 1x);}");
        Assert.DoesNotContain("evil.test", blockedWebkitImageSet, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", blockedWebkitImageSet, StringComparison.OrdinalIgnoreCase);

        var blockedSrcFunc = HtmlSanitizer.SanitizeCss("body{background-image:src(\"https://evil.test/leak.png\");}");
        Assert.DoesNotContain("evil.test", blockedSrcFunc, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", blockedSrcFunc, StringComparison.OrdinalIgnoreCase);

        var preserved = HtmlSanitizer.SanitizeCss("body{background-image:url(data:image/png;base64,iVBORw0KGgo//test==);}");
        Assert.Contains("data:image/png;base64,iVBORw0KGgo//test==", preserved, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitize_PreservesSafeMarkupAndInlineRasterDataUri()
    {
        const string safe = "<div class=\"note\"><h3>Summary</h3><p style=\"color:#6b3f6b\">All checks passed.</p><img src=\"data:image/png;base64,iVBORw0KGgo=\" alt=\"ok\" /></div>";
        var sanitized = HtmlSanitizer.Sanitize(safe);

        Assert.Contains("<h3>Summary</h3>", sanitized);
        Assert.Contains("All checks passed.", sanitized);
        Assert.Contains("data:image/png;base64,iVBORw0KGgo=", sanitized);
    }

    [Fact]
    public void ValidateRasterImage_AcceptsValidPngJpegAndWebpUpTo2Mb()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01 };
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        var webp = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50 };

        Assert.True(HtmlSanitizer.ValidateRasterImage(png, "image/png", out var pngType, out var pngErr));
        Assert.Equal("image/png", pngType);
        Assert.Null(pngErr);

        Assert.True(HtmlSanitizer.ValidateRasterImage(jpeg, "image/jpeg", out var jpgType, out var jpgErr));
        Assert.Equal("image/jpeg", jpgType);
        Assert.Null(jpgErr);

        Assert.True(HtmlSanitizer.ValidateRasterImage(webp, "image/webp", out var webpType, out var webpErr));
        Assert.Equal("image/webp", webpType);
        Assert.Null(webpErr);
    }

    [Fact]
    public void ValidateRasterImage_RejectsSvgMismatchedMimeAndOversizedPayloads()
    {
        var svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
        Assert.False(HtmlSanitizer.ValidateRasterImage(svgBytes, "image/svg+xml", out _, out var svgMimeErr));
        Assert.Contains("SVG", svgMimeErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(HtmlSanitizer.ValidateRasterImage(svgBytes, "image/png", out _, out var svgMagicErr));
        Assert.Contains("magic bytes", svgMagicErr, StringComparison.OrdinalIgnoreCase);

        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        Assert.False(HtmlSanitizer.ValidateRasterImage(pngBytes, "image/jpeg", out _, out var mismatchErr));
        Assert.Contains("does not match", mismatchErr, StringComparison.OrdinalIgnoreCase);

        var oversized = new byte[HtmlSanitizer.MaxRasterAssetBytes + 1];
        Array.Copy(pngBytes, oversized, pngBytes.Length);
        Assert.False(HtmlSanitizer.ValidateRasterImage(oversized, "image/png", out _, out var sizeErr));
        Assert.Contains("exceeds maximum", sizeErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(HtmlSanitizer.ValidateRasterImage([], "image/png", out _, out var emptyErr));
        Assert.Contains("empty", emptyErr, StringComparison.OrdinalIgnoreCase);
    }
}
