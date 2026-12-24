using System.Globalization;
using SamSync.Api.Models;

namespace SamSync.Api.Services;

/// <summary>
/// What a note attachment may be. Colleagues click these links, so only known file types in a data: URL are stored.
/// KEEP IN STEP with frontend/src/utils/attachments.ts.
/// </summary>
public static class NoteAttachmentRules
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly Dictionary<string, string[]> TypesByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = ["image/png"],
        [".jpg"] = ["image/jpeg"],
        [".jpeg"] = ["image/jpeg"],
        [".gif"] = ["image/gif"],
        [".webp"] = ["image/webp"],
        [".pdf"] = ["application/pdf"],
        [".doc"] = ["application/msword"],
        [".docx"] = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"],
        [".xls"] = ["application/vnd.ms-excel"],
        [".xlsx"] = ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"],
        [".ppt"] = ["application/vnd.ms-powerpoint"],
        [".pptx"] = ["application/vnd.openxmlformats-officedocument.presentationml.presentation"],
        [".csv"] = ["text/csv", "application/vnd.ms-excel"], // Windows reports CSV as Excel
        [".txt"] = ["text/plain"],
        [".log"] = ["text/plain"],
    };

    /// <summary>Why the attachments are refused, or null. Sets each size from the decoded content.</summary>
    public static string? Check(IEnumerable<NoteAttachment?> attachments)
    {
        foreach (var a in attachments)
        {
            if (a is null) return "An attachment is empty.";
            var name = a.FileName;
            if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.StartsWith('.') || name.Any(IsUnsafe))
                return "An attachment has an unsafe file name.";
            if (!IsAllowedType(name, a.ContentType))
                return $"\"{name}\" is not an allowed file type.";

            var prefix = $"data:{a.ContentType};base64,";
            if (a.DataUrl is null || !a.DataUrl.StartsWith(prefix, StringComparison.Ordinal))
                return $"The content of \"{name}\" does not match its file type.";

            var base64 = a.DataUrl.AsSpan(prefix.Length);
            if (base64.Length > (MaxBytes + 2) / 3 * 4) return $"\"{name}\" is larger than 5 MB.";
            var buffer = new byte[base64.Length];
            if (!Convert.TryFromBase64Chars(base64, buffer, out var size)) return $"\"{name}\" is not valid base64.";
            if (size > MaxBytes) return $"\"{name}\" is larger than 5 MB.";
            a.FileSizeBytes = size;
        }
        return null;
    }

    public static bool IsAllowedType(string fileName, string contentType)
        => TypesByExtension.TryGetValue(Path.GetExtension(fileName), out var types) && types.Contains(contentType);

    /// <summary>The bytes of an inline data: URL, base64 or percent-encoded (seed data and notes from before #219), or null.</summary>
    public static byte[]? Decode(string? dataUrl)
    {
        var comma = dataUrl?.IndexOf(',') ?? -1;
        if (dataUrl is null || !dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma < 0) return null;
        var payload = dataUrl[(comma + 1)..];
        if (!dataUrl[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            return System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
        try { return Convert.FromBase64String(payload); }
        catch (FormatException) { return null; }
    }

    // Path and reserved characters, control characters and invisible ones such as right-to-left override.
    private static bool IsUnsafe(char c) =>
        "/\\<>:\"|?*".Contains(c) || char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format;
}
