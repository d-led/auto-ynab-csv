using AutoYnabCsv.Statements;
using AutoYnabCsv.Ynab.Contracts;
using AutoYnabCsv.Ynab.Reconcile;
using AutoYnabCsv.Ynab.Report;

namespace Tests.Ynab;

[TestClass]
public class CatchUpSummaryTest
{
    [TestMethod]
    public void ItSaysHowCaughtUpThePlanIsAndWhatStillDiffers()
    {
        var adjustment = Sample.T(
            "adj",
            "2026-10-25",
            -50m,
            "Balance adjustment",
            memo: "matches statement 2026-10-25",
            approved: false,
            cleared: false
        );
        var normal = Sample.T("t1", "2026-10-20", -25m, "EDEKA", Sample.Groceries);
        var snapshot = Sample.Snapshot(adjustment, normal);
        var missing = new BankRow(new DateOnly(2026, 10, 20), new Money(10m), "Bank", "Missing", "export.csv", 2);
        var account = Account(
            exportBalance: 100m,
            planBalance: 90m,
            matches:
            [
                new Match(
                    new BankRow(new DateOnly(2026, 10, 19), new Money(-25m), "Shop", "", "export.csv", 1),
                    Sample.T("t2", "2026-10-19", -25m, "Shop", Sample.Groceries)
                ),
                new Match(
                    new BankRow(new DateOnly(2026, 10, 21), new Money(-25m), "Shop", "", "export.csv", 3),
                    Sample.T("t3", "2026-10-21", -25m, "Shop", Sample.Groceries)
                ),
            ],
            missing: [missing],
            gap: new GapReport([], new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 18), new Money(-10m))
        );
        var reconciliation = new Reconciliation(snapshot, [account], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "# Catch-up — Household");
        StringAssert.Contains(answer, "Status: **one repair away");
        StringAssert.Contains(answer, "2 of 3 bank row(s) matched (66.7%)");
        StringAssert.Contains(answer, "Balances: 1 account(s) differ; after the repair plan 0 would still differ.");
        StringAssert.Contains(answer, "Missing from the plan: 1 row(s), net +10.00");
        StringAssert.Contains(answer, "## What to do");
        StringAssert.Contains(answer, "**Girokonto · 0001** — add 1 missing row(s) (net +10.00)");
        StringAssert.Contains(answer, "after those rows the export total 100.00 matches");
        StringAssert.Contains(answer, "they disagree from 2026-10-15 to 2026-10-18 (4 day(s)), by up to -10.00");
        StringAssert.Contains(answer, "1 transaction(s) are unapproved; 1 are not cleared.");
        StringAssert.Contains(answer, "Adjustment balances already in the plan");
        StringAssert.Contains(answer, "1 entr(y/ies) across 1 account(s), net -50.00");
        StringAssert.Contains(answer, "Balance adjustment");
    }

    [TestMethod]
    public void ACaughtUpPlanSaysSoAndFindsNoMissingRows()
    {
        var reconciliation = new Reconciliation(Sample.Snapshot(), [Account(0m, 0m)], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "Status: **caught up — the ledgers agree**");
        StringAssert.Contains(answer, "Nothing: every row the export shows is in the plan.");
        StringAssert.Contains(answer, "None: no balance-adjustment rows in the snapshot.");
        StringAssert.Contains(answer, "Nothing to do: every paired account agrees with its export total, its rows and its last activity.");
        StringAssert.Contains(answer, "Already caught up: **Girokonto · 0001**.");
    }

    [TestMethod]
    public void TheActionNamesTheResidualAdjustmentAndTheExportTotalDate()
    {
        var missing = new BankRow(new DateOnly(2026, 10, 20), new Money(-10m), "Bank", "Missing", "export.csv", 2);
        var account = Account(exportBalance: 100m, planBalance: 90m, missing: [missing]);
        var reconciliation = new Reconciliation(Sample.Snapshot(), [account], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "| export total | total date |");
        StringAssert.Contains(answer, "| 100.00 | 2026-10-25 |");
        StringAssert.Contains(answer, "create/consolidate a balance adjustment of +20.00 to match the export total 100.00 as of 2026-10-25");
    }

    [TestMethod]
    public void LastBankAndPlanActivityDatesAreShownAndStalenessIsCalledOut()
    {
        var snapshot = Sample.Snapshot(Sample.T("t1", "2026-10-01", -25m, "EDEKA", Sample.Groceries));
        var statement = new BankStatement(
            "export.csv",
            "Girokonto · 0001",
            new ExportStatement("Girokonto", "DE00000000000000000001", null, null, new DateOnly(2026, 10, 25), 100m),
            [new BankRow(new DateOnly(2026, 10, 24), new Money(-25m), "EDEKA", "", "export.csv", 1)]
        );
        var account = new AccountReconciliation(
            Account: Sample.Giro,
            Statement: statement,
            Cutoff: new DateOnly(2026, 10, 25),
            ExportBalance: 100m,
            PlanBalanceAtCutoff: 100m,
            Matches: [new Match(statement.Rows[0], snapshot.Transactions[0])],
            MissingInPlan: [],
            OnlyInPlan: [],
            Duplicates: [],
            Adjustments: [],
            ZeroAmountRows: [],
            TransferTargets: new Dictionary<int, string>(),
            Gap: null
        );
        var reconciliation = new Reconciliation(snapshot, [account], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "latest bank row 2026-10-24, latest plan transaction 2026-10-01");
        StringAssert.Contains(answer, "| 2026-10-24 | 2026-10-01 |");
        StringAssert.Contains(answer, "last plan transaction 2026-10-01 is 23 day(s) behind the export's last row 2026-10-24");
    }

    [TestMethod]
    public void ActionsNameDuplicatesExtrasAndHistoricalAdjustments()
    {
        var extra = Sample.T("extra", "2026-10-21", -3m, "Other Shop");
        var adjustment = Sample.T("adj", "2026-10-25", 50m, "Balance adjustment");
        var duplicate = new DuplicateOf(
            Sample.T("kept", "2026-10-20", -5m, "Shop"),
            Sample.T("copy", "2026-10-20", -5m, "Shop"),
            0,
            1.0
        );
        var account = new AccountReconciliation(
            Account: Sample.Giro,
            Statement: new BankStatement(
                "export.csv",
                "Girokonto · 0001",
                new ExportStatement("Girokonto", "DE00000000000000000001", null, null, new DateOnly(2026, 10, 25), 100m),
                []
            ),
            Cutoff: new DateOnly(2026, 10, 25),
            ExportBalance: 100m,
            PlanBalanceAtCutoff: 100m,
            Matches: [],
            MissingInPlan: [],
            OnlyInPlan: [extra, adjustment],
            Duplicates: [duplicate],
            Adjustments: [],
            ZeroAmountRows: [],
            TransferTargets: new Dictionary<int, string>(),
            Gap: null
        );
        var reconciliation = new Reconciliation(Sample.Snapshot(), [account], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "remove 1 duplicate row(s) (net -5.00)");
        StringAssert.Contains(answer, "review 1 extra row(s) only in the plan (net -3.00)");
        StringAssert.Contains(answer, "review 1 historical adjustment row(s) (net +50.00): keep or consolidate");
    }

    [TestMethod]
    public void AnUnknownExportTotalAsksForExpectedBalance()
    {
        var account = new AccountReconciliation(
            Account: Sample.Giro,
            Statement: new BankStatement("export.csv", "Girokonto · 0001", ExportStatement.Unknown, []),
            Cutoff: new DateOnly(2026, 10, 25),
            ExportBalance: null,
            PlanBalanceAtCutoff: 100m,
            Matches: [],
            MissingInPlan: [],
            OnlyInPlan: [],
            Duplicates: [],
            Adjustments: [],
            ZeroAmountRows: [],
            TransferTargets: new Dictionary<int, string>(),
            Gap: null,
            BalanceFromExport: false
        );
        var reconciliation = new Reconciliation(Sample.Snapshot(), [account], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "the export prints no total and no expected balance is set: pass `--expect-balance` to judge it");
    }

    [TestMethod]
    public void UnresolvedExportsAreNamedBeforeTheVerdict()
    {
        var statement = new BankStatement(
            "export.csv",
            "Unknown Account",
            new ExportStatement("Unknown", "DE00000000000000000009", null, null, new DateOnly(2026, 10, 25), 0m),
            []
        );
        var reconciliation = new Reconciliation(Sample.Snapshot(), [], [statement], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation);

        StringAssert.Contains(answer, "Status: **needs attention — unresolved exports**");
        StringAssert.Contains(answer, "`Unknown Account`");
        StringAssert.Contains(answer, "--account \"Unknown Account=<id>\"");
    }

    [TestMethod]
    public void MissingRowsAreGroupedByMonthAndTheListIsLimited()
    {
        var account = Account(
            0m,
            0m,
            missing:
            [
                new BankRow(new DateOnly(2026, 8, 1), new Money(-10m), "A", "", "export.csv", 1),
                new BankRow(new DateOnly(2026, 9, 1), new Money(-20m), "B", "", "export.csv", 2),
                new BankRow(new DateOnly(2026, 10, 1), new Money(30m), "C", "", "export.csv", 3),
            ]
        );
        var reconciliation = new Reconciliation(Sample.Snapshot(), [account], [], [], [], []);

        var answer = CatchUpSummary.Markdown(reconciliation, largest: 2);

        StringAssert.Contains(answer, "| 2026-08 | 1 | -10.00 |");
        StringAssert.Contains(answer, "| 2026-09 | 1 | -20.00 |");
        Assert.IsFalse(answer.Contains("| 2026-10 |", StringComparison.Ordinal));
        StringAssert.Contains(answer, "… and 1 more month(s).");
    }

    [TestMethod]
    public void AdjustmentInventoryIgnoresOrdinaryProductWording()
    {
        var snapshot = Sample.Snapshot(
            Sample.T("adj", "2026-10-25", -50m, "Balance adjustment", memo: "matches statement 2026-10-25"),
            Sample.T("product", "2026-10-20", -25m, "Amazon", memo: "Adjustable Bottle and Balance Brush"),
            Sample.T("plug", "2026-10-26", 12m, "Some Payee", memo: "plug +12.00: bank vs plan 2026-10-26")
        );

        var groups = AdjustmentBalances.Of(snapshot);

        Assert.AreEqual(1, groups.Count);
        Assert.AreEqual(2, groups.Single().Count);
        Assert.AreEqual(-38m, groups.Single().Total.Amount);
    }

    private static AccountReconciliation Account(
        decimal exportBalance,
        decimal planBalance,
        IReadOnlyList<Match>? matches = null,
        IReadOnlyList<BankRow>? missing = null,
        GapReport? gap = null
    ) =>
        new(
            Account: Sample.Giro,
            Statement: new BankStatement(
                "export.csv",
                "Girokonto · 0001",
                new ExportStatement("Girokonto", "DE00000000000000000001", null, null, new DateOnly(2026, 10, 25), exportBalance),
                []
            ),
            Cutoff: new DateOnly(2026, 10, 25),
            ExportBalance: exportBalance,
            PlanBalanceAtCutoff: planBalance,
            Matches: matches ?? [],
            MissingInPlan: missing ?? [],
            OnlyInPlan: [],
            Duplicates: [],
            Adjustments: [],
            ZeroAmountRows: [],
            TransferTargets: new Dictionary<int, string>(),
            Gap: gap
        );
}
