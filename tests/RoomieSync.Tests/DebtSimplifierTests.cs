using RoomieSync.Core.Models;
using RoomieSync.Services.Balances;
using static RoomieSync.Tests.TestData;

namespace RoomieSync.Tests;

public class DebtSimplifierTests
{
    [Fact]
    public void Empty_input_gives_no_transfers()
    {
        var sut = new DebtSimplifier();
        Assert.Empty(sut.Simplify(Array.Empty<MemberBalance>()));
    }

    [Fact]
    public void All_zero_balances_give_no_transfers()
    {
        var sut = new DebtSimplifier();
        var balances = new[]
        {
            new MemberBalance(Guid.NewGuid(), 0m),
            new MemberBalance(Guid.NewGuid(), 0m)
        };
        Assert.Empty(sut.Simplify(balances));
    }

    [Fact]
    public void Two_people_one_transfer()
    {
        var sut = new DebtSimplifier();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var transfers = sut.Simplify([new MemberBalance(a, DirectDebtAmount), new MemberBalance(b, -DirectDebtAmount)]);
        Assert.Equal([new Transfer(b, a, DirectDebtAmount)], transfers);
    }

    [Fact]
    public void Chain_debt_is_collapsed()
    {
        var sut = new DebtSimplifier();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var balances = new[]
        {
            new MemberBalance(a, -ChainDebtAmount),
            new MemberBalance(b, 0m),
            new MemberBalance(c, ChainDebtAmount)
        };
        var transfers = sut.Simplify(balances);
        Assert.Equal([new Transfer(a, c, ChainDebtAmount)], transfers);
    }

    [Fact]
    public void Six_members_need_at_most_five_transfers()
    {
        var sut = new DebtSimplifier();
        var transfers = sut.Simplify(CreateSixMemberBalances());
        Assert.True(transfers.Count <= MaxTransfersForSixMembers);
    }

    [Fact]
    public void Six_members_balances_are_fully_settled()
    {
        var sut = new DebtSimplifier();
        var balances = CreateSixMemberBalances();
        var transfers = sut.Simplify(balances);
        Assert.True(TransfersSettleAllBalances(balances, transfers));
    }

    [Fact]
    public void Cents_need_exactly_two_transfers()
    {
        var sut = new DebtSimplifier();
        var transfers = sut.Simplify(CreateCentBalances());
        Assert.Equal(ExpectedCentTransfersCount, transfers.Count);
    }

    [Fact]
    public void Cents_are_not_lost_to_rounding()
    {
        var sut = new DebtSimplifier();
        var balances = CreateCentBalances();
        var transfers = sut.Simplify(balances);
        Assert.True(TransfersSettleAllBalances(balances, transfers));
    }

    [Fact]
    public void Runs_well_under_500ms_for_large_input()
    {
        var sut = new DebtSimplifier();
        var list = CreateLargeBalances();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        sut.Simplify(list);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < MaxBalanceCalcMs);
    }

    [Fact]
    public void Large_input_is_fully_settled()
    {
        var sut = new DebtSimplifier();
        var list = CreateLargeBalances();
        var transfers = sut.Simplify(list);
        Assert.True(TransfersSettleAllBalances(list, transfers));
    }

    private static MemberBalance[] CreateCentBalances() =>
    [
        new(Guid.NewGuid(), OneCentBalance),
        new(Guid.NewGuid(), TwoCentsBalance),
        new(Guid.NewGuid(), NegThreeCentsBalance)
    ];

    private static List<MemberBalance> CreateLargeBalances()
    {
        var rnd = new Random(RandomSeed);
        var list = Enumerable.Range(0, LargeSimplifyMemberCount)
            .Select(_ => new MemberBalance(Guid.NewGuid(), rnd.Next(RandomMinCents, RandomMaxCents) / CentsDivisor))
            .ToList();
        list.Add(new MemberBalance(Guid.NewGuid(), -list.Sum(b => b.Balance)));
        return list;
    }
}
