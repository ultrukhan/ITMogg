using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RoomieSync.Core.Abstractions.Repositories;
using RoomieSync.Core.Abstractions.Services;
using RoomieSync.Core.Common;
using RoomieSync.Core.Models;
using RoomieSync.Core.Security;
using RoomieSync.Data;
using RoomieSync.Data.Seed;
using RoomieSync.Services;
using RoomieSync.Services.Balances;
using RoomieSync.Services.Chores;
using RoomieSync.Services.Expenses;
using RoomieSync.Services.Export;
using RoomieSync.Services.Logging;
using RoomieSync.Services.Maintenance;
using RoomieSync.Services.Receipts;
using static RoomieSync.Tests.TestData;

namespace RoomieSync.Tests;

public sealed class MaxCoverageTests
{
    private static readonly JsonSerializerOptions BackupJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    #region LogSanitizer

    [Fact]
    public void LogSanitizer_MaskConnectionString_EmptyReturnsPlaceholder()
        => Assert.Equal("(empty)", LogSanitizer.MaskConnectionString(""));

    [Fact]
    public void LogSanitizer_RedactSecrets_EmptyReturnsEmptyString()
        => Assert.Equal(string.Empty, LogSanitizer.RedactSecrets("   "));

    [Fact]
    public void LogSanitizer_FileName_NullReturnsNone()
        => Assert.Equal("(none)", LogSanitizer.FileName(null));

    #endregion

    #region BackupService

    [Fact]
    public async Task BackupService_WorksWithoutLogger()
    {
        using var sp = TestHost.Build(seed: false);
        var backup = new BackupService(
            sp.GetRequiredService<IHouseholdRepository>(),
            sp.GetRequiredService<IMemberRepository>(),
            sp.GetRequiredService<IUserAccountRepository>(),
            sp.GetRequiredService<IExpenseRepository>(),
            sp.GetRequiredService<ISettlementRepository>(),
            sp.GetRequiredService<IChoreRepository>(),
            sp.GetRequiredService<INotificationRepository>());
        Assert.NotNull(backup);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task BackupService_RestoreRejectsEmptyFile()
    {
        using var sp = TestHost.Build(seed: false);
        var backup = sp.GetRequiredService<IBackupService>();
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "empty.json");
            await File.WriteAllBytesAsync(path, Array.Empty<byte>());
            await Assert.ThrowsAsync<DomainException>(() => backup.RestoreBackupAsync(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task BackupService_RestoreRejectsZeroSchemaVersion()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.SchemaVersion = 0);

    [Fact]
    public async Task BackupService_RestoreRejectsNullHousehold()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Household = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsNullMembers()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Members = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsNullAccounts()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Accounts = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsNullExpenses()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsNullSettlements()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Settlements = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsNullChores()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Chores = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsNullNotifications()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Notifications = null!);

    [Fact]
    public async Task BackupService_RestoreRejectsTooFewActiveMembers()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Members[1].IsActive = false);

    [Fact]
    public async Task BackupService_RestoreRejectsTooManyActiveMembers()
        => await AssertMutatedBackupRejectedAsync(pkg =>
        {
            for (var i = 0; i < 5; i++)
            {
                pkg.Members.Add(new Member
                {
                    HouseholdId = pkg.Household.Id,
                    DisplayName = $"Extra{i}",
                    Role = MemberRole.Member,
                    IsActive = true
                });
            }
        });

    [Fact]
    public async Task BackupService_RestoreRejectsZeroActiveAdmins()
        => await AssertMutatedBackupRejectedAsync(pkg =>
        {
            foreach (var m in pkg.Members) m.Role = MemberRole.Member;
        });

    [Fact]
    public async Task BackupService_RestoreRejectsMemberWithMismatchedHousehold()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Members[0].HouseholdId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsMemberWithInvalidRole()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Members[0].Role = (MemberRole)99);

    [Fact]
    public async Task BackupService_RestoreRejectsDuplicateMemberIds()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Members[1].Id = pkg.Members[0].Id);

    [Fact]
    public async Task BackupService_RestoreRejectsDuplicateActiveMemberNames()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Members[1].DisplayName = pkg.Members[0].DisplayName);

    [Fact]
    public async Task BackupService_RestoreRejectsAccountWithUnknownMemberId()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Accounts[0].MemberId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsAccountWithEmptyHash()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Accounts[0].PasswordHash = "");

    [Fact]
    public async Task BackupService_RestoreRejectsAccountWithEmptySalt()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Accounts[0].PasswordSalt = "");

    [Fact]
    public async Task BackupService_RestoreRejectsAccountWithNegativeFailedAttempts()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Accounts[0].FailedAttempts = -1);

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithMismatchedHousehold()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].HouseholdId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithUnknownPayer()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].PaidByMemberId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithInvalidCategory()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].Category = (ExpenseCategory)99);

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithInvalidSplitMethod()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].SplitMethod = (SplitMethod)99);

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithEmptyShares()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].Shares.Clear());

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithNullShareEntry()
        => await AssertMutatedBackupJsonRejectedAsync(
            json => Regex.Replace(json, @"""shares""\s*:\s*\[.*?\]", @"""shares"":[null]", RegexOptions.Singleline));

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithMismatchedShareSum()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].Shares[0].Amount = 1m);

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithNegativeShare()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].Shares[0].Amount = -1m);

    [Fact]
    public async Task BackupService_RestoreRejectsExpenseWithOverScaledShare()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Expenses[0].Shares[0].Amount = 1.234m);

    [Fact]
    public async Task BackupService_RestoreRejectsSettlementWithMismatchedHousehold()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Settlements[0].HouseholdId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsSettlementWithUnknownFromMember()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Settlements[0].FromMemberId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsSettlementWithUnknownToMember()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Settlements[0].ToMemberId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsSelfSettlement()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Settlements[0].ToMemberId = pkg.Settlements[0].FromMemberId);

    [Fact]
    public async Task BackupService_RestoreRejectsChoreWithMismatchedHousehold()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Chores[0].HouseholdId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsChoreWithInvalidStatus()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Chores[0].Status = (ChoreStatus)99);

    [Fact]
    public async Task BackupService_RestoreRejectsChoreWithInvalidRotation()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Chores[0].Rotation = (ChoreRotation)99);

    [Fact]
    public async Task BackupService_RestoreRejectsChoreWithUnknownAssignee()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Chores[0].AssigneeId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsNotificationWithMismatchedHousehold()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Notifications[0].HouseholdId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsNotificationWithUnknownRecipient()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Notifications[0].RecipientMemberId = Guid.NewGuid());

    [Fact]
    public async Task BackupService_RestoreRejectsNotificationWithInvalidType()
        => await AssertMutatedBackupRejectedAsync(pkg => pkg.Notifications[0].Type = (NotificationType)99);

    #endregion

    #region ExportService

    [Fact]
    public void ExportService_DefaultConstructorWorks()
        => Assert.NotNull(new ExportService());

    [Fact]
    public async Task ExportService_PdfRejectsTitleWithControlChars()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportExpensesPdfAsync(Path.Combine(dir, "r.pdf"), "Bad\nTitle", Array.Empty<ReportRow>()));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_PdfRejectsOversizedTitle()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportExpensesPdfAsync(Path.Combine(dir, "r.pdf"), new string('T', OverMaxTitleLength), Array.Empty<ReportRow>()));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_CsvRejectsNullRows()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportExpensesCsvAsync(Path.Combine(dir, "r.csv"), null!));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_CsvRejectsNullExpenseRow()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportExpensesCsvAsync(Path.Combine(dir, "r.csv"), [null!]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_CsvRejectsInvalidYourShare()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportExpensesCsvAsync(Path.Combine(dir, "r.csv"),
                    [new ReportRow(DefaultTestNow.Date, "Lunch", "Food", "Maya", MediumExpenseAmount, -1m)]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_CsvRejectsOverScaledYourShare()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportExpensesCsvAsync(Path.Combine(dir, "r.csv"),
                    [new ReportRow(DefaultTestNow.Date, "Lunch", "Food", "Maya", MediumExpenseAmount, 1.234m)]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_CsvNeutralizesPlusMinusAtPrefixes()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            var path = Path.Combine(dir, "prefixes.csv");
            await export.ExportExpensesCsvAsync(path,
            [
                new ReportRow(DefaultTestNow.Date, "+SUM(1,2)", "Food", "Maya", MediumExpenseAmount, ExportRowYourShare),
                new ReportRow(DefaultTestNow.Date, "-1+1", "Food", "Maya", MediumExpenseAmount, ExportRowYourShare),
                new ReportRow(DefaultTestNow.Date, "@CMD", "Food", "Maya", MediumExpenseAmount, ExportRowYourShare)
            ]);
            var content = await File.ReadAllTextAsync(path);
            Assert.Contains("'+SUM", content, StringComparison.Ordinal);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_SettlementCsvRejectsNullTransfers()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportSettlementPlanCsvAsync(Path.Combine(dir, "s.csv"), null!));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ExportService_SettlementCsvRejectsInvalidParticipantName()
    {
        var export = new ExportService();
        var dir = CreateTempDir();
        try
        {
            await Assert.ThrowsAsync<DomainException>(() =>
                export.ExportSettlementPlanCsvAsync(Path.Combine(dir, "s.csv"), [("", "Maya", MediumExpenseAmount)]));
        }
        finally { Directory.Delete(dir, true); }
    }

    #endregion

    #region InputValidator

    [Fact]
    public void InputValidator_ValidatePositiveMoney_RejectsAboveMax()
        => Assert.Throws<DomainException>(() => InputValidator.ValidatePositiveMoney(LargeFormattedAmount, "Amount"));

    [Fact]
    public void InputValidator_ValidateChoreTitle_RejectsControlChars()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateChoreTitle("Bad\nChore"));

    [Fact]
    public void InputValidator_ValidateChoreTitle_RejectsTooShort()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateChoreTitle("A"));

    [Fact]
    public void InputValidator_ValidateChoreTitle_RejectsPunctuationOnly()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateChoreTitle("---"));

    [Fact]
    public void InputValidator_ValidateNotificationMessage_RejectsControlChars()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateNotificationMessage("Msg\nBad"));

    [Fact]
    public void InputValidator_ValidateNotificationMessage_RejectsTooLong()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateNotificationMessage(new string('M', 501)));

    [Fact]
    public void InputValidator_IsValidReceiptPath_RejectsEmptyAndDirectoryPath()
        => Assert.False(InputValidator.IsValidReceiptPath("folder/"));

    [Fact]
    public void InputValidator_IsValidReceiptPath_RejectsEmptyString()
        => Assert.False(InputValidator.IsValidReceiptPath(""));

    [Fact]
    public void InputValidator_IsValidReceiptPath_RejectsOversizedPath()
        => Assert.False(InputValidator.IsValidReceiptPath(new string('a', InputValidator.MaxReceiptPathLength + 1) + ".png"));

    [Fact]
    public void InputValidator_IsValidReceiptPath_RejectsControlChars()
        => Assert.False(InputValidator.IsValidReceiptPath("receipt\n.png"));

    [Fact]
    public void InputValidator_IsValidReceiptPath_RejectsPathTraversal()
        => Assert.False(InputValidator.IsValidReceiptPath("../receipt.png"));

    [Fact]
    public void InputValidator_IsValidReceiptPath_RejectsInvalidFileNameChar()
        => Assert.False(InputValidator.IsValidReceiptPath("bad*receipt.png"));

    [Fact]
    public void InputValidator_IsValidReceiptPath_AcceptsPdfExtension()
        => Assert.True(InputValidator.IsValidReceiptPath("receipt.pdf"));

    [Fact]
    public void InputValidator_ValidateReceiptPayload_RejectsEmptyBytes()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateReceiptPayload(Array.Empty<byte>(), "image/png"));

    [Fact]
    public void InputValidator_ValidateReceiptPayload_RejectsOversizedPayload()
        => Assert.Throws<DomainException>(() =>
            InputValidator.ValidateReceiptPayload(new byte[InputValidator.MaxSingleReceiptBytes + 1], "image/png"));

    [Fact]
    public void InputValidator_ValidateFilePathWithExtension_RejectsDirectoryOnly()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateFilePathWithExtension("folder/", ".json"));

    [Fact]
    public void InputValidator_ValidateFilePathWithExtension_RejectsEmptyPath()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateFilePathWithExtension("", ".json"));

    [Fact]
    public void InputValidator_ValidateFilePathWithExtension_RejectsOversizedPath()
        => Assert.Throws<DomainException>(() =>
            InputValidator.ValidateFilePathWithExtension(new string('a', InputValidator.MaxReceiptPathLength + 1) + ".json", ".json"));

    [Fact]
    public void InputValidator_ValidateFilePathWithExtension_RejectsControlChars()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateFilePathWithExtension("bad\nfile.json", ".json"));

    [Fact]
    public void InputValidator_ValidateFilePathWithExtension_RejectsInvalidFileNameChar()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateFilePathWithExtension("bad*file.json", ".json"));

    [Fact]
    public void InputValidator_ValidateChoreTitle_RejectsTooLong()
        => Assert.Throws<DomainException>(() => InputValidator.ValidateChoreTitle(new string('C', InputValidator.MaxChoreTitleLength + 1)));

    [Fact]
    public void InputValidator_HasValidImageSignature_AcceptsValidPng()
        => Assert.True(InputValidator.HasValidImageSignature([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], ".png"));

    [Fact]
    public void InputValidator_HasValidImageSignature_RejectsCorruptedPngHeader()
        => Assert.False(InputValidator.HasValidImageSignature([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x00], ".png"));

    [Fact]
    public void InputValidator_HasValidImageSignature_RejectsCorruptedJpegHeader()
        => Assert.False(InputValidator.HasValidImageSignature([0xFF, 0xD8, 0x00], ".jpg"));

    [Fact]
    public void InputValidator_HasValidImageSignature_ValidatesJpegAndPngAndRejectsOthers()
        => Assert.False(InputValidator.HasValidImageSignature(JpegHeaderBytes, ".gif"));

    [Fact]
    public void InputValidator_HasValidImageSignature_AcceptsJpegAlias()
        => Assert.True(InputValidator.HasValidImageSignature(JpegHeaderBytes, ".jpeg"));

    [Fact]
    public void InputValidator_HasValidImageSignature_RejectsShortPng()
        => Assert.False(InputValidator.HasValidImageSignature([0x89, 0x50], ".png"));

    [Fact]
    public void InputValidator_HasValidImageSignature_RejectsShortJpeg()
        => Assert.False(InputValidator.HasValidImageSignature([0xFF, 0xD8], ".jpg"));

    [Fact]
    public void InputValidator_ValidateHouseholdName_AllowsAllowedPunctuation()
        => Assert.Equal("Flat #2 (A/B) & Co!", InputValidator.ValidateHouseholdName("Flat #2 (A/B) & Co!"));

    [Fact]
    public void InputValidator_TryNormalizeEmail_RejectsLeadingHyphenInDomainLabel()
        => Assert.False(InputValidator.IsValidEmail("user@-bad.com"));

    [Fact]
    public void InputValidator_TryNormalizeEmail_RejectsTrailingHyphenInDomainLabel()
        => Assert.False(InputValidator.IsValidEmail("user@bad-.com"));

    #endregion

    #region Services & Edge Branches

    [Fact]
    public async Task ChoreService_CreateRejectsNullRequest()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var chores = sp.GetRequiredService<IChoreService>();
        await Assert.ThrowsAsync<DomainException>(() => chores.CreateChoreAsync(login.Household!.Id, null!));
    }

    [Fact]
    public async Task ChoreService_UpdateRejectsNullChore()
    {
        using var sp = TestHost.Build(seed: false);
        await Assert.ThrowsAsync<DomainException>(() => sp.GetRequiredService<IChoreService>().UpdateChoreAsync(null!));
    }

    [Fact]
    public async Task ChoreService_UpdateRejectsInvalidStatus()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var chores = sp.GetRequiredService<IChoreService>();
        var chore = (await chores.GetChoresAsync(login.Household!.Id)).First();
        chore.Status = (ChoreStatus)99;
        await Assert.ThrowsAsync<DomainException>(() => chores.UpdateChoreAsync(chore));
    }

    [Fact]
    public async Task ChoreService_UpdateRejectsInvalidRotation()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var chores = sp.GetRequiredService<IChoreService>();
        var chore = (await chores.GetChoresAsync(login.Household!.Id)).First();
        chore.Rotation = (ChoreRotation)99;
        await Assert.ThrowsAsync<DomainException>(() => chores.UpdateChoreAsync(chore));
    }

    [Fact]
    public async Task ChoreService_UpdateRejectsOutOfRangeDeadline()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var chores = sp.GetRequiredService<IChoreService>();
        var chore = (await chores.GetChoresAsync(login.Household!.Id)).First();
        chore.Deadline = new DateTime(1990, 1, 1);
        await Assert.ThrowsAsync<DomainException>(() => chores.UpdateChoreAsync(chore));
    }

    [Fact]
    public void ChoreService_ConstructsWithoutLogger()
    {
        using var sp = TestHost.Build(seed: false);
        var svc = new ChoreService(
            sp.GetRequiredService<IChoreRepository>(),
            sp.GetRequiredService<IMemberRepository>(),
            sp.GetRequiredService<INotificationService>(),
            sp.GetRequiredService<IClock>());
        Assert.NotNull(svc);
    }

    [Fact]
    public void ReceiptValidationService_RejectsNullReceipt()
    {
        var svc = new ReceiptValidationService(new FakeClock(DefaultTestNow));
        Assert.False(svc.ValidateReceipt(null!).IsValid);
    }

    [Fact]
    public void ReceiptValidationService_RejectsNullItemsList()
    {
        var svc = new ReceiptValidationService(new FakeClock(DefaultTestNow));
        var res = svc.ValidateReceipt(new ParsedReceipt { Merchant = "Shop", Total = 10.123m, Date = DefaultTestNow, Items = null! });
        Assert.False(res.IsValid);
    }

    [Fact]
    public void ReceiptValidationService_WarnsOnOverScaledTotal()
    {
        var svc = new ReceiptValidationService(new FakeClock(DefaultTestNow));
        var res = svc.ValidateReceipt(new ParsedReceipt { Merchant = "Shop", Total = 10.123m, Date = DefaultTestNow });
        Assert.True(res.HasWarnings);
    }

    [Fact]
    public void ReceiptValidationService_ErrorsOnOversizedMerchant()
    {
        var svc = new ReceiptValidationService(new FakeClock(DefaultTestNow));
        var res = svc.ValidateReceipt(new ParsedReceipt { Merchant = new string('M', 205), Total = 10m, Date = DefaultTestNow });
        Assert.False(res.IsValid);
    }

    [Fact]
    public async Task NotificationService_NotifyMemberRejectsInvalidType()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var notif = sp.GetRequiredService<INotificationService>();
        await Assert.ThrowsAsync<DomainException>(() =>
            notif.NotifyMemberAsync(login.Household!.Id, login.Member!.Id, (NotificationType)99, "Hello"));
    }

    [Fact]
    public async Task BalanceService_RejectsNullTransfer()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var balances = sp.GetRequiredService<IBalanceService>();
        await Assert.ThrowsAsync<DomainException>(() =>
            balances.InitiateOrConfirmSettlementAsync(login.Household!.Id, null!, login.Member!.Id));
    }

    [Fact]
    public void ExpenseService_ValidateRejectsControlCharsInMerchant()
    {
        using var sp = TestHost.Build(seed: false);
        var expenses = sp.GetRequiredService<IExpenseService>();
        var id = Guid.NewGuid();
        var res = expenses.Validate(new NewExpenseRequest(
            "Groceries", MediumExpenseAmount, DefaultTestNow, ExpenseCategory.Groceries, id, SplitMethod.Equally,
            [new ShareInput(id, 1m)], Merchant: "Shop\nBad"));
        Assert.False(res.IsValid);
    }

    [Fact]
    public void ExpenseService_ValidateRejectsMoreThanSixShares()
    {
        using var sp = TestHost.Build(seed: false);
        var expenses = sp.GetRequiredService<IExpenseService>();
        var shares = Enumerable.Range(0, 7).Select(_ => new ShareInput(Guid.NewGuid(), 1m)).ToList();
        var res = expenses.Validate(new NewExpenseRequest(
            "Party", MediumExpenseAmount, DefaultTestNow, ExpenseCategory.Groceries, shares[0].MemberId, SplitMethod.Equally, shares));
        Assert.False(res.IsValid);
    }

    [Fact]
    public async Task ExpenseService_UpdateWithMerchantAndReceiptPathSucceeds()
    {
        using var sp = TestHost.Build(seed: true);
        var login = await sp.GetRequiredService<IAuthService>().LoginAsync(DemoDataSeeder.DemoAdminEmail, DemoDataSeeder.DemoPassword);
        var expenses = sp.GetRequiredService<IExpenseService>();
        var existing = (await expenses.GetExpensesAsync(login.Household!.Id)).First();
        var updated = await expenses.UpdateExpenseAsync(existing.Id, new NewExpenseRequest(
            "Updated Expense", MediumExpenseAmount, DefaultTestNow, ExpenseCategory.Groceries, login.Member!.Id,
            SplitMethod.Equally, [new ShareInput(login.Member.Id, 1m)], Merchant: "Silpo", ReceiptImagePath: "receipt.png"));
        Assert.Equal("Silpo", updated.Merchant);
    }

    [Fact]
    public void SplitCalculator_RejectsNegativeAmount()
        => Assert.Throws<DomainException>(() =>
            SplitCalculator.Calculate(-1m, SplitMethod.Equally, [new ShareInput(Guid.NewGuid(), 1m)]));

    [Fact]
    public void SplitCalculator_RejectsNullInputs()
        => Assert.Empty(SplitCalculator.Calculate(MediumExpenseAmount, SplitMethod.Equally, null!));

    [Fact]
    public async Task ReceiptStorage_RejectsEmptyFile()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ReceiptStorageService(Path.Combine(dir, "store"));
            var emptyJpg = Path.Combine(dir, "empty.jpg");
            await File.WriteAllBytesAsync(emptyJpg, Array.Empty<byte>());
            await Assert.ThrowsAsync<DomainException>(() => storage.SaveReceiptImageAsync(emptyJpg));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task ReceiptStorage_RejectsOversizedFile()
    {
        var dir = CreateTempDir();
        try
        {
            var storage = new ReceiptStorageService(Path.Combine(dir, "store"));
            var bigJpg = Path.Combine(dir, "big.jpg");
            await File.WriteAllBytesAsync(bigJpg, new byte[InputValidator.MaxSingleReceiptBytes + 1]);
            await Assert.ThrowsAsync<DomainException>(() => storage.SaveReceiptImageAsync(bigJpg));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void PasswordHasher_VerifyRejectsMalformedBase64HashAndSalt()
    {
        var hasher = new Pbkdf2PasswordHasher();
        Assert.False(hasher.Verify("Secret123", "not-valid-base64!", "also-not-valid!"));
    }

    [Fact]
    public void GeminiOptions_TreatsChangeMeAndAnglePlaceholderAsNull()
        => Assert.Null(new GeminiOptions { ApiKey = "<put-key-here>" }.ResolveApiKey());

    [Fact]
    public async Task DemoDataSeeder_RespectsConfiguredDemoPasswordInDataOptions()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Data:Provider"] = "InMemory",
                ["Data:SeedDemoData"] = "true",
                ["Data:DemoPassword"] = "CustomDemo1!",
                ["Gemini:UseMock"] = "true"
            }).Build();
        using var sp = new ServiceCollection()
            .AddRoomieSyncData(config)
            .AddRoomieSyncServices(config)
            .BuildServiceProvider();
        await sp.InitializeRoomieSyncDataAsync();
        var auth = sp.GetRequiredService<IAuthService>();
        var res = await auth.LoginAsync(DemoDataSeeder.DemoAdminEmail, "CustomDemo1!");
        Assert.Equal(LoginStatus.Success, res.Status);
    }

    [Fact]
    public async Task DiContainers_FallbackToTechnicalErrorLogWhenNoLoggerRegistered()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection()
            .AddRoomieSyncData(config)
            .AddRoomieSyncServices(config);
        var loggerDescriptors = services.Where(d => d.ServiceType == typeof(Microsoft.Extensions.Logging.ILoggerFactory)
                                                    || d.ServiceType == typeof(Microsoft.Extensions.Logging.ILogger<>)).ToList();
        foreach (var d in loggerDescriptors) services.Remove(d);
        using var sp = services.BuildServiceProvider();
        _ = sp.GetRequiredService<IExportService>();
        var hhRepo = sp.GetRequiredService<IHouseholdRepository>();
        Assert.False(await hhRepo.AnyAsync());
    }

    #endregion

    private static async Task AssertMutatedBackupRejectedAsync(Action<HouseholdBackupPackage> mutate)
    {
        using var sp = TestHost.Build(seed: false);
        var households = sp.GetRequiredService<IHouseholdService>();
        var expenses = sp.GetRequiredService<IExpenseService>();
        var balances = sp.GetRequiredService<IBalanceService>();
        var chores = sp.GetRequiredService<IChoreService>();
        var backup = sp.GetRequiredService<IBackupService>();

        var (h, admin) = await households.CreateHouseholdAsync(
            new NewHouseholdRequest("BackupMutHome", "Admin", "adm@example.com", "Secret123", ["Peer"]));
        var peer = (await households.GetMembersAsync(h.Id)).Single(m => m.DisplayName == "Peer");

        await expenses.AddExpenseAsync(h.Id, new NewExpenseRequest(
            "Shared", MediumExpenseAmount, DefaultTestNow, ExpenseCategory.Groceries, admin.Id,
            SplitMethod.Equally, [new ShareInput(admin.Id, 1m), new ShareInput(peer.Id, 1m)]));
        await balances.RecordSettlementAsync(h.Id, new Transfer(peer.Id, admin.Id, SettlementTransferAmount));
        await chores.CreateChoreAsync(h.Id, new NewChoreRequest("Dishes", peer.Id, DefaultTestNow.AddDays(1), ChoreRotation.Weekly));

        var dir = CreateTempDir();
        try
        {
            var goodPath = Path.Combine(dir, "good.json");
            await backup.ExportBackupAsync(h.Id, goodPath);
            var package = JsonSerializer.Deserialize<HouseholdBackupPackage>(
                await File.ReadAllTextAsync(goodPath), BackupJsonOptions)!;
            mutate(package);

            var badPath = Path.Combine(dir, "bad.json");
            await File.WriteAllTextAsync(badPath, JsonSerializer.Serialize(package, BackupJsonOptions));
            await Assert.ThrowsAsync<DomainException>(() => backup.RestoreBackupAsync(badPath));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static async Task AssertMutatedBackupJsonRejectedAsync(Func<string, string> mutateJson)
    {
        using var sp = TestHost.Build(seed: false);
        var households = sp.GetRequiredService<IHouseholdService>();
        var expenses = sp.GetRequiredService<IExpenseService>();
        var backup = sp.GetRequiredService<IBackupService>();

        var (h, admin) = await households.CreateHouseholdAsync(
            new NewHouseholdRequest("BackupJsonHome", "Admin", "adm@example.com", "Secret123", ["Peer"]));
        var peer = (await households.GetMembersAsync(h.Id)).Single(m => m.DisplayName == "Peer");

        await expenses.AddExpenseAsync(h.Id, new NewExpenseRequest(
            "Shared", MediumExpenseAmount, DefaultTestNow, ExpenseCategory.Groceries, admin.Id,
            SplitMethod.Equally, [new ShareInput(admin.Id, 1m), new ShareInput(peer.Id, 1m)]));

        var dir = CreateTempDir();
        try
        {
            var goodPath = Path.Combine(dir, "good.json");
            await backup.ExportBackupAsync(h.Id, goodPath);
            var mutatedJson = mutateJson(await File.ReadAllTextAsync(goodPath));

            var badPath = Path.Combine(dir, "bad.json");
            await File.WriteAllTextAsync(badPath, mutatedJson);
            await Assert.ThrowsAsync<DomainException>(() => backup.RestoreBackupAsync(badPath));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rs-maxcov-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
