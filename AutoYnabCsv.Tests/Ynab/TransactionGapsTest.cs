using AutoYnabCsv.Ynab.Contracts;
using AutoYnabCsv.Ynab.Report;

namespace Tests.Ynab;

[TestClass]
public class TransactionGapsTest
{
    private static readonly YnabAccount Giro = Sample.Giro;
    private static readonly YnabAccount Savings = new(
        "acc-savings",
        "Savings",
        "savings",
        OnBudget: true,
        Closed: false,
        Money.Zero,
        Money.Zero,
        Money.Zero
    );

    [TestMethod]
    public void ItFindsQuietStretchesAndTheOpenTail()
    {
        var snapshot = Snapshot(
            Tx("t1", Giro, "2026-10-01"),
            Tx("t2", Giro, "2026-10-02"),
            Tx("t3", Giro, "2026-10-10")
        );

        var gaps = TransactionGaps.Of(snapshot, thresholdDays: 5);

        Assert.AreEqual(2, gaps.Count);
        Assert.AreEqual("2026-10-11", gaps[0].From.ToString("yyyy-MM-dd"));
        Assert.AreEqual("2026-10-20", gaps[0].To.ToString("yyyy-MM-dd"));
        Assert.AreEqual(10, gaps[0].Days);
        Assert.IsTrue(gaps[0].Ongoing);
        Assert.AreEqual("2026-10-03", gaps[1].From.ToString("yyyy-MM-dd"));
        Assert.AreEqual(7, gaps[1].Days);
        Assert.IsFalse(gaps[1].Ongoing);
    }

    [TestMethod]
    public void AThresholdTheTailDoesNotReachFindsNothing()
    {
        var snapshot = Snapshot(Tx("t1", Giro, "2026-10-12"), Tx("t2", Giro, "2026-10-18"));

        var answer = TransactionGaps.Markdown(snapshot, thresholdDays: 12);

        StringAssert.Contains(answer, "No stretch of 12 or more days without a transaction.");
    }

    [TestMethod]
    public void AnAccountWithoutTransactionsIsNamedSeparately()
    {
        var snapshot = Snapshot(Tx("t1", Giro, "2026-10-01"));

        var answer = TransactionGaps.Markdown(snapshot);

        StringAssert.Contains(answer, "No transactions at all in the snapshot: Savings.");
    }

    [TestMethod]
    public void AnAccountFilterSelectsOnlyThatAccount()
    {
        var snapshot = Snapshot(
            Tx("t1", Giro, "2026-10-01"),
            Tx("t2", Savings, "2026-09-01")
        );

        var gaps = TransactionGaps.Of(snapshot, account: "Savings");

        Assert.AreEqual(1, gaps.Count);
        Assert.AreEqual("Savings", gaps[0].AccountName);
        Assert.IsTrue(gaps[0].Ongoing);
    }

    [TestMethod]
    public void TheGapListStopsAtTheAskedSizeAndCountsTheRest()
    {
        var snapshot = Snapshot(
            Tx("t1", Giro, "2026-10-01"),
            Tx("t2", Giro, "2026-10-08"),
            Tx("t3", Giro, "2026-10-15"),
            Tx("t4", Giro, "2026-10-20")
        );

        var answer = TransactionGaps.Markdown(snapshot, thresholdDays: 5, largest: 1);

        StringAssert.Contains(answer, "## Gaps — longest first");
        StringAssert.Contains(answer, "… and 1 more gap(s).");
    }

    private static YnabTransaction Tx(string id, YnabAccount account, string day) =>
        new(
            id,
            DateOnly.Parse(day),
            new Money(-1m),
            account.Id,
            account.Name,
            PayeeId: null,
            PayeeName: "Shop",
            CategoryId: null,
            CategoryName: null,
            Memo: null,
            Cleared: true,
            Approved: true,
            TransferAccountId: null,
            ImportId: null
        );

    private static YnabSnapshot Snapshot(params YnabTransaction[] transactions) =>
        new(
            "plan-1",
            "Household",
            "EUR",
            new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero),
            [Giro, Savings],
            [Sample.Groceries],
            [],
            transactions
        );
}
