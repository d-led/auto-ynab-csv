using AutoYnabCsv.Ynab.Contracts;

namespace AutoYnabCsv.Ynab.Apply;

/// <summary>What a requested balance adjustment would do, or did.</summary>
public sealed record BalanceAdjustmentOutcome(
    YnabAccount Account,
    PlannedCreate Create,
    ApplyResult? Result
)
{
    public bool Applied => Result is { Created: > 0 };

    public bool AlreadyThere => Result is { AlreadyThere: > 0 };
}

/// <summary>
/// Creates one explicit correction row in an account. The row says <c>Balance adjustment</c> in
/// its payee so a later consolidation can recognise it; the journal is the undo. A preview resolves
/// the account and builds the row without writing anything.
/// </summary>
public static class BalanceAdjustments
{
    public const string PayeeName = "Balance adjustment";

    public static async Task<BalanceAdjustmentOutcome> CreateAsync(
        string planId,
        string account,
        DateOnly date,
        Money amount,
        string memo,
        IYnabGateway gateway,
        string journalPath,
        bool apply,
        CancellationToken cancellationToken = default
    )
    {
        if (amount.IsZero)
        {
            throw new ArgumentException("An adjustment of 0 changes nothing.");
        }

        if (date > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            throw new ArgumentException("An adjustment cannot be dated in the future.");
        }

        var accounts = await gateway.AccountsAsync(planId, cancellationToken);
        var chosen = Resolve(accounts, account);
        var create = Create(chosen, date, amount, memo);
        if (!apply)
        {
            return new BalanceAdjustmentOutcome(chosen, create, Result: null);
        }

        var plan = new RepairPlan(
            planId,
            DateTimeOffset.UtcNow,
            [create],
            [],
            [],
            ["one explicit balance adjustment"],
            []
        );
        var result = await PlanApplier.ApplyAsync(plan, gateway, journalPath, cancellationToken);

        return new BalanceAdjustmentOutcome(chosen, create, result);
    }

    public static YnabAccount Resolve(IReadOnlyList<YnabAccount> accounts, string lookup)
    {
        var byId = accounts.FirstOrDefault(account =>
            string.Equals(account.Id, lookup, StringComparison.Ordinal)
        );
        if (byId is not null)
        {
            return byId;
        }

        var named = accounts
            .Where(account => string.Equals(account.Name, lookup, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return named.Length switch
        {
            1 => named[0],
            0 => throw new ArgumentException(
                $"No account '{lookup}'. Known: {string.Join(", ", accounts.Select(account => $"{account.Name} ({account.Id})"))}"
            ),
            _ => throw new ArgumentException(
                $"Account '{lookup}' is ambiguous: {string.Join(", ", named.Select(account => account.Id))}"
            ),
        };
    }

    private static PlannedCreate Create(YnabAccount account, DateOnly date, Money amount, string memo) =>
        new(
            AccountId: account.Id,
            AccountName: account.Name,
            Date: date,
            Amount: amount,
            PayeeName: PayeeName,
            Memo: memo,
            ImportId: ImportIds.Of(account.Id, date, amount, PayeeName, memo),
            CategoryId: null
        );
}
