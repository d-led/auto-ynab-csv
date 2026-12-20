using System.Globalization;
using AutoYnabCsv.Contracts;
using CsvHelper;

namespace AutoYnabCsv.Exporters;

public static class YnabCsvExporter
{
    public static string Export(IEnumerable<YnabImportEntry> entries)
    {
        using var writer = new StringWriter();
        var options = CsvWriterOptions.For<YnabImportEntry>() with
        {
            FormatProvider = CultureInfo.InvariantCulture
        };
        using (var csv = CsvWriter.Create(writer, options, leaveOpen: true))
        {
            csv.WriteRecords(entries);
        }

        return writer.ToString();
    }
}
