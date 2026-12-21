using System.Text;
using AutoYnabCsv.Ynab.Contracts;

namespace AutoYnabCsv.Ynab.Report;

/// <summary>A stretch of days with no transaction in one account.</summary>
public sealed record TransactionGap(
    string AccountId,
    string AccountName,
    DateOnly From,
    DateOnly To,
    int Days,
    DateOnly Previous,
    bool Ongoing
);

/// <summary>
/// Finds the quiet stretches in each account: runs of at least the threshold number of days
/// without a transaction, including the run from the last transaction to the snapshot day. A gap
/// is where a sync stopped or a ledger is missing history; it says nothing about whether the
/// money itself is wrong.
/// </summary>
public static class TransactionGaps
{
    public const int DefaultThresholdDays = 5;
    public const int LargestShown = 25;

    public static IReadOnlyList<TransactionGap> Of(
        YnabSnapshot snapshot,
        int thresholdDays = DefaultThresholdDays,
        string? account = null
    )
    {
        var threshold = Math.Max(1, thresholdDays);
        var asOf = DateOnly.FromDateTime(snapshot.FetchedAt.UtcDateTime);
        var accounts = snapshot
            .Accounts.Where(candidate => Matches(candidate, account))
            .OrderBy(candidate => candidate.Name, StringComparer.Ordinal);

        return
        [
            .. accounts
                .SelectMany(candidate => GapsOf(candidate, snapshot, asOf, threshold))
                .OrderByDescending(gap => gap.Days)
                .ThenBy(gap => gap.AccountName, StringComparer.Ordinal)
                .ThenBy(gap => gap.From),
        ];
    }

    public static string Markdown(
        YnabSnapshot snapshot,
        int thresholdDays = DefaultThresholdDays,
        int largest = LargestShown,
        string? account = null
    )
    {
        var threshold = Math.Max(1, thresholdDays);
        var asOf = DateOnly.FromDateTime(snapshot.FetchedAt.UtcDateTime);
        var gaps = Of(snapshot, threshold, account);
        var selected = snapshot.Accounts.Where(candidate => Matches(candidate, account)).ToArray();
        var noActivity = selected
            .Where(candidate => !snapshot.TransactionsOf(candidate.Id).Any())
            .Select(candidate => candidate.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var text = new StringBuilder();
        text.AppendLine($"# Transaction gaps — {snapshot.PlanName}");
        text.AppendLine();
        text.AppendLine(
            $"Snapshot read {snapshot.FetchedAt:yyyy-MM-dd HH:mm} UTC; "
                + $"threshold {threshold} day(s) without a transaction; window up to {asOf:yyyy-MM-dd}."
        );
        text.AppendLine();
        Summary(text, gaps, noActivity, threshold);
        GapTable(text, gaps, Math.Max(0, largest));
        return text.ToString();
    }

    private static bool Matches(YnabAccount candidate, string? account) =>
        account is null
        || string.Equals(candidate.Id, account, StringComparison.OrdinalIgnoreCase)
        || string.Equals(candidate.Name, account, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<TransactionGap> GapsOf(
        YnabAccount account,
        YnabSnapshot snapshot,
        DateOnly asOf,
        int threshold
    )
    {
        var dates = snapshot
            .TransactionsOf(account.Id)
            .Select(transaction => transaction.Date)
            .Distinct()
            .OrderBy(date => date)
            .ToArray();
        if (dates.Length == 0)
        {
            return [];
        }

        var gaps = new List<TransactionGap>();

        for (var index = 1; index < dates.Length; index++)
        {
            var days = dates[index].DayNumber - dates[index - 1].DayNumber - 1;
            if (days >= threshold)
            {
                gaps.Add(
                    new TransactionGap(
                        account.Id,
                        account.Name,
                        dates[index - 1].AddDays(1),
                        dates[index].AddDays(-1),
                        days,
                        dates[index - 1],
                        Ongoing: false
                    )
                );
            }
        }

        var tail = asOf.DayNumber - dates[^1].DayNumber;
        if (tail >= threshold)
        {
            gaps.Add(
                new TransactionGap(
                    account.Id,
                    account.Name,
                    dates[^1].AddDays(1),
                    asOf,
                    tail,
                    dates[^1],
                    Ongoing: true
                )
            );
        }

        return gaps;
    }

    private static void Summary(
        StringBuilder text,
        IReadOnlyList<TransactionGap> gaps,
        IReadOnlyList<string> noActivity,
        int threshold
    )
    {
        text.AppendLine("## Summary");
        text.AppendLine();

        if (gaps.Count == 0)
        {
            text.AppendLine($"- No stretch of {threshold} or more days without a transaction.");
        }
        else
        {
            var accounts = gaps.Select(gap => gap.AccountId).Distinct().Count();
            text.AppendLine(
                $"- {gaps.Count} gap(s) of {threshold}+ day(s) across {accounts} account(s); "
                    + $"longest {gaps.Max(gap => gap.Days)} day(s)."
            );
        }

        if (noActivity.Count > 0)
        {
            text.AppendLine(
                $"- No transactions at all in the snapshot: {string.Join(", ", noActivity)}."
            );
        }

        text.AppendLine();
    }

    private static void GapTable(StringBuilder text, IReadOnlyList<TransactionGap> gaps, int largest)
    {
        if (gaps.Count == 0)
        {
            return;
        }

        var shown = gaps.Take(largest).ToArray();
        text.AppendLine("## Gaps — longest first");
        text.AppendLine();
        text.AppendLine("| account | from | to | days | previous transaction |");
        text.AppendLine("| --- | --- | --- | ---: | --- |");

        foreach (var gap in shown)
        {
            var to = gap.Ongoing ? $"{gap.To:yyyy-MM-dd} (ongoing)" : $"{gap.To:yyyy-MM-dd}";
            text.AppendLine(
                $"| {Table.Cell(gap.AccountName, 24)} | {gap.From:yyyy-MM-dd} | {to} "
                    + $"| {gap.Days} | {gap.Previous:yyyy-MM-dd} |"
            );
        }

        if (gaps.Count > shown.Length)
        {
            text.AppendLine();
            text.AppendLine($"… and {gaps.Count - shown.Length} more gap(s).");
        }

        text.AppendLine();
    }
}
