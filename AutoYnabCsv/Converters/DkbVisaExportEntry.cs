using CsvHelper;

namespace AutoYnabCsv.Converters;

[CsvRecord]
public partial class DkbVisaExportEntry
{
    [CsvColumn("Belegdatum")]
    [CsvFormat("dd.MM.yy")]
    public DateOnly BookingDate { get; set; }

    [CsvColumn("Wertstellung")]
    [CsvFormat("dd.MM.yy")]
    public DateOnly ValueDate { get; set; }

    [CsvColumn("Status")]
    public string Status { get; set; } = string.Empty;

    [CsvColumn("Beschreibung")]
    public string Description { get; set; } = string.Empty;

    [CsvColumn("Umsatztyp")]
    public string TransactionType { get; set; } = string.Empty;

    [CsvColumn("Betrag (€)")]
    [CsvConverter(typeof(EuropeanDecimalConverter))]
    public decimal Amount { get; set; }

    [CsvColumn("Fremdwährungsbetrag")]
    [CsvConverter(typeof(EuropeanDecimalConverter))]
    public decimal ForeignCurrencyAmount { get; set; }
}