using AutoYnabCsv.Ynab.Report;

namespace Tests.Ynab;

[TestClass]
public class CategorizationSummaryTest
{
    [TestMethod]
    public void ItSaysHowMuchSpendingStillNeedsACategoryAndWhatHistoryKnows()
    {
        var snapshot = Sample.Snapshot(
            Sample.T("history-a", "2026-07-01", -10m, "EDEKA", Sample.Groceries),
            Sample.T("history-b", "2026-08-01", -11m, "EDEKA", Sample.Groceries),
            Sample.T("history-c", "2026-09-01", -12m, "EDEKA", Sample.Groceries),
            Sample.T("confident", "2026-10-01", -25m, "EDEKA"),
            Sample.T("guess-a", "2026-07-02", -10m, "Payee Two", Sample.Groceries),
            Sample.T("guess-b", "2026-09-02", -10m, "Payee Two", Sample.Dining),
            Sample.T("unsure", "2026-10-02", -10m, "Payee Two"),
            Sample.T("none", "2026-10-03", -50m, "Mystery Shop"),
            Sample.T("income", "2026-10-04", 100m, "Employer", transferAccountId: null),
            Sample.T("transfer", "2026-10-05", -200m, "Transfer : Savings", transferAccountId: "acc-savings")
        );

        var answer = CategorizationSummary.Markdown(snapshot);

        StringAssert.Contains(answer, "# Categorization — Household");
        StringAssert.Contains(answer, "3 spending transaction(s) still need a category: 85.00 total");
        StringAssert.Contains(answer, "1 can be filed confidently");
        StringAssert.Contains(answer, "1 have a best guess but need a decision");
        StringAssert.Contains(answer, "1 have no history to guess from");
        StringAssert.Contains(answer, "1 inflow(s) and 1 transfer(s) have no category");
        StringAssert.Contains(answer, "## Confident from history — 1");
        StringAssert.Contains(answer, "| EDEKA |");
        StringAssert.Contains(answer, "## Needs a decision — 2");
        StringAssert.Contains(answer, "Mystery Shop");
        StringAssert.Contains(answer, "no history");
    }

    [TestMethod]
    public void TheDecisionTableStopsAtTheAskedSizeAndCountsTheRest()
    {
        var snapshot = Sample.Snapshot(
            Sample.T("a", "2026-10-01", -50m, "Shop A"),
            Sample.T("b", "2026-10-02", -40m, "Shop B"),
            Sample.T("c", "2026-10-03", -30m, "Shop C")
        );

        var answer = CategorizationSummary.Markdown(snapshot, largest: 2);

        StringAssert.Contains(answer, "## Needs a decision — 3");
        StringAssert.Contains(answer, "Shop A");
        StringAssert.Contains(answer, "Shop B");
        Assert.IsFalse(answer.Contains("Shop C", StringComparison.Ordinal));
        StringAssert.Contains(answer, "… and 1 more");
    }

    [TestMethod]
    public void ACategorisedPlanSaysNothingIsLeft()
    {
        var snapshot = Sample.Snapshot(Sample.T("t1", "2026-10-01", -25m, "EDEKA", Sample.Groceries));

        var answer = CategorizationSummary.Markdown(snapshot);

        StringAssert.Contains(answer, "0 spending transaction(s) still need a category");
        StringAssert.Contains(answer, "Nothing: every spending transaction has a category.");
    }

    [TestMethod]
    public void ATransactionWhoseCategoryNameIsUncategorizedCountsToo()
    {
        var transaction = Sample.T("t1", "2026-10-01", -25m, "Shop") with
        {
            CategoryId = "cat-uncategorized",
            CategoryName = "Uncategorized",
        };
        var snapshot = Sample.Snapshot(transaction);

        var answer = CategorizationSummary.Markdown(snapshot);

        StringAssert.Contains(answer, "1 spending transaction(s) still need a category");
    }
}
