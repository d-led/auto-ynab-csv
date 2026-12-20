using System.Text;
using AutoYnabCsv.Exporters;
using AutoYnabCsv.MailIndex.Correlation;

namespace AutoYnabCsv.MailIndex.Web;

/// <summary>
/// Writes the files to import: one YNAB CSV per source export, in the same run folder as the
/// report, so what was reviewed on the page is exactly what reaches YNAB.
/// </summary>
public static class EnrichedCsvWriter
{
    public const string DirectoryName = "ynab";
    public const string Extension = ".ynab.csv";

    public static IReadOnlyList<string> Write(
        string runDirectory,
        IReadOnlyList<BankSource> banks,
        IReadOnlyList<Match> correlations
    )
    {
        var directory = Path.Combine(runDirectory, DirectoryName);
        Directory.CreateDirectory(directory);

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        return EnrichedRows
            .Of(banks, correlations)
            .Select(bank => WriteOne(directory, bank, taken))
            .ToArray();
    }

    private static string WriteOne(string directory, EnrichedBank bank, ISet<string> taken)
    {
        var path = Path.Combine(directory, UniqueName(bank.File, taken));

        File.WriteAllText(
            path,
            YnabCsvExporter.Export(bank.Rows.Select(EnrichedRows.ImportEntry)),
            Encoding.UTF8
        );
        return path;
    }

    private static string UniqueName(string sourceFile, ISet<string> taken)
    {
        var stem = Path.GetFileNameWithoutExtension(sourceFile);
        var name = stem + Extension;

        for (var copy = 2; !taken.Add(name); copy++)
        {
            name = $"{stem}-{copy}{Extension}";
        }

        return name;
    }
}
