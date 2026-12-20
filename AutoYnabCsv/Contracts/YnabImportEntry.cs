using CsvHelper;

namespace AutoYnabCsv.Contracts;

[CsvRecord]
[CsvOptions(Separator = ',')]
public partial record YnabImportEntry(
    [property: CsvColumn("Date")]
    [property: CsvFormat("yyyy-MM-dd")]
    DateOnly Date,
    [property: CsvColumn("Payee")] string Payee,
    [property: CsvColumn("Memo")] string Memo,
    [property: CsvColumn("Inflow")] decimal Inflow,
    [property: CsvColumn("Outflow")] decimal Outflow
    )
{
    /*
     * "Date","Payee","Memo","Outflow","Inflow"
     */

    /// <summary>
    /// The other side's account number where the export prints one. It is what makes a movement
    /// between two of your own accounts a transfer rather than a payment to a person. It is not part
    /// of a YNAB row, so it is never written to the CSV.
    /// </summary>
    [CsvIgnore]
    public string CounterpartyIban { get; set; } = string.Empty;
}
