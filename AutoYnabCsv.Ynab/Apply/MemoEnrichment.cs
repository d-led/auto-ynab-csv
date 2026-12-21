using AutoYnabCsv.Ynab.Contracts;
using AutoYnabCsv.Ynab.Reconcile;

namespace AutoYnabCsv.Ynab.Apply;

/// <summary>
/// One bank row on its way to a YNAB transaction: the parts needed to find the transaction
/// (account, date, amount and the bank's own wording) and the memo the mail supports.
/// </summary>
public sealed record MemoBankRow(
    string AccountId,
    string SourceFile,
    int Index,
    DateOnly Date,
    Money Amount,
    string Payee,
    string BankMemo,
    string EnrichedMemo,
    int MailCount
);

/// <summary>A transaction whose memo the mail can improve.</summary>
public sealed record MemoUpdate(YnabTransaction Transaction, string Memo, int MailCount);

public sealed record MemoEnrichResult(int Updated, IReadOnlyList<string> Problems)
{
    public bool Clean => Problems.Count == 0;
}

/// <summary>What one memo patch found and did; a preview and a no-op change nothing.</summary>
public sealed record MemoPatchOutcome(
    YnabTransaction Before,
    bool Same,
    bool Applied,
    MemoEnrichResult Result
);

/// <summary>
/// Plans memo overwrites and writes them down as they happen. Only rows with mail evidence are
/// touched: a row without mail keeps whatever was already in its memo.
/// </summary>
public static class MemoEnrichment
{
    public static IReadOnlyList<MemoUpdate> Plan(
        IReadOnlyList<MemoBankRow> rows,
        IReadOnlyList<YnabAccount> accounts,
        IReadOnlyList<YnabTransaction> transactions
    )
    {
        var accountsById = accounts.ToDictionary(account => account.Id, StringComparer.Ordinal);
        var updates = new List<MemoUpdate>();

        foreach (var group in rows.GroupBy(row => row.AccountId, StringComparer.Ordinal))
        {
            if (!accountsById.TryGetValue(group.Key, out var account))
            {
                throw new ArgumentException($"The plan has no account '{group.Key}'.");
            }

            updates.AddRange(UpdatesFor(group, account, transactions));
        }

        return
        [
            .. updates
                .OrderBy(update => update.Transaction.Date)
                .ThenBy(update => update.Transaction.AccountName, StringComparer.Ordinal)
                .ThenBy(update => update.Transaction.Id, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Reads one transaction, reports whether its memo differs, and — with <paramref name="apply"/> —
    /// patches it and journals the old memo. The read is what makes the journal an undo.
    /// </summary>
    public static async Task<MemoPatchOutcome> UpdateAsync(
        string planId,
        string transactionId,
        string memo,
        IYnabGateway gateway,
        string journalPath,
        bool apply,
        CancellationToken cancellationToken = default
    )
    {
        var before = await gateway.TransactionAsync(planId, transactionId, cancellationToken);
        if (string.Equals(before.Memo ?? string.Empty, memo, StringComparison.Ordinal))
        {
            return new MemoPatchOutcome(before, Same: true, Applied: false, new MemoEnrichResult(0, []));
        }

        if (!apply)
        {
            return new MemoPatchOutcome(before, Same: false, Applied: false, new MemoEnrichResult(0, []));
        }

        var result = await ApplyAsync(
            planId,
            [new MemoUpdate(before, memo, 1)],
            gateway,
            journalPath,
            cancellationToken
        );

        return new MemoPatchOutcome(before, Same: false, Applied: result.Updated > 0, result);
    }

    public static async Task<MemoEnrichResult> ApplyAsync(
        string planId,
        IReadOnlyList<MemoUpdate> updates,
        IYnabGateway gateway,
        string journalPath,
        CancellationToken cancellationToken = default
    )
    {
        var problems = new List<string>();
        var updated = 0;

        foreach (var update in updates)
        {
            try
            {
                await gateway.UpdateMemoAsync(
                    planId,
                    update.Transaction.Id,
                    update.Memo,
                    cancellationToken
                );
                updated++;
                Journal.Append(
                    journalPath,
                    new JournalEntry(
                        DateTimeOffset.UtcNow,
                        JournalEntry.UpdatedKind,
                        DetailOf(update.Transaction),
                        update.Transaction.Id,
                        Created: null,
                        Deleted: null,
                        MemoBefore: update.Transaction.Memo
                    )
                );
            }
            catch (YnabApiException exception)
            {
                problems.Add($"memo {update.Transaction.Id}: {exception.Message}");
            }
        }

        return new MemoEnrichResult(updated, problems);
    }

    private static IEnumerable<MemoUpdate> UpdatesFor(
        IEnumerable<MemoBankRow> rows,
        YnabAccount account,
        IReadOnlyList<YnabTransaction> transactions
    )
    {
        var candidates = rows.ToArray();
        var byKey = candidates.ToDictionary(row => (row.SourceFile, row.Index));
        var bankRows = candidates
            .Select(row => new BankRow(
                row.Date,
                row.Amount,
                row.Payee,
                row.BankMemo,
                row.SourceFile,
                row.Index
            ))
            .ToArray();
        var accountTransactions = transactions
            .Where(transaction => string.Equals(transaction.AccountId, account.Id, StringComparison.Ordinal))
            .ToArray();
        var matching = Matcher.Match(bankRows, accountTransactions, Matcher.WindowFor(account));

        return matching
            .Matches.Select(pair =>
                (Row: byKey[(pair.Row.SourceFile, pair.Row.Index)], pair.Transaction)
            )
            .Where(pair => pair.Row.MailCount > 0 && pair.Row.EnrichedMemo.Length > 0)
            .Where(pair => ShouldReplace(pair.Transaction.Memo ?? string.Empty, pair.Row.EnrichedMemo))
            .Select(pair => new MemoUpdate(pair.Transaction, pair.Row.EnrichedMemo, pair.Row.MailCount));
    }

    /// <summary>
    /// The mail fills a raw row and improves a short one; it never replaces a memo that already
    /// carries a richer product list with a shorter version.
    /// </summary>
    private static bool ShouldReplace(string existing, string enriched)
    {
        if (string.Equals(existing, enriched, StringComparison.Ordinal))
        {
            return false;
        }

        if (existing.Length == 0 || enriched.Length > existing.Length)
        {
            return true;
        }

        if (LooksNoisy(existing) && !LooksNoisy(enriched))
        {
            return true;
        }

        var existingHasHint = existing.Contains("Order ", StringComparison.Ordinal) || existing.Contains('·');
        return !existingHasHint;
    }

    private static bool LooksNoisy(string memo) =>
        memo.Contains("...", StringComparison.Ordinal)
        || memo.Contains("Return or replace items", StringComparison.OrdinalIgnoreCase)
        || memo.Contains("You have received a message from", StringComparison.OrdinalIgnoreCase);

    private static string DetailOf(YnabTransaction transaction) =>
        $"{transaction.AccountName} {transaction.Date:yyyy-MM-dd} {transaction.Amount} {transaction.Description}";
}
