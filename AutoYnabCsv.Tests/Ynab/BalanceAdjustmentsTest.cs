using AutoYnabCsv.Ynab.Apply;
using AutoYnabCsv.Ynab.Contracts;

namespace Tests.Ynab;

[TestClass]
public class BalanceAdjustmentsTest
{
    private static readonly DateOnly Day = new(2026, 10, 25);

    [TestMethod]
    public async Task APreviewResolvesTheAccountAndChangesNothing()
    {
        var gateway = new FakeGateway().WithAccount(Sample.Giro);

        var outcome = await BalanceAdjustments.CreateAsync(
            "plan-1",
            "Girokonto · 0001",
            Day,
            new Money(71.20m),
            "explained residual",
            gateway,
            Journal(),
            apply: false
        );

        Assert.AreEqual(Sample.Giro.Id, outcome.Account.Id);
        Assert.AreEqual("Balance adjustment", outcome.Create.PayeeName);
        Assert.IsNull(outcome.Result);
        Assert.AreEqual(0, gateway.Transactions.Count);
    }

    [TestMethod]
    public async Task AnAppliedAdjustmentCreatesTheRowAndJournalsIt()
    {
        var journal = Journal();
        var gateway = new FakeGateway().WithAccount(Sample.Giro);

        var outcome = await BalanceAdjustments.CreateAsync(
            "plan-1",
            Sample.Giro.Id,
            Day,
            new Money(-71.20m),
            "explained residual",
            gateway,
            journal,
            apply: true
        );

        Assert.IsTrue(outcome.Applied);
        var created = gateway.Transactions.Single();
        Assert.AreEqual("Balance adjustment", created.PayeeName);
        Assert.AreEqual(-71.20m, created.Amount.Amount);
        Assert.AreEqual("explained residual", created.Memo);
        StringAssert.Contains(File.ReadAllText(journal), JournalEntry.CreatedKind);
    }

    [TestMethod]
    public async Task TheSameAdjustmentTwiceFindsItselfAlreadyThere()
    {
        var gateway = new FakeGateway().WithAccount(Sample.Giro);

        await BalanceAdjustments.CreateAsync(
            "plan-1",
            Sample.Giro.Id,
            Day,
            new Money(71.20m),
            "explained residual",
            gateway,
            Journal(),
            apply: true
        );
        var second = await BalanceAdjustments.CreateAsync(
            "plan-1",
            Sample.Giro.Id,
            Day,
            new Money(71.20m),
            "explained residual",
            gateway,
            Journal(),
            apply: true
        );

        Assert.IsTrue(second.AlreadyThere);
        Assert.AreEqual(1, gateway.Transactions.Count);
    }

    [TestMethod]
    public async Task AnAccountNameWithTwoMatchesIsRefused()
    {
        var gateway = new FakeGateway()
            .WithAccount(Sample.Giro)
            .WithAccount(Sample.Giro with { Id = "acc-second" });

        var failure = await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            BalanceAdjustments.CreateAsync(
                "plan-1",
                "Girokonto · 0001",
                Day,
                new Money(1m),
                "memo",
                gateway,
                Journal(),
                apply: false
            )
        );

        StringAssert.Contains(failure.Message, "ambiguous");
    }

    [TestMethod]
    public async Task AZeroAdjustmentAndAFutureOneAreRefused()
    {
        var gateway = new FakeGateway().WithAccount(Sample.Giro);

        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            BalanceAdjustments.CreateAsync(
                "plan-1",
                Sample.Giro.Id,
                Day,
                Money.Zero,
                "memo",
                gateway,
                Journal(),
                apply: false
            )
        );
        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            BalanceAdjustments.CreateAsync(
                "plan-1",
                Sample.Giro.Id,
                DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1),
                new Money(1m),
                "memo",
                gateway,
                Journal(),
                apply: false
            )
        );
    }

    private static string Journal() =>
        Path.Combine(Path.GetTempPath(), $"adjustment-{Guid.NewGuid():N}.jsonl");
}
