using CsvHelper;

namespace AutoYnabCsv.Converters;

[CsvRecord]
public partial record N26ExportEntry
{
    [CsvColumn("Booking Date")]
    [CsvFormat("yyyy-MM-dd")]
    public DateOnly BookingDate { get; set; }

    [CsvColumn("Value Date")]
    [CsvFormat("yyyy-MM-dd")]
    public DateOnly ValueDate { get; set; }

    [CsvColumn("Partner Name")]
    public string PartnerName { get; set; } = string.Empty;

    [CsvColumn("Partner Iban")]
    public string PartnerIban { get; set; } = string.Empty;

    [CsvColumn("Type")]
    public string Type { get; set; } = string.Empty;

    [CsvColumn("Payment Reference")]
    public string PaymentReference { get; set; } = string.Empty;

    [CsvColumn("Account Name")]
    public string AccountName { get; set; } = string.Empty;

    [CsvColumn(Index = 7)]
    [CsvDefault(0)]
    public decimal Amount { get; set; }

    [CsvColumn("Original Amount")]
    [CsvDefault(0)]
    public decimal OriginalAmount { get; set; }

    [CsvColumn("Original Currency")]
    public string OriginalCurrency { get; set; } = string.Empty;

    [CsvColumn("Exchange Rate")]
    [CsvDefault(0)]
    public decimal ExchangeRate { get; set; }
}
