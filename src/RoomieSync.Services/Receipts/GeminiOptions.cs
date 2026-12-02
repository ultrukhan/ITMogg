namespace RoomieSync.Services.Receipts;

public sealed class GeminiOptions
{
    public const string Section = "Gemini";

    public string? ApiKey { get; set; }

    public string Model { get; set; } = "gemini-2.5-flash";

    public int TimeoutSeconds { get; set; } = 5;

    public bool UseMock { get; set; }

    public string? ResolveApiKey()
    {
        var candidate = !string.IsNullOrWhiteSpace(ApiKey)
            ? ApiKey
            : Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        return IsConfiguredKey(candidate) ? candidate!.Trim() : null;
    }

    private static bool IsConfiguredKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        return !trimmed.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase)
               && !trimmed.Equals("CHANGE_ME", StringComparison.OrdinalIgnoreCase)
               && !(trimmed.StartsWith('<') && trimmed.EndsWith('>'));
    }
}
