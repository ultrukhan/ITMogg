using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using RoomieSync.Core.Abstractions.Repositories;
using RoomieSync.Core.Abstractions.Services;
using RoomieSync.Core.Models;
using RoomieSync.Services.Balances;

namespace RoomieSync.Tests;

public sealed class BalanceLoggingCoverageTests
{
    [Fact]
    public async Task SlowDebtSimplificationIsLoggedAsWarning()
    {
        using var provider = TestHost.Build(seed: false);
        var sink = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(sink));
        var service = new BalanceService(
            provider.GetRequiredService<IExpenseRepository>(),
            provider.GetRequiredService<ISettlementRepository>(),
            provider.GetRequiredService<IMemberRepository>(),
            new SlowDebtSimplifier(),
            provider.GetRequiredService<INotificationService>(),
            provider.GetRequiredService<IClock>(),
            factory.CreateLogger<BalanceService>());

        await service.GetSettlementPlanAsync(Guid.NewGuid());

        Assert.Contains(sink.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("took"));
    }

    private sealed class SlowDebtSimplifier : IDebtSimplifier
    {
        public IReadOnlyList<Transfer> Simplify(IEnumerable<MemberBalance> balances)
        {
            Thread.Sleep(TimeSpan.FromMilliseconds(510));
            return [];
        }
    }
}
