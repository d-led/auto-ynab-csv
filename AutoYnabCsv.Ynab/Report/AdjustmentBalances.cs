using AutoYnabCsv.Ynab.Contracts;

namespace AutoYnabCsv.Ynab.Report;

/// <summary>One account's historical correction rows, grouped so a consolidation can see its size.</summary>
public sealed record AdjustmentBalanceGroup(
    string AccountId,
    string AccountName,
    IReadOnlyList<YnabTransaction> Entries
)
{
    public int Count => Entries.Count;

    public Money Total => Money.Sum(Entries.Select(entry => entry.Amount));
}

/// <summary>
/// The correction rows already in the plan: rows whose payee or memo says they were put there to
/// make a balance agree. They are inventory for a later consolidation, not a repair by themselves.
/// </summary>
public static class AdjustmentBalances
{
    public static IReadOnlyList<AdjustmentBalanceGroup> Of(YnabSnapshot snapshot) =>
        [
            .. snapshot
                .Transactions.Where(IsAdjustment)
                .GroupBy(transaction => transaction.AccountId, StringComparer.Ordinal)
                .Select(group => new AdjustmentBalanceGroup(
                    group.Key,
                    group.First().AccountName,
                    [.. group.OrderBy(transaction => transaction.Date).ThenBy(transaction => transaction.Id)]
                ))
                .OrderBy(group => group.AccountName, StringComparer.Ordinal),
        ];

    public static bool IsAdjustment(YnabTransaction transaction) =>
        Says(transaction.PayeeName, "balance adjustment")
        || Says(transaction.PayeeName, "reconciliation")
        || Says(transaction.Memo, "matches statement")
        || Says(transaction.Memo, "plug ");

    private static bool Says(string? text, string phrase) =>
        text is not null && text.Contains(phrase, StringComparison.OrdinalIgnoreCase);
}
