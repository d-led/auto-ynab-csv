using System.Globalization;
using AutoYnabCsv.Contracts;
using CsvHelper;

namespace AutoYnabCsv.Converters;

public class DkbGiroConverter(OwnAccountBook? own = null) : IConvertInput
{
    private readonly OwnAccountBook _own = own ?? OwnAccountBook.None;

    public IEnumerable<YnabImportEntry> Convert(string input)
    {
        var filteredText = string.Join("\n", input
            .Split(['\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(4)
        );
        var options = CsvReaderOptions.For<DkbGiroExportEntry>() with
        {
            Separator = ';',
            FormatProvider = CultureInfo.InvariantCulture,
            OnMalformedRecord = record =>
            {
                Console.WriteLine($"Bad data found on row {record.RecordNumber}: {record.RawRecord}");
            }
        };
        using var csv = CsvReader.FromText(filteredText, options);
        return
            csv.GetRecords<DkbGiroExportEntry>()
                .ToList()
                .Select(entry => new YnabImportEntry(
                    Date: entry.BookingDate,
                    Payee: TransferNaming.Payee(entry.Amount > 0 ? entry.Payer : entry.Payee, entry.Iban, _own),
                    Memo: TransferNaming.Memo(entry.Purpose, entry.Iban, _own),
                    Inflow: entry.Amount > 0 ? Math.Abs(entry.Amount) : 0,
                    Outflow: entry.Amount < 0 ? Math.Abs(entry.Amount) : 0)
                {
                    CounterpartyIban = entry.Iban
                })
            ;
    }
}
