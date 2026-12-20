using System.Text;
using AutoYnabCsv.Ynab.Contracts;
using AutoYnabCsv.Ynab.Reconcile;

namespace AutoYnabCsv.Ynab.Report;

/// <summary>
/// How caught up the plan is with the bank exports: the balance verdict, the rows still missing or
/// extra, where the ledgers diverge, and the historical adjustment balances a later consolidation
/// would have to look at. Everything here is read from a snapshot and the exports; nothing changes.
/// </summary>
public static class CatchUpSummary
{
    public const int LargestShown = 15;

    public static string Markdown(Reconciliation reconciliation, int largest = LargestShown)
    {
        var text = new StringBuilder();

        text.AppendLine($"# Catch-up — {reconciliation.Snapshot.PlanName}");
        text.AppendLine();
        text.AppendLine($"Snapshot read {reconciliation.Snapshot.FetchedAt:yyyy-MM-dd HH:mm} UTC.");
        text.AppendLine();
        Summary(text, reconciliation);
        Accounts(text, reconciliation);
        Unresolved(text, reconciliation);
        Missing(text, reconciliation, Math.Max(0, largest));
        Divergence(text, reconciliation);
        Approval(text, reconciliation.Snapshot);
        Adjustments(text, reconciliation.Snapshot, Math.Max(0, largest));

        return text.ToString();
    }

    private static void Summary(StringBuilder text, Reconciliation reconciliation)
    {
        var snapshot = reconciliation.Snapshot;
        var matched = reconciliation.Accounts.Sum(account => account.Matches.Count);
        var bankRows = matched + reconciliation.Accounts.Sum(account => account.MissingInPlan.Count);
        var off = reconciliation.Accounts.Count(account => account.Balances == false);
        var after = reconciliation.Accounts.Count(account => account.DifferenceAfterRepair is { IsZero: false });
        var missing = reconciliation.Accounts.Sum(account => account.MissingInPlan.Count);
        var missingAmount = Money.Sum(
            reconciliation.Accounts.SelectMany(account => account.MissingInPlan.Select(row => row.Amount))
        );
        var extras = reconciliation.Accounts.Sum(account => account.OnlyInPlan.Count + account.Duplicates.Count);
        var extraAmount = Money.Sum(
            reconciliation.Accounts.SelectMany(account =>
                account
                    .OnlyInPlan.Select(transaction => transaction.Amount)
                    .Concat(account.Duplicates.Select(duplicate => duplicate.Extra.Amount))
            )
        );
        var duplicates = reconciliation.Accounts.Sum(account => account.Duplicates.Count);
        var adjustments = reconciliation.Accounts.Sum(account => account.Adjustments.Count);

        text.AppendLine("## Summary");
        text.AppendLine();
        text.AppendLine($"- Status: **{StatusOf(reconciliation)}**.");
        text.AppendLine(
            $"- {reconciliation.Accounts.Count} account(s) paired, {reconciliation.Unresolved.Count} unresolved; "
                + $"{MatchLine(matched, bankRows)}."
        );
        text.AppendLine(
            $"- Balances: {off} account(s) differ; after the repair plan {after} would still differ."
        );
        text.AppendLine(
            $"- Missing from the plan: {missing} row(s), net {Signed(missingAmount)}; "
                + $"extra in the plan: {extras} row(s), {Signed(extraAmount)}."
        );
        text.AppendLine(
            $"- Duplicates: {duplicates}; adjustment candidates: {adjustments}; "
                + $"missing transfer pairs: {reconciliation.Transfers.Count}."
        );
        text.AppendLine(
            $"- Snapshot: {snapshot.Transactions.Count} transaction(s), "
                + $"{snapshot.Transactions.Count(transaction => !transaction.Approved)} unapproved, "
                + $"{snapshot.Transactions.Count(transaction => !transaction.Cleared)} uncleared."
        );
        text.AppendLine();
    }

    private static string StatusOf(Reconciliation reconciliation)
    {
        if (reconciliation.Unresolved.Count > 0)
        {
            return "needs attention — unresolved exports";
        }

        if (reconciliation.Accounts.Count == 0)
        {
            return "nothing paired — no export matched an account";
        }

        var off = reconciliation.Accounts.Count(account => account.Balances == false);
        var after = reconciliation.Accounts.Count(account => account.DifferenceAfterRepair is { IsZero: false });
        var missing = reconciliation.Accounts.Sum(account => account.MissingInPlan.Count);
        var extras = reconciliation.Accounts.Sum(account => account.OnlyInPlan.Count + account.Duplicates.Count);

        if (off == 0 && missing == 0 && extras == 0)
        {
            return reconciliation.Accounts.Any(account => account.Balances is null)
                ? "caught up on rows — some balances are unknown"
                : "caught up — the ledgers agree";
        }

        return after == 0
            ? "one repair away — applying the repair would make the balances agree"
            : "not caught up — a repair alone does not close the difference";
    }

    private static string MatchLine(int matched, int bankRows) =>
        bankRows == 0
            ? "no bank rows to match"
            : $"{matched} of {bankRows} bank row(s) matched ({100.0 * matched / bankRows:0.0}%)";

    private static void Accounts(StringBuilder text, Reconciliation reconciliation)
    {
        if (reconciliation.Accounts.Count == 0)
        {
            return;
        }

        text.AppendLine("## Accounts");
        text.AppendLine();
        text.AppendLine(
            "| account | balance | difference | after repair | matched | missing | extra | dups | adjust |"
        );
        text.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var account in reconciliation.Accounts.OrderBy(account => account.Label, StringComparer.Ordinal))
        {
            var label = account.BalanceFromExport ? account.Label : account.Label + " †";
            text.AppendLine(
                $"| {Table.Cell(label, 24)} | {BalanceCheck(account.Balances)} "
                    + $"| {Signed(account.Difference)} | {Signed(account.DifferenceAfterRepair)} "
                    + $"| {account.Matches.Count} | {account.MissingInPlan.Count} | {account.OnlyInPlan.Count} "
                    + $"| {account.Duplicates.Count} | {account.Adjustments.Count} |"
            );
        }

        text.AppendLine();
    }

    private static string BalanceCheck(bool? balances) =>
        balances switch
        {
            true => "agrees",
            false => "off",
            null => "unknown",
        };

    private static void Unresolved(StringBuilder text, Reconciliation reconciliation)
    {
        if (reconciliation.Unresolved.Count == 0)
        {
            return;
        }

        text.AppendLine("## Unresolved exports");
        text.AppendLine();

        foreach (var statement in reconciliation.Unresolved.OrderBy(statement => statement.Label, StringComparer.Ordinal))
        {
            text.AppendLine(
                $"- `{statement.Label}` ({Path.GetFileName(statement.SourceFile)}) — "
                    + $"pass `--account \"{statement.Label}=<id>\"`."
            );
        }

        text.AppendLine();
    }

    private static void Missing(StringBuilder text, Reconciliation reconciliation, int largest)
    {
        var rows = reconciliation
            .Accounts.SelectMany(account => account.MissingInPlan.Select(row => (Account: account.Label, Row: row)))
            .ToArray();

        if (rows.Length == 0)
        {
            text.AppendLine("## Missing from the plan");
            text.AppendLine();
            text.AppendLine("Nothing: every row the export shows is in the plan.");
            text.AppendLine();
            return;
        }

        text.AppendLine(
            $"## Missing from the plan — {rows.Length} row(s), net "
                + $"{Signed(Money.Sum(rows.Select(pair => pair.Row.Amount)))}"
        );
        text.AppendLine();
        text.AppendLine(
            $"From {rows.Min(pair => pair.Row.Date):yyyy-MM-dd} to {rows.Max(pair => pair.Row.Date):yyyy-MM-dd}."
        );
        text.AppendLine();

        var months = rows
            .GroupBy(pair => new DateOnly(pair.Row.Date.Year, pair.Row.Date.Month, 1))
            .OrderBy(group => group.Key)
            .Select(group => new MonthBucket(
                group.Key,
                group.Count(),
                Money.Sum(group.Select(pair => pair.Row.Amount))
            ))
            .ToArray();
        var shown = months.Take(largest).ToArray();

        text.AppendLine("| month | missing | net |");
        text.AppendLine("| --- | ---: | ---: |");
        foreach (var month in shown)
        {
            text.AppendLine($"| {month.Month:yyyy-MM} | {month.Rows} | {Signed(month.Amount)} |");
        }

        if (months.Length > shown.Length)
        {
            text.AppendLine();
            text.AppendLine($"… and {months.Length - shown.Length} more month(s).");
        }

        text.AppendLine();
    }

    private static void Divergence(StringBuilder text, Reconciliation reconciliation)
    {
        var dated = reconciliation.Accounts.Where(account => account.Gap is not null).OrderBy(account => account.Label).ToArray();
        if (dated.Length == 0)
        {
            return;
        }

        text.AppendLine("## Where the ledgers stop agreeing");
        text.AppendLine();

        foreach (var account in dated)
        {
            var gap = account.Gap!;
            text.AppendLine(
                gap.LedgersAgree
                    ? $"- **{account.Label}**: the two ledgers agree day by day."
                    : $"- **{account.Label}**: they disagree from {gap.DivergesFrom:yyyy-MM-dd} "
                        + $"to {gap.DivergesTo:yyyy-MM-dd} ({gap.Days} day(s)), by up to "
                        + $"{Signed(gap.WorstDifference)}."
            );
        }

        text.AppendLine();
    }

    private static void Approval(StringBuilder text, YnabSnapshot snapshot)
    {
        var unapproved = snapshot.Transactions.Count(transaction => !transaction.Approved);
        var uncleared = snapshot.Transactions.Count(transaction => !transaction.Cleared);

        text.AppendLine("## Approval and clearing");
        text.AppendLine();
        text.AppendLine($"- {unapproved} transaction(s) are unapproved; {uncleared} are not cleared.");
        text.AppendLine();
    }

    private static void Adjustments(StringBuilder text, YnabSnapshot snapshot, int largest)
    {
        var groups = AdjustmentBalances.Of(snapshot);

        text.AppendLine("## Adjustment balances already in the plan");
        text.AppendLine();

        if (groups.Count == 0)
        {
            text.AppendLine("None: no balance-adjustment rows in the snapshot.");
            text.AppendLine();
            return;
        }

        var count = groups.Sum(group => group.Count);
        var entries = groups
            .SelectMany(group => group.Entries.Select(entry => (Group: group, Entry: entry)))
            .OrderByDescending(pair => pair.Entry.Amount.Abs())
            .ThenBy(pair => pair.Entry.Date)
            .ToArray();
        var shown = entries.Take(largest).ToArray();

        text.AppendLine(
            $"- {count} entr(y/ies) across {groups.Count} account(s), net "
                + $"{Signed(Money.Sum(groups.Select(group => group.Total)))}. "
                + "These are historical correction rows; consolidation is a later step, not applied here."
        );
        text.AppendLine();
        text.AppendLine("| account | entries | net |");
        text.AppendLine("| --- | ---: | ---: |");
        foreach (var group in groups)
        {
            text.AppendLine($"| {Table.Cell(group.AccountName, 24)} | {group.Count} | {Signed(group.Total)} |");
        }

        if (shown.Length == 0)
        {
            text.AppendLine();
            return;
        }

        text.AppendLine();
        text.AppendLine($"### Largest adjustment rows — {shown.Length} of {entries.Length}");
        text.AppendLine();
        text.AppendLine("| date | account | amount | payee | memo |");
        text.AppendLine("| --- | --- | ---: | --- | --- |");
        foreach (var (group, entry) in shown)
        {
            text.AppendLine(
                $"| {entry.Date:yyyy-MM-dd} | {Table.Cell(group.AccountName, 20)} "
                    + $"| {Table.Amount(entry.Amount.Amount)} | {Table.Cell(entry.PayeeName ?? string.Empty, 28)} "
                    + $"| {Table.Cell(entry.Memo ?? string.Empty, 50)} |"
            );
        }

        text.AppendLine();
    }

    private static string Signed(Money? value) =>
        value is null ? "unknown"
        : value.Value.IsZero ? Money.Zero.ToString()
        : value.Value.ToString("+0.00;-0.00");

    private sealed record MonthBucket(DateOnly Month, int Rows, Money Amount);
}
