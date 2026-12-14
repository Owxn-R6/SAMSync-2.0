using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SamSyncOrbit.Documents;

public static partial class HtmlSanitizer
{
    public const int MaxRasterAssetBytes = 2 * 1024 * 1024; // 2,097,152 bytes

    private static readonly HashSet<string> AllowedRasterMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png",
        "image/jpeg",
        "image/webp"
    };

    private static readonly HashSet<string> DropContentTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script",
        "style",
        "iframe",
        "object",
        "embed",
        "svg",
        "math",
        "form",
        "applet",
        "link",
        "meta",
        "base",
        "noscript",
        "template",
        "textarea",
        "title"
    };

    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "br", "div", "span",
        "strong", "b", "em", "i", "u", "s", "sub", "sup", "small",
        "ul", "ol", "li",
        "h1", "h2", "h3", "h4", "h5", "h6",
        "table", "thead", "tbody", "tfoot", "tr", "th", "td", "caption", "colgroup", "col",
        "blockquote", "pre", "code", "hr",
        "a", "img"
    };

    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "br", "hr", "img", "col"
    };

    private static readonly HashSet<string> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "class", "id", "title", "alt",
        "colspan", "rowspan", "align", "valign",
        "width", "height",
        "href", "src", "style"
    };

    private static readonly HashSet<string> AllowedAlignValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "left", "right", "center", "justify", "top", "middle", "bottom", "baseline"
    };

    public static bool IsAllowedRasterContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var mime = contentType.Split(';', 2)[0].Trim();
        return AllowedRasterMimeTypes.Contains(mime);
    }

    public static string? DetectRasterContentType(ReadOnlySpan<byte> bytes)
    {
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return "image/png";
        }

        // JPEG: FF D8 FF
        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        // WEBP: RIFF....WEBP
        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return "image/webp";
        }

        return null;
    }

    public static bool ValidateRasterImage(
        byte[]? bytes,
        string? declaredContentType,
        out string detectedContentType,
        out string? error)
    {
        detectedContentType = string.Empty;

        if (bytes is null || bytes.Length == 0)
        {
            error = "Image payload is empty.";
            return false;
        }

        if (bytes.Length > MaxRasterAssetBytes)
        {
            error = $"Image size {bytes.Length} bytes exceeds maximum allowed {MaxRasterAssetBytes} bytes (2 MB).";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(declaredContentType))
        {
            var mime = declaredContentType.Split(';', 2)[0].Trim();
            if (mime.Contains("svg", StringComparison.OrdinalIgnoreCase))
            {
                error = "SVG images are disallowed for security reasons. Upload PNG, JPEG, or WEBP.";
                return false;
            }

            if (!IsAllowedRasterContentType(mime))
            {
                error = $"Unsupported image content type '{mime}'. Allowed types: image/png, image/jpeg, image/webp.";
                return false;
            }
        }

        var sniffed = DetectRasterContentType(bytes);
        if (sniffed is null)
        {
            error = "File magic bytes do not match a valid PNG, JPEG, or WEBP raster image.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(declaredContentType))
        {
            var mime = declaredContentType.Split(';', 2)[0].Trim();
            if (!string.Equals(mime, sniffed, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Declared content type '{mime}' does not match detected image format '{sniffed}'.";
                return false;
            }
        }

        detectedContentType = sniffed;
        error = null;
        return true;
    }

    public static string Sanitize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        // Fixed-point loop guarantees tag/comment removal can never reconstitute a new dangerous tag
        var current = html;
        for (var pass = 0; pass < 5; pass++)
        {
            var next = SanitizeSinglePass(current);
            if (string.Equals(next, current, StringComparison.Ordinal))
            {
                return next;
            }
            current = next;
        }

        return current;
    }

    private static string SanitizeSinglePass(string input)
    {
        var sb = new StringBuilder(input.Length);
        var dropStack = new Stack<string>();
        var i = 0;
        var len = input.Length;

        while (i < len)
        {
            if (input[i] != '<')
            {
                var nextLt = input.IndexOf('<', i);
                var end = nextLt < 0 ? len : nextLt;
                if (dropStack.Count == 0)
                {
                    sb.Append(input, i, end - i);
                }
                i = end;
                continue;
            }

            // HTML comment: <!-- ... -->
            if (i + 3 < len && input[i + 1] == '!' && input[i + 2] == '-' && input[i + 3] == '-')
            {
                var closeIdx = input.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = closeIdx < 0 ? len : closeIdx + 3;
                continue;
            }

            // DOCTYPE / bogus comment / processing instruction: <!...> or <?...>
            if (i + 1 < len && (input[i + 1] == '!' || input[i + 1] == '?'))
            {
                var closeIdx = input.IndexOf('>', i + 2);
                i = closeIdx < 0 ? len : closeIdx + 1;
                continue;
            }

            // Determine whether this '<' opens a tag (must start with ASCII letter or '/' + optional spaces + ASCII letter)
            var isClosing = i + 1 < len && input[i + 1] == '/';
            var nameStart = isClosing ? i + 2 : i + 1;
            if (isClosing)
            {
                while (nameStart < len && char.IsWhiteSpace(input[nameStart]))
                {
                    nameStart++;
                }
            }

            if (nameStart >= len || !char.IsAsciiLetter(input[nameStart]))
            {
                // Stray '<' that is not a tag: encode safely when not dropping
                if (dropStack.Count == 0)
                {
                    sb.Append("&lt;");
                }
                i++;
                continue;
            }

            // Read tag name
            var nameEnd = nameStart;
            while (nameEnd < len && IsTagNameChar(input[nameEnd]))
            {
                nameEnd++;
            }
            var tagName = input[nameStart..nameEnd];

            // Parse attributes up to the real closing '>' (respecting quoted strings so '>' inside quotes never closes the tag)
            var pos = nameEnd;
            var attrs = new List<(string Name, string? Value)>();
            var selfClosing = false;

            while (pos < len)
            {
                // Skip whitespace and '/' separators (e.g. <img/onerror=...>)
                while (pos < len && (char.IsWhiteSpace(input[pos]) || input[pos] == '/'))
                {
                    if (input[pos] == '/')
                    {
                        selfClosing = true;
                    }
                    pos++;
                }

                if (pos >= len)
                {
                    break;
                }

                if (input[pos] == '>')
                {
                    pos++;
                    break;
                }

                // Reset selfClosing if more attributes follow the '/'
                selfClosing = false;

                var attrNameStart = pos;
                while (pos < len && !char.IsWhiteSpace(input[pos]) && input[pos] != '=' && input[pos] != '>' && input[pos] != '/')
                {
                    pos++;
                }

                var attrName = input[attrNameStart..pos];
                while (pos < len && char.IsWhiteSpace(input[pos]))
                {
                    pos++;
                }

                string? attrValue = null;
                if (pos < len && input[pos] == '=')
                {
                    pos++;
                    while (pos < len && char.IsWhiteSpace(input[pos]))
                    {
                        pos++;
                    }

                    if (pos < len && (input[pos] == '"' || input[pos] == '\''))
                    {
                        var quote = input[pos++];
                        var valStart = pos;
                        while (pos < len && input[pos] != quote)
                        {
                            pos++;
                        }
                        attrValue = input[valStart..pos];
                        if (pos < len && input[pos] == quote)
                        {
                            pos++;
                        }
                    }
                    else
                    {
                        var valStart = pos;
                        while (pos < len && !char.IsWhiteSpace(input[pos]) && input[pos] != '>')
                        {
                            pos++;
                        }
                        attrValue = input[valStart..pos];
                    }
                }

                if (!string.IsNullOrEmpty(attrName))
                {
                    attrs.Add((attrName, attrValue));
                }
            }

            i = pos;

            // Handle drop-content tags (e.g. script, style, svg, iframe, ...)
            if (DropContentTags.Contains(tagName))
            {
                if (isClosing)
                {
                    if (dropStack.Contains(tagName, StringComparer.OrdinalIgnoreCase))
                    {
                        while (dropStack.Count > 0)
                        {
                            var popped = dropStack.Pop();
                            if (popped.Equals(tagName, StringComparison.OrdinalIgnoreCase))
                            {
                                break;
                            }
                        }
                    }
                }
                else if (!selfClosing)
                {
                    dropStack.Push(tagName);
                }

                continue;
            }

            // Inside a dropped element: discard all nested tags & text
            if (dropStack.Count > 0)
            {
                continue;
            }

            // Only emit allowlisted tags
            if (!AllowedTags.Contains(tagName))
            {
                continue;
            }

            var normalizedTag = tagName.ToLowerInvariant();
            if (isClosing)
            {
                if (!VoidTags.Contains(normalizedTag))
                {
                    sb.Append("</").Append(normalizedTag).Append('>');
                }
                continue;
            }

            sb.Append('<').Append(normalizedTag);
            AppendSanitizedAttributes(sb, normalizedTag, attrs);
            if (VoidTags.Contains(normalizedTag))
            {
                sb.Append(" />");
            }
            else
            {
                sb.Append('>');
            }
        }

        return sb.ToString();
    }

    private static void AppendSanitizedAttributes(
        StringBuilder sb,
        string tagName,
        List<(string Name, string? Value)> attrs)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawName, rawValue) in attrs)
        {
            var name = rawName.Trim().ToLowerInvariant();

            // Explicitly block any event handler or srcdoc or non-allowlisted attribute
            if (name.StartsWith("on", StringComparison.Ordinal) ||
                name == "srcdoc" ||
                !AllowedAttributes.Contains(name))
            {
                continue;
            }

            // Restrict href to <a> and src to <img>
            if (name == "href" && tagName != "a") continue;
            if (name == "src" && tagName != "img") continue;

            if (!seen.Add(name))
            {
                continue;
            }

            var decodedVal = rawValue is null ? string.Empty : DecodeHtmlEntitiesLenient(rawValue);

            switch (name)
            {
                case "href":
                {
                    if (!IsSafeAnchorHref(decodedVal))
                    {
                        continue;
                    }
                    sb.Append(" href=\"").Append(WebUtility.HtmlEncode(decodedVal.Trim())).Append('"');
                    break;
                }
                case "src":
                {
                    if (!IsSafeRasterDataUri(decodedVal))
                    {
                        continue;
                    }
                    var compact = ControlAndWhitespaceRegex().Replace(decodedVal, string.Empty);
                    sb.Append(" src=\"").Append(WebUtility.HtmlEncode(compact)).Append('"');
                    break;
                }
                case "style":
                {
                    var cleanCss = SanitizeCss(decodedVal);
                    if (string.IsNullOrWhiteSpace(cleanCss))
                    {
                        continue;
                    }
                    sb.Append(" style=\"").Append(WebUtility.HtmlEncode(cleanCss)).Append('"');
                    break;
                }
                case "colspan":
                case "rowspan":
                {
                    if (!DigitsOnlyRegex().IsMatch(decodedVal.Trim()))
                    {
                        continue;
                    }
                    sb.Append(' ').Append(name).Append("=\"").Append(decodedVal.Trim()).Append('"');
                    break;
                }
                case "width":
                case "height":
                {
                    var trimmed = decodedVal.Trim();
                    if (!CssDimensionRegex().IsMatch(trimmed))
                    {
                        continue;
                    }
                    sb.Append(' ').Append(name).Append("=\"").Append(WebUtility.HtmlEncode(trimmed)).Append('"');
                    break;
                }
                case "align":
                case "valign":
                {
                    var trimmed = decodedVal.Trim().ToLowerInvariant();
                    if (!AllowedAlignValues.Contains(trimmed))
                    {
                        continue;
                    }
                    sb.Append(' ').Append(name).Append("=\"").Append(trimmed).Append('"');
                    break;
                }
                default:
                {
                    // class, id, title, alt
                    sb.Append(' ').Append(name).Append("=\"").Append(WebUtility.HtmlEncode(decodedVal)).Append('"');
                    break;
                }
            }
        }
    }

    public static string SanitizeCss(string? css)
    {
        if (string.IsNullOrWhiteSpace(css))
        {
            return string.Empty;
        }

        var cleaned = css;
        for (var pass = 0; pass < 4; pass++)
        {
            var prev = cleaned;

            // Decode CSS backslash escapes (e.g., e\78pression or \3c /style) so obfuscated keywords are caught
            cleaned = CssEscapeRegex().Replace(cleaned, match =>
            {
                var hex = match.Groups["hex"].Value;
                if (!string.IsNullOrEmpty(hex) &&
                    int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var codePoint) &&
                    codePoint is > 0 and <= 0x10FFFF &&
                    !(codePoint is >= 0xD800 and <= 0xDFFF))
                {
                    return char.ConvertFromUtf32(codePoint);
                }
                return match.Groups["lit"].Value;
            });

            // Strip any HTML tag delimiters so CSS can never break out of <style>
            cleaned = cleaned.Replace("<", string.Empty, StringComparison.Ordinal)
                             .Replace(">", string.Empty, StringComparison.Ordinal);

            // Strip CSS comments that could split keywords like ex/**/pression
            cleaned = CssCommentRegex().Replace(cleaned, string.Empty);

            // Strip dangerous CSS constructs
            cleaned = CssExpressionRegex().Replace(cleaned, "/*blocked*/");
            cleaned = CssBehaviorRegex().Replace(cleaned, "/*blocked*/");
            cleaned = CssImportRegex().Replace(cleaned, string.Empty);

            // Strip unsafe url(...) references (including unclosed url(...) at EOF)
            cleaned = CssUrlRegex().Replace(cleaned, match =>
            {
                var inner = match.Groups["url"].Value.Trim().Trim('\'', '"');
                return IsSafeCssUrl(inner) ? match.Value : "none";
            });

            // Strip image-set(...) / -webkit-image-set(...) and CSS src(...) functions that can issue requests without url()
            cleaned = CssImageSetRegex().Replace(cleaned, "none");
            cleaned = CssSrcFuncRegex().Replace(cleaned, "none");

            // Strip any remaining bare http(s):// or protocol-relative // URLs inside CSS
            cleaned = CssBareExternalUrlRegex().Replace(cleaned, "/*blocked*/");

            if (string.Equals(cleaned, prev, StringComparison.Ordinal))
            {
                break;
            }
        }

        return cleaned.Trim();
    }

    public static bool IsSafeRasterDataUri(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return false;
        }

        var decoded = DecodeHtmlEntitiesLenient(rawValue);
        var normalized = ControlAndWhitespaceRegex().Replace(decoded, string.Empty);

        return SafeRasterDataUriRegex().IsMatch(normalized);
    }

    public static string ComputeSha256Hex(byte[] bytes)
    {
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    public static string ComputeSha256Hex(string text)
        => ComputeSha256Hex(Encoding.UTF8.GetBytes(text));

    private static bool IsSafeAnchorHref(string rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return false;
        }

        var decoded = DecodeHtmlEntitiesLenient(rawValue);
        var normalized = ControlAndWhitespaceRegex().Replace(decoded, string.Empty);

        if (normalized.StartsWith('#'))
        {
            return true;
        }

        if (normalized.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool IsSafeCssUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var decoded = DecodeHtmlEntitiesLenient(url);
        var normalized = ControlAndWhitespaceRegex().Replace(decoded, string.Empty);

        if (normalized.StartsWith('#'))
        {
            return !normalized.Contains('<') && !normalized.Contains('>');
        }

        return SafeRasterDataUriRegex().IsMatch(normalized);
    }

    /// <summary>
    /// Decodes HTML5 numeric character references (both with and without trailing semicolons)
    /// as well as named HTML entities so obfuscated schemes like &#x6a;avascript: or &#106avascript: are normalized.
    /// </summary>
    public static string DecodeHtmlEntitiesLenient(string input)
    {
        if (string.IsNullOrEmpty(input) || !input.Contains('&'))
        {
            return input;
        }

        var current = input;
        for (var pass = 0; pass < 2; pass++)
        {
            var prev = current;

            // Hexadecimal numeric character references (with or without ';')
            current = HexEntityRegex().Replace(current, m =>
            {
                if (int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out var cp))
                {
                    return ConvertCodePointSafe(cp);
                }
                return m.Value;
            });

            // Decimal numeric character references (with or without ';')
            current = DecEntityRegex().Replace(current, m =>
            {
                if (int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Integer, null, out var cp))
                {
                    return ConvertCodePointSafe(cp);
                }
                return m.Value;
            });

            // Named entities
            current = WebUtility.HtmlDecode(current);

            if (string.Equals(current, prev, StringComparison.Ordinal))
            {
                break;
            }
        }

        return current;
    }

    private static string ConvertCodePointSafe(int cp)
    {
        if (cp <= 0 || cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF))
        {
            return "\uFFFD";
        }
        return char.ConvertFromUtf32(cp);
    }

    private static bool IsTagNameChar(char c)
        => char.IsAsciiLetterOrDigit(c) || c == '-' || c == ':' || c == '_';

    [GeneratedRegex(@"&#[xX]([0-9a-fA-F]{1,8});?", RegexOptions.Compiled)]
    private static partial Regex HexEntityRegex();

    [GeneratedRegex(@"&#([0-9]{1,8});?", RegexOptions.Compiled)]
    private static partial Regex DecEntityRegex();

    [GeneratedRegex(@"[\s\x00-\x1F\x7F]+", RegexOptions.Compiled)]
    private static partial Regex ControlAndWhitespaceRegex();

    [GeneratedRegex(@"^data:image/(?:png|jpeg|webp);base64,[A-Za-z0-9+/=]+$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SafeRasterDataUriRegex();

    [GeneratedRegex(@"^\d+$", RegexOptions.Compiled)]
    private static partial Regex DigitsOnlyRegex();

    [GeneratedRegex(@"^\d+(?:\.\d+)?(?:px|%|mm|cm|em|rem)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssDimensionRegex();

    [GeneratedRegex(@"\\(?:(?<hex>[0-9a-fA-F]{1,6})\s?|(?<lit>.))", RegexOptions.Compiled)]
    private static partial Regex CssEscapeRegex();

    [GeneratedRegex(@"/\*[\s\S]*?\*/", RegexOptions.Compiled)]
    private static partial Regex CssCommentRegex();

    [GeneratedRegex(@"expression\s*\([^)]*(?:\)|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssExpressionRegex();

    [GeneratedRegex(@"(?:-moz-binding|behavior)\s*:[^;""']*", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssBehaviorRegex();

    [GeneratedRegex(@"@import\b[^;]*(?:;|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssImportRegex();

    [GeneratedRegex(@"url\s*\((?<url>[^)]*)(?:\)|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssUrlRegex();

    [GeneratedRegex(@"(?:-\w+-)?image-set\s*\([^)]*(?:\)|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssImageSetRegex();

    [GeneratedRegex(@"(?:^|(?<=[\s:,(]))src\s*\([^)]*(?:\)|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssSrcFuncRegex();

    [GeneratedRegex(@"(?:https?://|(?<=^|[\s:,(""'])//)[^\s""'();,<>]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssBareExternalUrlRegex();
}
