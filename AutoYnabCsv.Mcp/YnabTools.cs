using System.ComponentModel;
using System.Globalization;
using System.Text;
using AutoYnabCsv.Common;
using AutoYnabCsv.Statements;
using AutoYnabCsv.Ynab;
using AutoYnabCsv.Ynab.Apply;
using AutoYnabCsv.Ynab.Categorize;
using AutoYnabCsv.Ynab.Contracts;
using AutoYnabCsv.Ynab.Http;
using AutoYnabCsv.Ynab.Reconcile;
using AutoYnabCsv.Ynab.Report;
using AutoYnabCsv.Ynab.Settings;
using AutoYnabCsv.Ynab.Snapshot;
using ModelContextProtocol.Server;

namespace AutoYnabCsv.Mcp;

/// <summary>
/// The plan and the bank exports as answers rather than as commands. Read-only tools read files that
/// are already on disk: asking what a balance is costs no request, so the hourly allowance can never
/// be the reason a question about money goes unanswered. <c>ynab_update_memo</c> and
/// <c>ynab_create_adjustment</c> are the deliberate writes: each is guarded by a preview and a
/// journal, and those are the tools that need a token.
/// </summary>
[McpServerToolType]
public static class YnabTools
{
    /// <summary>The variable the commands and the write tools read; read-only tools never do.</summary>
    private const string TokenVariable = "YNAB_TOKEN";

    [McpServerTool(Name = "ynab_check")]
    [Description(
        "Call this first: is the server alive, which build is answering, and can it see what you will "
            + "ask about? Reports the running build, whether a token is set (never its value), the "
            + "settings it would use, and — when a folder is given — whether a snapshot is there. "
            + "Makes no request, so it costs nothing."
    )]
    public static string Check(string? snapshotFolder = null, string? settingsFile = null)
    {
        var text = new StringBuilder();
        var settings = YnabConfig.Load(settingsFile);

        text.AppendLine("# connection");
        text.AppendLine($"server:   {Name()} {BuildStamp.Line(Version(), BuildStamp.Of())}");
        text.AppendLine(
            $"token:    {(TokenIsSet() ? $"{TokenVariable} is set" : $"{TokenVariable} is NOT set")}"
                + " — read-only tools never need one; ynab_update_memo does."
        );
        text.AppendLine(
            $"settings: {settingsFile ?? YnabConfig.DefaultPath} — {SettingsSummary(settings)}"
        );
        text.AppendLine($"snapshot: {SnapshotSummary(snapshotFolder)}");
        text.AppendLine();
        text.AppendLine("No request was made: everything above comes from files and the environment.");

        return text.ToString();
    }

    /// <summary>The version of the assembly answering, so a stale process is visible at a glance.</summary>
    private static string Version() =>
        typeof(YnabTools).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    private static string Name() => typeof(YnabTools).Assembly.GetName().Name ?? "auto-ynab-csv-mcp";

    private static bool TokenIsSet() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TokenVariable));

    /// <summary>What the settings actually set — counted, because the ids are not the point here.</summary>
    private static string SettingsSummary(YnabConfig settings) =>
        settings.Plan is null && settings.Accounts.Count == 0
            ? "nothing set (no file, or an empty one); labels and account ids are still passed per call"
            : $"plan {(settings.Plan is null ? "missing" : "set")}, {settings.Accounts.Count} account(s), "
                + $"{settings.OwnIbans.Count} own iban(s), {settings.ExpectedBalances.Count} expected balance(s)";

    private static string SnapshotSummary(string? folder)
    {
        if (folder is null)
        {
            return "not asked for — pass a folder to check one";
        }

        if (!File.Exists(Path.Combine(folder, SnapshotStore.FileName)))
        {
            return $"no {SnapshotStore.FileName} in {folder} — `auto-ynab-csv ynab snapshot` writes one, "
                + "and that is the command that costs requests";
        }

        var snapshot = SnapshotStore.Load(folder);

        return $"{snapshot.PlanName}, read {snapshot.FetchedAt:yyyy-MM-dd HH:mm} UTC "
            + $"({Ago(snapshot.FetchedAt)}), {snapshot.Accounts.Count} account(s), "
            + $"{snapshot.Transactions.Count} transaction(s)";
    }

    /// <summary>How old the snapshot is, in the unit a person would say it in.</summary>
    private static string Ago(DateTimeOffset moment)
    {
        var age = DateTimeOffset.UtcNow - moment;

        return age switch
        {
            { TotalMinutes: < 2 } => "just now",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes} min ago",
            { TotalDays: < 1 } => $"{(int)age.TotalHours} h ago",
            _ => $"{(int)age.TotalDays} day(s) ago",
        };
    }

    [McpServerTool(Name = "ynab_accounts")]
    [Description(
        "The accounts of a snapshot, with the balance each one holds. Reads the snapshot folder only — "
            + "no request is made, so this is always safe to call."
    )]
    public static string Accounts(string snapshotFolder)
    {
        var snapshot = SnapshotStore.Load(snapshotFolder);
        var text = new StringBuilder();

        text.AppendLine($"# {snapshot.PlanName} — read {snapshot.FetchedAt:yyyy-MM-dd HH:mm}");
        text.AppendLine();
        text.AppendLine("| account | type | balance | cleared | uncleared |");
        text.AppendLine("| --- | --- | ---: | ---: | ---: |");

        foreach (var account in snapshot.Accounts.OrderBy(account => account.Name))
        {
            text.AppendLine(
                $"| {Table.Cell(account.Name, 28)} | {account.Type} | {Table.Amount(account.Balance.Amount)} "
                    + $"| {Table.Amount(account.Cleared.Amount)} | {Table.Amount(account.Uncleared.Amount)} |"
            );
        }

        var onBudget = Money.Sum(snapshot.Accounts.Where(account => account.OnBudget).Select(account => account.Balance));

        text.AppendLine();
        text.AppendLine($"On budget: {Table.Amount(onBudget.Amount)} across {snapshot.Accounts.Count} account(s).");

        return text.ToString();
    }

    [McpServerTool(Name = "ynab_exports")]
    [Description(
        "What a folder of bank exports contains, as the tool reads it: one row per file with the account "
            + "it belongs to, the period it covers, the balance it declares and how many rows it has. "
            + "Reads files only."
    )]
    public static string Exports(string exportsFolder)
    {
        var statements = BankStatementReader.ReadFolder(exportsFolder);
        if (statements.Count == 0)
        {
            return $"No export in {exportsFolder} was recognised. Nothing was read.";
        }

        var text = new StringBuilder();
        text.AppendLine($"# {statements.Count} export(s) in {exportsFolder}");
        text.AppendLine();
        text.AppendLine("| account | file | period | closing balance | rows |");
        text.AppendLine("| --- | --- | --- | ---: | ---: |");

        foreach (var statement in statements)
        {
            var closing = statement.Statement.ClosingBalance is { } balance ? Table.Amount(balance) : "not printed";

            text.AppendLine(
                $"| {Table.Cell(statement.Label, 22)} | {Table.Cell(Path.GetFileName(statement.SourceFile), 34)} "
                    + $"| {Period(statement.Statement)} | {closing} | {statement.Rows.Count} |"
            );
        }

        return text.ToString();
    }

    /// <summary>A recognised export prints its period; an unreadable one says so instead of guessing.</summary>
    private static string Period(ExportStatement statement) =>
        $"{statement.PeriodFrom?.ToString("yyyy-MM-dd") ?? "unknown"} … {statement.PeriodTo?.ToString("yyyy-MM-dd") ?? "unknown"}";

    [McpServerTool(Name = "ynab_reconcile")]
    [Description(
        "Holds a snapshot against a folder of bank exports and answers with the report: does the plan "
            + "hold the balance each export declares, which rows are missing, which are extra, and when the "
            + "two ledgers stopped agreeing. The account mapping, own account numbers and any balance the "
            + "export does not print are read from ~/.config/auto-ynab-csv/accounts.txt unless given here. "
            + "Offline; nothing is changed and no request is made. For next steps per account and last "
            + "transaction dates, use ynab_catchup."
    )]
    public static string Reconcile(
        string snapshotFolder,
        string exportsFolder,
        string[]? accounts = null,
        string[]? ownIbans = null,
        string[]? expectedBalances = null
    )
    {
        var reconciliation = ReconciliationOf(
            snapshotFolder,
            exportsFolder,
            accounts,
            ownIbans,
            expectedBalances
        );

        return ReconcileReport.Markdown(
            reconciliation,
            CategoryProposals.For(reconciliation.Snapshot)
        );
    }

    [McpServerTool(Name = "ynab_categorization")]
    [Description(
        "How much of the plan still needs a category: the uncategorized spending rows, their total, "
            + "how many can be filed from the plan's own history confidently, and the largest rows that "
            + "still need a decision. Reads the snapshot folder only — no request is made."
    )]
    public static string Categorization(
        string snapshotFolder,
        int largest = CategorizationSummary.LargestShown
    ) => CategorizationSummary.Markdown(SnapshotStore.Load(snapshotFolder), largest);

    [McpServerTool(Name = "ynab_catchup")]
    [Description(
        "What to do, and on which accounts: a one-screen catch-up and reconciliation verdict using "
            + "each export's closing total and its date, the last bank and plan transaction dates, "
            + "matched, missing and extra rows, duplicates, divergence dates, unapproved/uncleared "
            + "counts, and the historical adjustment balances to consolidate later. Offline; nothing "
            + "is changed and no request is made."
    )]
    public static string CatchUp(
        string snapshotFolder,
        string exportsFolder,
        string[]? accounts = null,
        string[]? ownIbans = null,
        string[]? expectedBalances = null,
        int largest = CatchUpSummary.LargestShown
    ) =>
        CatchUpSummary.Markdown(
            ReconciliationOf(snapshotFolder, exportsFolder, accounts, ownIbans, expectedBalances),
            largest
        );

    [McpServerTool(Name = "ynab_gaps")]
    [Description(
        "Find stretches of days with no transactions in an account, default 5 days, including the "
            + "run from the last transaction to the snapshot day. Helps spot where sync stopped or "
            + "history is missing. Reads the snapshot folder only — no request is made."
    )]
    public static string Gaps(
        string snapshotFolder,
        int thresholdDays = TransactionGaps.DefaultThresholdDays,
        int largest = TransactionGaps.LargestShown,
        string? account = null
    ) =>
        TransactionGaps.Markdown(
            SnapshotStore.Load(snapshotFolder),
            thresholdDays,
            largest,
            account
        );

    private static Reconciliation ReconciliationOf(
        string snapshotFolder,
        string exportsFolder,
        string[]? accounts,
        string[]? ownIbans,
        string[]? expectedBalances
    )
    {
        var config = YnabConfig.Load();
        var snapshot = SnapshotStore.Load(snapshotFolder);
        var statements = BankStatementReader.ReadFolder(exportsFolder);

        return Reconciler.Of(
            snapshot,
            statements,
            accounts is { Length: > 0 } ? Pairs(accounts) : config.Accounts,
            ownIbans is { Length: > 0 } ? Pairs(ownIbans) : config.OwnIbans,
            expectedBalances is { Length: > 0 } ? Amounts(expectedBalances) : Amounts(config.ExpectedBalances)
        );
    }

    [McpServerTool(Name = "ynab_plan")]
    [Description(
        "A repair plan as tables instead of JSON: what would be added, moved between accounts and removed, "
            + "the largest removals first. Reads the plan file only."
    )]
    public static string Plan(string planPath, int largest = PlanSummary.LargestShown) =>
        PlanSummary.Markdown(PlanStore.Load(planPath), largest);

    [McpServerTool(Name = "ynab_update_memo")]
    [Description(
        "Overwrite one transaction's memo in YNAB. Reads the transaction first, so the answer shows "
            + "the old memo and the undo journal can restore it. Dry run unless apply=true; needs "
            + "YNAB_TOKEN. For many rows use the `auto-ynab-csv ynab enrich` command."
    )]
    public static async Task<string> UpdateMemo(
        string transactionId,
        string memo,
        string? planId = null,
        string? journalPath = null,
        bool apply = false
    )
    {
        if (string.IsNullOrWhiteSpace(transactionId))
        {
            throw new ArgumentException("transactionId is required.");
        }

        var (token, chosenPlan, journal) = WriteRequest("ynab_update_memo", planId, journalPath);
        using var http = new HttpClient();
        var outcome = await MemoEnrichment.UpdateAsync(
            chosenPlan,
            transactionId,
            memo,
            Gateway(http, token),
            journal,
            apply
        );

        return MemoAnswer(chosenPlan, journal, memo, outcome, token);
    }

    [McpServerTool(Name = "ynab_create_adjustment")]
    [Description(
        "Create one explicit balance-adjustment transaction in an account. The amount is signed in "
            + "currency units (positive raises the balance); account is an id or exact account name. "
            + "Dry run unless apply=true; the journal stores the previous state for undo. Needs "
            + "YNAB_TOKEN. Use it only for an explained residual, after checking ynab_catchup or "
            + "ynab_reconcile."
    )]
    public static async Task<string> CreateAdjustment(
        string account,
        decimal amount,
        string? date = null,
        string? memo = null,
        string? planId = null,
        string? journalPath = null,
        bool apply = false
    )
    {
        if (string.IsNullOrWhiteSpace(account))
        {
            throw new ArgumentException("account is required.");
        }

        var day = ParseDay(date);
        var chosenMemo = string.IsNullOrWhiteSpace(memo) ? "manual adjustment" : memo.Trim();
        var (token, chosenPlan, journal) = WriteRequest(
            "ynab_create_adjustment",
            planId,
            journalPath
        );
        using var http = new HttpClient();
        var outcome = await BalanceAdjustments.CreateAsync(
            chosenPlan,
            account,
            day,
            new Money(amount),
            chosenMemo,
            Gateway(http, token),
            journal,
            apply
        );

        return AdjustmentAnswer(chosenPlan, journal, outcome, token);
    }

    private static DateOnly ParseDay(string? date) =>
        string.IsNullOrWhiteSpace(date)
            ? DateOnly.FromDateTime(DateTime.UtcNow)
            : DateOnly.TryParseExact(
                date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed
            )
                ? parsed
                : throw new ArgumentException($"date must be yyyy-MM-dd, not '{date}'.");

    private static (string Token, string Plan, string Journal) WriteRequest(
        string tool,
        string? planId,
        string? journalPath
    )
    {
        var token = Environment.GetEnvironmentVariable(TokenVariable);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException($"{TokenVariable} is not set; {tool} talks to YNAB.");
        }

        var plan = planId ?? YnabConfig.Load().Plan;
        if (string.IsNullOrWhiteSpace(plan))
        {
            throw new ArgumentException("No plan: pass planId or set plan= in accounts.txt.");
        }

        return (token, plan, journalPath ?? Path.Combine("artifacts", "ynab", "journal.jsonl"));
    }

    private static IYnabGateway Gateway(HttpClient http, string token) =>
        new YnabApi(
            http,
            token,
            new RequestBudget(ledgerPath: Path.Combine(UserData.Directory(), "ynab-requests.txt")),
            waitWorthTaking: TimeSpan.FromMinutes(5)
        );

    /// <summary>The answer a preview, a no-op and an applied patch each deserve.</summary>
    public static string MemoAnswer(
        string planId,
        string journal,
        string memo,
        MemoPatchOutcome outcome,
        string token
    )
    {
        var before = outcome.Before;
        var text = new StringBuilder();
        text.AppendLine($"# memo {StateOf(outcome)}");
        text.AppendLine();
        text.AppendLine($"plan:        {planId}");
        text.AppendLine(
            $"transaction: {before.Id} — {before.Date:yyyy-MM-dd} {before.AccountName} "
                + $"{Table.Amount(before.Amount.Amount)} {before.Description}"
        );
        text.AppendLine($"was:         {before.Memo ?? "(empty)"}");
        text.AppendLine($"now:         {memo}");
        text.AppendLine(OutcomeLine(outcome, journal));

        foreach (var problem in outcome.Result.Problems)
        {
            text.AppendLine($"problem:     {Secrets.Redact(problem, token)}");
        }

        return text.ToString();
    }

    private static string StateOf(MemoPatchOutcome outcome) =>
        outcome.Same ? "already current"
        : outcome.Applied ? "updated"
        : outcome.Result.Problems.Count > 0 ? "failed"
        : "preview";

    private static string OutcomeLine(MemoPatchOutcome outcome, string journal) =>
        outcome.Same ? "No request changed anything: the memo already says that."
        : !outcome.Applied && outcome.Result.Problems.Count == 0
            ? "Dry run — nothing was changed. Call again with apply=true to write the patch."
        : outcome.Applied ? $"journal:     {journal}"
        : "Not applied.";

    /// <summary>The answer a preview, a created row and an already present row each deserve.</summary>
    public static string AdjustmentAnswer(
        string planId,
        string journal,
        BalanceAdjustmentOutcome outcome,
        string token
    )
    {
        var create = outcome.Create;
        var text = new StringBuilder();
        text.AppendLine($"# adjustment {AdjustmentState(outcome)}");
        text.AppendLine();
        text.AppendLine($"plan:        {planId}");
        text.AppendLine($"account:     {create.AccountName} ({create.AccountId})");
        text.AppendLine($"date:        {create.Date:yyyy-MM-dd}");
        text.AppendLine($"amount:      {Table.Amount(create.Amount.Amount)}");
        text.AppendLine($"payee:       {create.PayeeName}");
        text.AppendLine($"memo:        {create.Memo}");
        text.AppendLine(AdjustmentLine(outcome, journal));

        if (outcome.Result is { } result)
        {
            foreach (var problem in result.Problems)
            {
                text.AppendLine($"problem:     {Secrets.Redact(problem, token)}");
            }
        }

        return text.ToString();
    }

    private static string AdjustmentState(BalanceAdjustmentOutcome outcome) =>
        outcome.Applied ? "created"
        : outcome.AlreadyThere ? "already there"
        : outcome.Result is { Problems.Count: > 0 } ? "failed"
        : "preview";

    private static string AdjustmentLine(BalanceAdjustmentOutcome outcome, string journal) =>
        outcome.Applied ? $"journal:     {journal}"
        : outcome.AlreadyThere
            ? "Already there: the plan already holds a row with that account, date and amount; nothing was created."
        : outcome.Result is { Problems.Count: > 0 } ? "Not applied."
        : "Dry run — nothing was changed. Call again with apply=true to create it.";

    [McpServerTool(Name = "ynab_journal")]
    [Description(
        "What an apply did, from its undo journal: how many rows were created, moved, deleted or "
            + "categorized, and the newest of them with their detail. Reads the journal file only."
    )]
    public static string JournalSummaryOf(string journalPath, int newest = JournalSummary.NewestShown) =>
        JournalSummary.Markdown(Journal.Read(journalPath), newest);

    /// <summary>A repeated <c>label=value</c> option, the way the command line takes them.</summary>
    private static Dictionary<string, string> Pairs(string[]? pairs) =>
        (pairs ?? [])
            .Select(pair => pair.Split('=', 2))
            .Where(parts => parts.Length == 2 && parts[0].Length > 0)
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

    private static Dictionary<string, Money> Amounts(IReadOnlyDictionary<string, string> pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => new Money(Amount(pair.Key, pair.Value)));

    private static Dictionary<string, Money> Amounts(string[]? pairs) => Amounts(Pairs(pairs));

    private static decimal Amount(string label, string text) =>
        GermanAmount.TryParse(text, out var amount)
            ? amount
            : throw new ArgumentException($"The balance for '{label}' is not an amount: '{text}'.");
}
