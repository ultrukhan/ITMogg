using System.Text.RegularExpressions;

namespace RoomieSync.Services.Logging;

public static class LogSanitizer
{
    private static readonly Regex ConnectionPasswordRegex =
        new(@"(?i)(Password|Pwd)\s*=\s*[^;""'\r\n]*", RegexOptions.Compiled);

    private static readonly Regex GoogleApiKeyRegex =
        new(@"AIza[0-9A-Za-z\-_]{10,}", RegexOptions.Compiled);

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "(empty)";
        email = email.Trim();
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        return email[0] + "***" + email[at..];
    }

    public static string FileName(string? path)
        => string.IsNullOrWhiteSpace(path) ? "(none)" : Path.GetFileName(path);

    public static string MaskConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return "(empty)";
        return ConnectionPasswordRegex.Replace(connectionString, "$1=***");
    }

    public static string RedactSecrets(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var masked = ConnectionPasswordRegex.Replace(text, "$1=***");
        return GoogleApiKeyRegex.Replace(masked, "AIza***");
    }
}
