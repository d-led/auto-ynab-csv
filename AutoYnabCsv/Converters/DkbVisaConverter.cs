using System.Globalization;
using AutoYnabCsv.Contracts;
using CsvHelper;

namespace AutoYnabCsv.Converters;

public class DkbVisaConverter : IConvertInput
{
    public IEnumerable<YnabImportEntry> Convert(string input)
    {
        var filteredText = string.Join("\n", input
            .Split(['\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Skip(4)
        );
        var options = CsvReaderOptions.For<DkbVisaExportEntry>() with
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
            csv.GetRecords<DkbVisaExportEntry>()
                .ToList()
                .Select(entry => new YnabImportEntry(
                    Date: entry.BookingDate,
                    Payee: entry.Description,
                    Memo: entry.TransactionType,
                    Inflow: entry.Amount > 0 ? Math.Abs(entry.Amount) : 0,
                    Outflow: entry.Amount < 0 ? Math.Abs(entry.Amount) : 0))
            ;
    }
}
