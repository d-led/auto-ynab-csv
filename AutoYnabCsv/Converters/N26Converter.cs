using System.Globalization;
using AutoYnabCsv.Contracts;
using CsvHelper;

namespace AutoYnabCsv.Converters;

public class N26Converter(OwnAccountBook? own = null) : IConvertInput
{
    private readonly OwnAccountBook _own = own ?? OwnAccountBook.None;

    public IEnumerable<YnabImportEntry> Convert(string input)
    {
        var options = CsvReaderOptions.Default with
        {
            Separator = ',',
            FormatProvider = CultureInfo.InvariantCulture
        };
        using var csv = CsvReader.FromText(input, options);
        return
            csv.GetRecords<N26ExportEntry>()
                .ToList()
                .Select(entry => new YnabImportEntry(
                    Date: entry.ValueDate,
                    Payee: TransferNaming.Payee(entry.PartnerName, entry.PartnerIban, _own),
                    Memo: TransferNaming.Memo(entry.PaymentReference, entry.PartnerIban, _own),
                    Inflow: entry.Amount > 0 ? Math.Abs(entry.Amount) : 0,
                    Outflow: entry.Amount < 0 ? Math.Abs(entry.Amount) : 0)
                {
                    CounterpartyIban = entry.PartnerIban
                })
            ;
    }
}