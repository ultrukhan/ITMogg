using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RoomieSync.Core.Common;
using RoomieSync.Data;
using RoomieSync.Data.Seed;
using RoomieSync.Services.Logging;
using RoomieSync.Services.Receipts;

namespace RoomieSync.Tests;

public sealed class SecretHygieneTests
{
    [Fact]
    public void DemoPassword_IsRuntimeGeneratedAndPassesPasswordPolicy()
    {
        var exception = Record.Exception(() => InputValidator.ValidatePassword(DemoDataSeeder.DemoPassword));
        Assert.Null(exception);
    }

    [Fact]
    public void GeminiOptions_TreatsPlaceholderKeyAsUnconfigured()
    {
        var options = new GeminiOptions { ApiKey = "YOUR_GEMINI_API_KEY" };
        Assert.Null(options.ResolveApiKey());
    }

    [Fact]
    public void GeminiOptions_ReturnsConfiguredApiKeyTrimmed()
    {
        var options = new GeminiOptions { ApiKey = "  test-valid-key-value  " };
        Assert.Equal("test-valid-key-value", options.ResolveApiKey());
    }

    [Fact]
    public void LogSanitizer_MasksPasswordInConnectionString()
    {
        var sanitized = LogSanitizer.MaskConnectionString("Host=localhost;Database=roomiesync;Username=postgres;Password=MySuperSecret123;Port=5432");
        Assert.Equal("Host=localhost;Database=roomiesync;Username=postgres;Password=***;Port=5432", sanitized);
    }

    [Fact]
    public void LogSanitizer_RedactsApiKeyFromDiagnosticText()
    {
        var redacted = LogSanitizer.RedactSecrets("Failed calling key=AIzaSyDummyToken1234567890 with Password=secret");
        Assert.Equal("Failed calling key=AIza*** with Password=***", redacted);
    }

    [Fact]
    public void DataOptions_ReadsConnectionStringFromEnvironmentVariableFallback()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Data:Provider"] = "Postgres" })
            .Build();
        var resolved = DataServiceCollectionExtensions.ResolveConnectionString(
            config,
            key => key == "ROOMIESYNC_CONNECTION_STRING" ? "Host=localhost;Database=rs;Username=u;Password=p" : null);
        Assert.Equal("Host=localhost;Database=rs;Username=u;Password=p", resolved);
    }

    [Fact]
    public void AppSettings_DoesNotContainPopulatedSecrets()
    {
        var repoRoot = FindRepoRoot();
        var json = File.ReadAllText(Path.Combine(repoRoot, "src", "RoomieSync.App", "appsettings.json"));
        using var doc = JsonDocument.Parse(json);
        var geminiKey = doc.RootElement.GetProperty("Gemini").GetProperty("ApiKey").GetString();
        var connStr = doc.RootElement.GetProperty("ConnectionStrings").GetProperty("RoomieSync").GetString();
        Assert.True(string.IsNullOrEmpty(geminiKey) && string.IsNullOrEmpty(connStr));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RoomieSync.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
