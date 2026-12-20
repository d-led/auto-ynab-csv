using AutoYnabCsv.Contracts;
using AutoYnabCsv.MailIndex.Correlation;
using AutoYnabCsv.MailIndex.Enrichment;
using AutoYnabCsv.MailIndex.Facts;

namespace AutoYnabCsv.MailIndex.Web;

/// <summary>One converted bank row with the mail-derived payee and memo.</summary>
public sealed record EnrichedRow(
    CorrelationEntry Entry,
    string Payee,
    string Memo,
    int MailCount
);

/// <summary>An export whose rows are ready for the report or for YNAB.</summary>
public sealed record EnrichedBank(string File, IReadOnlyList<EnrichedRow> Rows)
{
    public string Label => AccountLabel.Of(File);
}

/// <summary>
/// Turns correlated mail into the rows the report shows and the importer writes. A row's own
/// money moving between two accounts is named after the far account; mail then only shapes the
/// memo.
/// </summary>
public static class EnrichedRows
{
    public static IReadOnlyList<EnrichedBank> Of(
        IReadOnlyList<BankSource> banks,
        IReadOnlyList<Match> correlations
    )
    {
        var transfers = TransferNames.Of(banks);

        return banks
            .Select(bank => new EnrichedBank(bank.File, RowsOf(bank, correlations, transfers)))
            .ToArray();
    }

    public static YnabImportEntry ImportEntry(EnrichedRow row) =>
        new(
            row.Entry.Date,
            row.Payee,
            row.Memo,
            row.Entry.IsInflow ? row.Entry.Amount : 0,
            row.Entry.IsInflow ? 0 : row.Entry.Amount
        );

    private static IReadOnlyList<EnrichedRow> RowsOf(
        BankSource bank,
        IReadOnlyList<Match> correlations,
        IReadOnlyDictionary<int, string> transfers
    ) =>
        bank
            .Entries.Select(entry =>
            {
                var mails = MailsFor(entry, correlations);
                var enriched = EntryEnricher.Of(entry, mails);

                return new EnrichedRow(
                    entry,
                    transfers.GetValueOrDefault(entry.Index) ?? enriched.Payee,
                    enriched.Memo,
                    mails.Count
                );
            })
            .ToArray();

    /// <summary>
    /// How much a mail knows about the purchase. The confirmation that lists the goods and what
    /// they cost stands above the dispatch and delivery notices, which mostly repeat the subject —
    /// so the titles a memo lists are the whole ones and not the shop's shortened copy.
    /// </summary>
    private static int RichnessOf(MailFacts mail) =>
        (mail.Fields.ContainsKey("total") ? 2 : 0) + mail.Items.Count;

    /// <summary>
    /// The mail the row is built from. A number the row quotes is quoted back by every mail about
    /// that purchase — the confirmation lists the goods, the delivery note says they arrived — so
    /// they add up instead of competing. Two mails that are evidenced equally well by amount alone
    /// mean the row is not decided: nothing is put on it, and the report is where it gets looked at.
    /// </summary>
    private static IReadOnlyList<MailFacts> MailsFor(
        CorrelationEntry entry,
        IReadOnlyList<Match> correlations
    )
    {
        var forTheEntry = correlations
            .Where(match => match.Entry.Index == entry.Index)
            .ByEvidence()
            .ToArray();

        if (forTheEntry.Length == 0)
        {
            return [];
        }

        if (forTheEntry[0].Evidence.Kind == EvidenceKind.Reference)
        {
            return forTheEntry
                .Where(match => match.Evidence.Kind == EvidenceKind.Reference)
                .Select(match => match.Mail)
                .DistinctBy(mail => mail.Mail.Path)
                .OrderByDescending(RichnessOf)
                .ToArray();
        }

        var best = forTheEntry[0];
        var equallyEvidenced = forTheEntry.Count(candidate =>
            candidate.Evidence == best.Evidence && candidate.DayDistance == best.DayDistance
        );

        return equallyEvidenced > 1 ? [] : [best.Mail];
    }
}
