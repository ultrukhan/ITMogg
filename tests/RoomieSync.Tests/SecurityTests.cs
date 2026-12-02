using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RoomieSync.Core.Abstractions.Repositories;
using RoomieSync.Core.Abstractions.Services;
using RoomieSync.Core.Common;
using RoomieSync.Core.Models;
using RoomieSync.Core.Security;
using RoomieSync.Data;
using RoomieSync.Data.Seed;
using RoomieSync.Services;
using RoomieSync.Services.Maintenance;
using static RoomieSync.Tests.TestData;

namespace RoomieSync.Tests;

public sealed class SecurityTests
{
    [Fact]
    public async Task AuthService_RejectsSqlInjectionPayloadInEmail()
    {
        using var sp = TestHost.Build(seed: true);
        var auth = sp.GetRequiredService<IAuthService>();
        var result = await auth.LoginAsync("admin' OR '1'='1@test.com", "Secret123");
        Assert.Equal(LoginStatus.InvalidCredentials, result.Status);
    }

    [Fact]
    public void ExpenseService_RejectsCrlfLogInjectionInTitle()
    {
        using var sp = TestHost.Build(seed: false);
        var expenses = sp.GetRequiredService<IExpenseService>();
        var memberId = Guid.NewGuid();
        var result = expenses.Validate(new NewExpenseRequest(
            "Dinner\r\n[INF] forged",
            MediumExpenseAmount,
            DefaultTestNow,
            ExpenseCategory.Groceries,
            memberId,
            SplitMethod.Equally,
            [new ShareInput(memberId, EqualShareWeight)]));
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task BackupService_RejectsPathTraversalInExportPath()
    {
        using var sp = TestHost.Build(seed: true);
        var backup = sp.GetRequiredService<IBackupService>();
        var auth = sp.GetRequiredService<IAuthService>();
        var login = await auth.LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        await Assert.ThrowsAsync<DomainException>(() => backup.ExportBackupAsync(login.Household!.Id, "../../evil.json"));
    }

    [Fact]
    public async Task ExportService_RejectsPathTraversalInCsvPath()
    {
        using var sp = TestHost.Build(seed: false);
        var export = sp.GetRequiredService<IExportService>();
        await Assert.ThrowsAsync<DomainException>(() => export.ExportExpensesCsvAsync("..\\evil.csv", Array.Empty<ReportRow>()));
    }

    [Fact]
    public async Task ReceiptStorage_RejectsExecutableFileExtension()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "rs-sec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var exePath = Path.Combine(tempDir, "payload.exe");
            await File.WriteAllBytesAsync(exePath, [0x4D, 0x5A, 0x90, 0x00]);
            var storage = new ReceiptStorageService(Path.Combine(tempDir, "store"));
            await Assert.ThrowsAsync<DomainException>(() => storage.SaveReceiptImageAsync(exePath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportService_NeutralizesCsvFormulaInjection()
    {
        using var sp = TestHost.Build(seed: false);
        var export = sp.GetRequiredService<IExportService>();
        var tempDir = Path.Combine(Path.GetTempPath(), "rs-csv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var csvPath = Path.Combine(tempDir, "safe.csv");
            await export.ExportExpensesCsvAsync(csvPath,
            [
                new ReportRow(DefaultTestNow.Date, "=CMD|' /C calc'!A0", "Other", "Maya", MediumExpenseAmount, ExportRowYourShare)
            ]);
            var content = await File.ReadAllTextAsync(csvPath);
            Assert.Contains("'=CMD|", content, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task BackupService_RejectsMalformedJsonBackup()
    {
        using var sp = TestHost.Build(seed: false);
        var backup = sp.GetRequiredService<IBackupService>();
        var tempFile = Path.Combine(Path.GetTempPath(), $"broken_{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(tempFile, "{ not valid json");
        try
        {
            await Assert.ThrowsAsync<DomainException>(() => backup.RestoreBackupAsync(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void PasswordHasher_ProducesUniqueSaltedHashesForIdenticalPasswords()
    {
        var hasher = new Pbkdf2PasswordHasher();
        var (hash1, _) = hasher.Hash("StrongPass123");
        var (hash2, _) = hasher.Hash("StrongPass123");
        Assert.NotEqual(hash1, hash2);
    }

    [Fact]
    public async Task AuthService_LocksAccountAfterThreeFailedAttempts_EvenWithCorrectPassword()
    {
        using var sp = TestHost.Build(seed: true);
        var auth = sp.GetRequiredService<IAuthService>();
        for (var i = 0; i < 3; i++)
            await auth.LoginAsync(DemoDataSeeder.DemoAdminEmail, "WrongPass123");

        var lockedResult = await auth.LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        Assert.Equal(LoginStatus.LockedOut, lockedResult.Status);
    }

    [Fact]
    public async Task AuthService_RejectsInactiveMemberLogin()
    {
        using var sp = TestHost.Build(seed: false);
        var households = sp.GetRequiredService<IHouseholdService>();
        var auth = sp.GetRequiredService<IAuthService>();
        var membersRepo = sp.GetRequiredService<IMemberRepository>();

        var (h, _) = await households.CreateHouseholdAsync(
            new NewHouseholdRequest("Sec Home", "Admin", "adm@example.com", "Secret123", ["Peer"]));
        var peer = (await households.GetMembersAsync(h.Id)).Single(m => m.DisplayName == "Peer");
        await auth.SetCredentialsAsync(peer.Id, "peer@example.com", "PeerPass123");
        peer.IsActive = false;
        await membersRepo.UpdateAsync(peer);

        var result = await auth.LoginAsync("peer@example.com", "PeerPass123");
        Assert.Equal(LoginStatus.InvalidCredentials, result.Status);
    }

    [Fact]
    public async Task ExpenseService_BlocksNonParticipantFromDeletingExpense()
    {
        using var sp = TestHost.Build(seed: false);
        var households = sp.GetRequiredService<IHouseholdService>();
        var expenses = sp.GetRequiredService<IExpenseService>();

        var (h, admin) = await households.CreateHouseholdAsync(
            new NewHouseholdRequest("Access Home", "Admin", "adm@example.com", "Secret123", ["Bob", "Cara"]));
        var members = await households.GetMembersAsync(h.Id);
        var bob = members.Single(m => m.DisplayName == "Bob");
        var cara = members.Single(m => m.DisplayName == "Cara");

        var exp = await expenses.AddExpenseAsync(h.Id, new NewExpenseRequest(
            "Admin Bob Dinner", MediumExpenseAmount, DefaultTestNow, ExpenseCategory.Groceries, admin.Id, SplitMethod.Equally,
            [new ShareInput(admin.Id, EqualShareWeight), new ShareInput(bob.Id, EqualShareWeight)]));

        await Assert.ThrowsAsync<DomainException>(() => expenses.RequestOrApproveDeleteAsync(exp.Id, cara.Id));
    }

    [Fact]
    public async Task BalanceService_BlocksThirdPartyFromConfirmingSettlement()
    {
        using var sp = TestHost.Build(seed: false);
        var households = sp.GetRequiredService<IHouseholdService>();
        var balances = sp.GetRequiredService<IBalanceService>();

        var (h, admin) = await households.CreateHouseholdAsync(
            new NewHouseholdRequest("Settle Home", "Admin", "adm@example.com", "Secret123", ["Bob", "Cara"]));
        var members = await households.GetMembersAsync(h.Id);
        var bob = members.Single(m => m.DisplayName == "Bob");
        var cara = members.Single(m => m.DisplayName == "Cara");

        await Assert.ThrowsAsync<DomainException>(() =>
            balances.InitiateOrConfirmSettlementAsync(h.Id, new Transfer(bob.Id, admin.Id, SettlementTransferAmount), cara.Id));
    }

    [Fact]
    public async Task HouseholdService_PreventsDeletingHouseholdAdmin()
    {
        using var sp = TestHost.Build(seed: false);
        var households = sp.GetRequiredService<IHouseholdService>();
        var (_, admin) = await households.CreateHouseholdAsync(
            new NewHouseholdRequest("Admin Home", "Admin", "adm@example.com", "Secret123", ["Bob"]));
        Assert.False(await households.CanDeleteMemberAsync(admin.Id));
    }

    [Fact]
    public void ExceptionLoggingProxy_ForwardsTechnicalFailureToCallback_WithoutSwallowing()
    {
        Exception? captured = null;
        var proxy = ExceptionLoggingProxy<IFailingService>.Create(
            new FailingService(),
            (ex, _) => captured = ex);

        try
        {
            proxy.Fail();
        }
        catch (InvalidOperationException)
        {
        }

        Assert.IsType<InvalidOperationException>(captured);
    }

    [Fact]
    public async Task AuthService_FailedLoginLogsNeverExposePassword()
    {
        var (sp, sink) = BuildLoggedHost();
        using var _ = sp;
        const string attemptedSecret = "S3cr3tAttempt!";
        await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, attemptedSecret);
        Assert.DoesNotContain(sink.Entries, e => e.Message.Contains(attemptedSecret, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AuthService_FailedLoginLogsMaskEmailAddress()
    {
        var (sp, sink) = BuildLoggedHost();
        using var _ = sp;
        await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, "WrongPass123");
        Assert.DoesNotContain(sink.Entries, e => e.Message.Contains(DemoDataSeeder.DemoAdminEmail, StringComparison.OrdinalIgnoreCase));
    }

    private static (ServiceProvider Provider, CapturingLoggerProvider Sink) BuildLoggedHost()
    {
        var sink = new CapturingLoggerProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Data:Provider"] = "InMemory",
            ["Data:SeedDemoData"] = "true",
            ["Gemini:UseMock"] = "true"
        }).Build();
        var services = new ServiceCollection().AddRoomieSyncData(config).AddRoomieSyncServices(config);
        services.AddSingleton<IClock>(new FakeClock(DefaultTestNow));
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(sink));
        var sp = services.BuildServiceProvider();
        sp.InitializeRoomieSyncDataAsync().GetAwaiter().GetResult();
        sink.Clear();
        return (sp, sink);
    }

    public interface IFailingService
    {
        void Fail();
    }

    private sealed class FailingService : IFailingService
    {
        public void Fail() => throw new InvalidOperationException("Simulated DB timeout");
    }
}
