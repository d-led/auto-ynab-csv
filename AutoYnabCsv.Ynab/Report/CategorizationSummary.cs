using System.Text;
using AutoYnabCsv.Ynab.Categorize;
using AutoYnabCsv.Ynab.Contracts;

namespace AutoYnabCsv.Ynab.Report;

/// <summary>
/// How much of the plan still needs a category: the spending rows without one, how many the
/// plan's own history can file confidently, and the largest rows a person still has to decide.
/// Inflows and transfers are counted apart because neither is spending waiting for a category.
/// </summary>
public static class CategorizationSummary
{
    public const int LargestShown = 15;

    public static string Markdown(YnabSnapshot snapshot, int largest = LargestShown)
    {
        var proposals = CategoryProposals.For(snapshot).ToDictionary(
            proposal => proposal.Transaction.Id,
            StringComparer.Ordinal
        );
        var uncategorized = snapshot.Transactions.Where(IsUncategorized).ToArray();
        var transfers = uncategorized.Where(transaction => transaction.IsTransfer).ToArray();
        var inflows = uncategorized
            .Where(transaction => !transaction.IsTransfer && transaction.IsInflow)
            .ToArray();
        var spending = ByLargest(
            uncategorized.Where(transaction => !transaction.IsTransfer && !transaction.IsInflow)
        );
        var confident = spending.Where(transaction => IsConfident(proposals, transaction)).ToArray();
        var decision = spending.Where(transaction => !IsConfident(proposals, transaction)).ToArray();

        var text = new StringBuilder();
        text.AppendLine($"# Categorization — {snapshot.PlanName}");
        text.AppendLine();
        text.AppendLine($"Snapshot read {snapshot.FetchedAt:yyyy-MM-dd HH:mm} UTC.");
        text.AppendLine();
        Summary(text, spending, confident, decision, inflows.Length, transfers.Length, proposals);
        Tables(text, confident, decision, proposals, Math.Max(0, largest));
        return text.ToString();
    }

    private static bool IsUncategorized(YnabTransaction transaction) =>
        transaction.CategoryId is null
        || string.Equals(
            transaction.CategoryName,
            YnabCategory.UncategorizedName,
            StringComparison.OrdinalIgnoreCase
        );

    private static bool IsConfident(
        IReadOnlyDictionary<string, CategoryProposal> proposals,
        YnabTransaction transaction
    ) => proposals.TryGetValue(transaction.Id, out var proposal) && proposal.IsConfident;

    private static IReadOnlyList<YnabTransaction> ByLargest(IEnumerable<YnabTransaction> transactions) =>
        [
            .. transactions
                .OrderByDescending(transaction => transaction.Amount.Abs())
                .ThenBy(transaction => transaction.Date)
                .ThenBy(transaction => transaction.Id),
        ];

    private static void Summary(
        StringBuilder text,
        IReadOnlyList<YnabTransaction> spending,
        IReadOnlyList<YnabTransaction> confident,
        IReadOnlyList<YnabTransaction> decision,
        int inflows,
        int transfers,
        IReadOnlyDictionary<string, CategoryProposal> proposals
    )
    {
        text.AppendLine("## Summary");
        text.AppendLine();
        text.AppendLine(SpendingLine(spending));
        text.AppendLine(HistoryLine(confident, decision, proposals));
        text.AppendLine(
            $"- {inflows} inflow(s) and {transfers} transfer(s) have no category; neither is spending awaiting a category."
        );
        text.AppendLine();
    }

    private static string SpendingLine(IReadOnlyList<YnabTransaction> spending)
    {
        if (spending.Count == 0)
        {
            return "- 0 spending transaction(s) still need a category.";
        }

        var total = Table.Amount(Money.Sum(spending.Select(transaction => transaction.Amount)).Abs().Amount);
        return $"- {spending.Count} spending transaction(s) still need a category: {total} total, "
            + $"from {spending.Min(transaction => transaction.Date):yyyy-MM-dd} "
            + $"to {spending.Max(transaction => transaction.Date):yyyy-MM-dd}.";
    }

    private static string HistoryLine(
        IReadOnlyList<YnabTransaction> confident,
        IReadOnlyList<YnabTransaction> decision,
        IReadOnlyDictionary<string, CategoryProposal> proposals
    )
    {
        var withGuess = decision.Count(transaction => proposals.ContainsKey(transaction.Id));
        var noHistory = decision.Count - withGuess;

        return $"- From history: {confident.Count} can be filed confidently; {withGuess} have a best guess "
            + $"but need a decision; {noHistory} have no history to guess from.";
    }

    private static void Tables(
        StringBuilder text,
        IReadOnlyList<YnabTransaction> confident,
        IReadOnlyList<YnabTransaction> decision,
        IReadOnlyDictionary<string, CategoryProposal> proposals,
        int largest
    )
    {
        if (confident.Count > 0)
        {
            Section(text, "Confident from history", confident, proposals, largest);
        }

        if (decision.Count == 0)
        {
            text.AppendLine("## Needs a decision");
            text.AppendLine();
            text.AppendLine(
                confident.Count == 0
                    ? "Nothing: every spending transaction has a category."
                    : "Nothing: what is left can be filed from history."
            );
            text.AppendLine();
            return;
        }

        Section(text, "Needs a decision", decision, proposals, largest);
    }

    private static void Section(
        StringBuilder text,
        string title,
        IReadOnlyList<YnabTransaction> rows,
        IReadOnlyDictionary<string, CategoryProposal> proposals,
        int largest
    )
    {
        text.AppendLine($"## {title} — {rows.Count}");
        text.AppendLine();
        text.AppendLine("| date | account | amount | payee | suggestion | why |");
        text.AppendLine("| --- | --- | ---: | --- | --- | --- |");

        foreach (var transaction in rows.Take(largest))
        {
            var proposal = proposals.GetValueOrDefault(transaction.Id);
            text.AppendLine(
                $"| {transaction.Date:yyyy-MM-dd} | {Table.Cell(transaction.AccountName, 24)} "
                    + $"| {Table.Amount(transaction.Amount.Amount)} | {Table.Cell(transaction.PayeeName ?? string.Empty, 28)} "
                    + $"| {Table.Cell(proposal?.Category.Name ?? "—", 20)} | {Table.Cell(proposal?.Why ?? "no history", 40)} |"
            );
        }

        if (rows.Count > largest)
        {
            text.AppendLine();
            text.AppendLine($"… and {rows.Count - largest} more.");
        }

        text.AppendLine();
    }
}
