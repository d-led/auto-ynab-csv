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
        WhatToDo(text, reconciliation);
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
        var printed = reconciliation.Accounts.Count(account => account.BalanceFromExport && account.ExportBalance is not null);
        var byHand = reconciliation.Accounts.Count(account => !account.BalanceFromExport && account.ExportBalance is not null);
        var unknown = reconciliation.Accounts.Count(account => account.ExportBalance is null);
        var latestBank = reconciliation.Accounts.Select(account => account.Statement.LastRowDate).Max();
        var paired = reconciliation.Accounts.Select(account => account.Account.Id).ToHashSet(StringComparer.Ordinal);
        var latestPlan = snapshot
            .Transactions.Where(transaction => paired.Contains(transaction.AccountId))
            .Select(transaction => (DateOnly?)transaction.Date)
            .Max();

        text.AppendLine(
            $"- Statement totals: {printed} read from exports, {byHand} passed by hand, {unknown} unknown."
        );
        text.AppendLine(
            $"- Latest activity: latest bank row {latestBank?.ToString("yyyy-MM-dd") ?? "none"}, "
                + $"latest plan transaction {latestPlan?.ToString("yyyy-MM-dd") ?? "none"}."
        );
        text.AppendLine(
            $"- Snapshot: {snapshot.Transactions.Count} transaction(s), "
                + $"{snapshot.Transactions.Count(transaction => !transaction.Approved)} unapproved, "
                + $"{snapshot.Transactions.Count(transaction => !transaction.Cleared)} uncleared."
        );
        text.AppendLine();
    }

    /// <summary>
    /// The next moves, named by account: what is missing, what is extra, what the remaining difference
    /// would be without a correction, and whether the plan or the export is behind the other.
    /// </summary>
    private static void WhatToDo(StringBuilder text, Reconciliation reconciliation)
    {
        var lines = new List<string>();
        var agreeing = new List<string>();

        foreach (var statement in reconciliation.Unresolved.OrderBy(statement => statement.Label, StringComparer.Ordinal))
        {
            lines.Add(
                $"- **{statement.Label}** — map this export to an account with `--account \"{statement.Label}=<id>\"` "
                    + "before it can be reconciled."
            );
        }

        foreach (var account in reconciliation.Accounts.OrderBy(account => account.Label, StringComparer.Ordinal))
        {
            var steps = StepsFor(account, reconciliation.Snapshot);
            if (steps.Count == 0)
            {
                agreeing.Add(account.Label);
                continue;
            }

            lines.Add($"- **{account.Label}** — {string.Join("; ", steps)}.");
        }

        text.AppendLine("## What to do");
        text.AppendLine();

        if (lines.Count == 0)
        {
            text.AppendLine("Nothing to do: every paired account agrees with its export total, its rows and its last activity.");
        }
        else
        {
            text.AppendLine("In account order:");
            text.AppendLine();
            foreach (var line in lines)
            {
                text.AppendLine(line);
            }
        }

        text.AppendLine();
        if (agreeing.Count > 0)
        {
            text.AppendLine($"Already caught up: {string.Join(", ", agreeing.Select(label => $"**{label}**"))}.");
            text.AppendLine();
        }
    }

    private static IReadOnlyList<string> StepsFor(AccountReconciliation account, YnabSnapshot snapshot) =>
        [
            .. MissingSteps(account),
            .. DuplicateSteps(account),
            .. ExtraSteps(account),
            .. AdjustmentSteps(account),
            .. BalanceSteps(account),
            .. ActivitySteps(account, snapshot),
        ];

    private static IEnumerable<string> MissingSteps(AccountReconciliation account)
    {
        if (account.MissingInPlan.Count == 0)
        {
            yield break;
        }

        var missing = account.MissingInPlan;
        var transfers = missing.Count(row => account.TransferTargetOf(row) is not null);
        var transferNote = transfers == 0 ? string.Empty : $", including {transfers} transfer(s)";
        yield return $"add {missing.Count} missing row(s) (net {Signed(Money.Sum(missing.Select(row => row.Amount)))}{transferNote}) "
            + $"from {missing.Min(row => row.Date):yyyy-MM-dd} to {missing.Max(row => row.Date):yyyy-MM-dd}";
    }

    private static IEnumerable<string> DuplicateSteps(AccountReconciliation account)
    {
        if (account.Duplicates.Count == 0)
        {
            yield break;
        }

        var net = Signed(Money.Sum(account.Duplicates.Select(duplicate => duplicate.Extra.Amount)));
        yield return $"remove {account.Duplicates.Count} duplicate row(s) (net {net})";
    }

    private static IEnumerable<string> ExtraSteps(AccountReconciliation account)
    {
        var extras = account.OnlyInPlan.Where(transaction => !AdjustmentFinder.IsSpelledOut(transaction)).ToArray();
        if (extras.Length == 0)
        {
            yield break;
        }

        var net = Signed(Money.Sum(extras.Select(transaction => transaction.Amount)));
        yield return $"review {extras.Length} extra row(s) only in the plan (net {net})";
    }

    private static IEnumerable<string> AdjustmentSteps(AccountReconciliation account)
    {
        var adjustments = account.OnlyInPlan.Where(AdjustmentFinder.IsSpelledOut).ToArray();
        if (adjustments.Length == 0)
        {
            yield break;
        }

        var net = Signed(Money.Sum(adjustments.Select(transaction => transaction.Amount)));
        yield return $"review {adjustments.Length} historical adjustment row(s) (net {net}): keep or consolidate";
    }

    private static IEnumerable<string> BalanceSteps(AccountReconciliation account)
    {
        if (account.ExportBalance is not { } total)
        {
            yield return "the export prints no total and no expected balance is set: pass `--expect-balance` to judge it";
            yield break;
        }

        if (account.DifferenceAfterRepair is not { } after)
        {
            yield break;
        }

        if (!after.IsZero)
        {
            yield return $"create/consolidate a balance adjustment of {Signed(-after)} to match the export total "
                + $"{Table.Amount(total.Amount)} as of {TotalDate(account)?.ToString("yyyy-MM-dd") ?? "unknown"}";
            yield break;
        }

        if (account.MissingInPlan.Count > 0 || account.OnlyInPlan.Count > 0 || account.Duplicates.Count > 0)
        {
            yield return $"after those rows the export total {Table.Amount(total.Amount)} matches";
        }
    }

    private static IEnumerable<string> ActivitySteps(AccountReconciliation account, YnabSnapshot snapshot)
    {
        var lastPlan = LastPlanDate(snapshot, account.Account.Id);
        if (
            lastPlan is { } planDay
            && account.Statement.LastRowDate is { } bankDay
            && bankDay.DayNumber - planDay.DayNumber > Matcher.WindowFor(account.Account)
        )
        {
            yield return $"last plan transaction {planDay:yyyy-MM-dd} is {bankDay.DayNumber - planDay.DayNumber} day(s) "
                + $"behind the export's last row {bankDay:yyyy-MM-dd}";
            yield break;
        }

        if (lastPlan is { } ahead && ahead > account.Cutoff)
        {
            yield return $"plan runs {ahead.DayNumber - account.Cutoff.DayNumber} day(s) past the export cutoff "
                + $"{account.Cutoff:yyyy-MM-dd} (last plan transaction {ahead:yyyy-MM-dd}): refresh the export first";
        }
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
        text.AppendLine("### Statement totals and last activity");
        text.AppendLine();
        text.AppendLine(
            "| account | export total | total date | plan at cutoff | difference | after repair | last bank row | last plan transaction |"
        );
        text.AppendLine("| --- | ---: | --- | ---: | ---: | ---: | --- | --- |");

        foreach (var account in reconciliation.Accounts.OrderBy(account => account.Label, StringComparer.Ordinal))
        {
            var exportTotal = account.ExportBalance is { } total
                ? Table.Amount(total.Amount) + (account.BalanceFromExport ? string.Empty : " †")
                : "unknown";
            var totalDate = account.ExportBalance is null ? "—" : TotalDate(account)?.ToString("yyyy-MM-dd") ?? "—";
            var lastPlan = LastPlanDate(reconciliation.Snapshot, account.Account.Id);

            text.AppendLine(
                $"| {Table.Cell(account.Label, 24)} | {exportTotal} | {totalDate} "
                    + $"| {Table.Amount(account.PlanBalanceAtCutoff.Amount)} | {Signed(account.Difference)} "
                    + $"| {Signed(account.DifferenceAfterRepair)} | {account.Statement.LastRowDate?.ToString("yyyy-MM-dd") ?? "—"} "
                    + $"| {lastPlan?.ToString("yyyy-MM-dd") ?? "none"} |"
            );
        }

        text.AppendLine();
        if (reconciliation.Accounts.Any(account => account.ExportBalance is not null && !account.BalanceFromExport))
        {
            text.AppendLine("† balance passed by hand, not printed by the export.");
            text.AppendLine();
        }

        text.AppendLine("### Row quality");
        text.AppendLine();
        text.AppendLine("| account | matched | missing | extra | dups | adjust |");
        text.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: |");

        foreach (var account in reconciliation.Accounts.OrderBy(account => account.Label, StringComparer.Ordinal))
        {
            text.AppendLine(
                $"| {Table.Cell(account.Label, 24)} | {account.Matches.Count} | {account.MissingInPlan.Count} "
                    + $"| {account.OnlyInPlan.Count} | {account.Duplicates.Count} | {account.Adjustments.Count} |"
            );
        }

        text.AppendLine();
    }

    private static DateOnly? TotalDate(AccountReconciliation account) =>
        account.BalanceFromExport
            ? account.Statement.ClosingDate ?? account.Statement.LastRowDate ?? account.Cutoff
            : account.Cutoff;

    private static DateOnly? LastPlanDate(YnabSnapshot snapshot, string accountId) =>
        snapshot.TransactionsOf(accountId).Select(transaction => (DateOnly?)transaction.Date).Max();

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
