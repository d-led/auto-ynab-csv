using AutoYnabCsv.Ynab.Apply;
using AutoYnabCsv.Ynab.Contracts;

namespace Tests.Ynab;

[TestClass]
public class MemoEnrichmentTest
{
    private const string AccountId = "acc-giro";
    private static readonly DateOnly Day = new(2026, 10, 23);

    [TestMethod]
    public void AMailBackedRowRewritesTheMemoOfItsMatchedTransaction()
    {
        var transaction = Transaction("t1", memo: "VISA Debitkartenumsatz");
        var row = Row(enrichedMemo: "Kaufland: Milch, Brot", mailCount: 1);

        var updates = MemoEnrichment.Plan([row], [Account()], [transaction]);

        var update = updates.Single();
        Assert.AreSame(transaction, update.Transaction);
        Assert.AreEqual("Kaufland: Milch, Brot", update.Memo);
    }

    [TestMethod]
    public void ARowWithoutMailKeepsTheMemoItAlreadyHas()
    {
        var transaction = Transaction("t1", memo: "edited by hand");
        var row = Row(enrichedMemo: "Kaufland", mailCount: 0);

        var updates = MemoEnrichment.Plan([row], [Account()], [transaction]);

        Assert.AreEqual(0, updates.Count, "no mail evidence means no overwrite");
    }

    [TestMethod]
    public void AnExistingRicherProductMemoIsNotReplacedByAShorterOne()
    {
        var richer = "Order 000-0000000-0000001 · A complete product title that explains the category · AMZN Mktp DE";
        var transaction = Transaction("t1", memo: richer);
        var row = Row(enrichedMemo: "Order 000-0000000-0000001 · A complete… · AMZN Mktp DE", mailCount: 1);

        var updates = MemoEnrichment.Plan([row], [Account()], [transaction]);

        Assert.AreEqual(0, updates.Count, "an existing richer memo is already better");
    }

    [TestMethod]
    public void AnOlderNoisyMemoIsReplacedByACleanFullProductMemo()
    {
        var transaction = Transaction(
            "t1",
            memo: "Order 000-0000000-0000001 · Return or replace items in Your Orders · Product... · AMZN Mktp DE"
        );
        var row = Row(
            enrichedMemo: "Order 000-0000000-0000001 · A complete product title · AMZN Mktp DE",
            mailCount: 1
        );

        var updates = MemoEnrichment.Plan([row], [Account()], [transaction]);

        Assert.AreEqual(1, updates.Count, "boilerplate and abbreviated fragments give way to the whole title");
    }

    [TestMethod]
    public void ARowWhoseMemoAlreadySaysTheSameThingIsNotUpdated()
    {
        var transaction = Transaction("t1", memo: "Kaufland: Milch, Brot");
        var row = Row(enrichedMemo: "Kaufland: Milch, Brot", mailCount: 1);

        var updates = MemoEnrichment.Plan([row], [Account()], [transaction]);

        Assert.AreEqual(0, updates.Count);
    }

    [TestMethod]
    public void ARowIsMatchedByAmountAndDayEvenWhenTheEnrichedMemoNamesTheShop()
    {
        var transaction = Transaction(
            "t1",
            date: Day.AddDays(2),
            payee: "PayPal Europe S.a.r.l.",
            memo: "1050000000001/. Thomann GmbH"
        );
        var row = Row(
            payee: "PayPal Europe S.a.r.l.",
            bankMemo: "1050000000001/. Thomann GmbH",
            enrichedMemo: "Thomann: Kabel 3,50 €, Order 123456789",
            mailCount: 1
        );

        var updates = MemoEnrichment.Plan([row], [Account()], [transaction]);

        Assert.AreEqual(
            "Thomann: Kabel 3,50 €, Order 123456789",
            updates.Single().Memo
        );
    }

    [TestMethod]
    public async Task ASingleMemoPreviewReadsTheRowAndLeavesItAlone()
    {
        var journal = Path.Combine(Path.GetTempPath(), $"memo-{Guid.NewGuid():N}.jsonl");
        var gateway = new FakeGateway();
        gateway.Seed(Transaction("t1", memo: "old"));

        var outcome = await MemoEnrichment.UpdateAsync(
            "plan-1",
            "t1",
            "new",
            gateway,
            journal,
            apply: false
        );

        Assert.IsFalse(outcome.Same);
        Assert.IsFalse(outcome.Applied);
        Assert.AreEqual("old", gateway.Transactions.Single().Memo, "a preview changes nothing");
        Assert.IsFalse(File.Exists(journal));
    }

    [TestMethod]
    public async Task ASingleMemoApplyPatchesTheRowAndJournalsIt()
    {
        var journal = Path.Combine(Path.GetTempPath(), $"memo-{Guid.NewGuid():N}.jsonl");
        var gateway = new FakeGateway();
        gateway.Seed(Transaction("t1", memo: "old"));

        var outcome = await MemoEnrichment.UpdateAsync(
            "plan-1",
            "t1",
            "new",
            gateway,
            journal,
            apply: true
        );

        Assert.IsTrue(outcome.Applied);
        Assert.IsTrue(outcome.Result.Clean);
        Assert.AreEqual("new", gateway.Transactions.Single().Memo);
        StringAssert.Contains(File.ReadAllText(journal), JournalEntry.UpdatedKind);
    }

    [TestMethod]
    public async Task ASingleMemoAlreadyCurrentIsNotPatchedAgain()
    {
        var journal = Path.Combine(Path.GetTempPath(), $"memo-{Guid.NewGuid():N}.jsonl");
        var gateway = new FakeGateway();
        gateway.Seed(Transaction("t1", memo: "same"));

        var outcome = await MemoEnrichment.UpdateAsync(
            "plan-1",
            "t1",
            "same",
            gateway,
            journal,
            apply: true
        );

        Assert.IsTrue(outcome.Same);
        Assert.IsFalse(outcome.Applied);
        Assert.IsFalse(File.Exists(journal));
    }

    [TestMethod]
    public async Task ApplyingAndUndoingAMemoUpdateWritesTheJournalBothWays()
    {
        var journal = Path.Combine(Path.GetTempPath(), $"memo-{Guid.NewGuid():N}.jsonl");
        var gateway = new FakeGateway();
        var transaction = Transaction("t1", memo: "VISA Debitkartenumsatz");
        gateway.Seed(transaction);
        var updates = MemoEnrichment.Plan(
            [Row(enrichedMemo: "Kaufland: Milch, Brot", mailCount: 1)],
            [Account()],
            [transaction]
        );

        var result = await MemoEnrichment.ApplyAsync("plan-1", updates, gateway, journal);

        Assert.IsTrue(result.Clean);
        Assert.AreEqual(1, result.Updated);
        Assert.AreEqual("Kaufland: Milch, Brot", gateway.Transactions.Single().Memo);

        await PlanApplier.UndoAsync(journal, "plan-1", gateway);

        Assert.AreEqual("VISA Debitkartenumsatz", gateway.Transactions.Single().Memo);
    }

    private static MemoBankRow Row(
        string payee = "Kaufland",
        string bankMemo = "VISA Debitkartenumsatz",
        string enrichedMemo = "Kaufland: Milch, Brot",
        int mailCount = 1
    ) =>
        new(
            AccountId,
            "export.csv",
            Index: 1,
            Day,
            new Money(-45.81m),
            payee,
            bankMemo,
            enrichedMemo,
            mailCount
        );

    private static YnabTransaction Transaction(
        string id,
        DateOnly? date = null,
        string payee = "Kaufland",
        string? memo = null
    ) =>
        new(
            id,
            date ?? Day,
            new Money(-45.81m),
            AccountId,
            "Girokonto · 1234",
            PayeeId: null,
            PayeeName: payee,
            CategoryId: null,
            CategoryName: null,
            Memo: memo,
            Cleared: true,
            Approved: false,
            TransferAccountId: null,
            ImportId: null
        );

    private static YnabAccount Account() =>
        new(
            AccountId,
            "Girokonto · 1234",
            "checking",
            OnBudget: true,
            Closed: false,
            Money.Zero,
            Money.Zero,
            Money.Zero
        );
}
