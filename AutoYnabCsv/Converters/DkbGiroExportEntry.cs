using System.Globalization;
using CsvHelper;

namespace AutoYnabCsv.Converters;

[CsvRecord]
public partial record DkbGiroExportEntry
{
    [CsvColumn("Buchungsdatum")]
    [CsvFormat("dd.MM.yy")]
    public DateOnly BookingDate { get; set; }

    [CsvColumn("Wertstellung")]
    [CsvFormat("dd.MM.yy")]
    public DateOnly ValueDate { get; set; }

    [CsvColumn("Status")] public string Status { get; set; } = string.Empty;

    [CsvColumn("Zahlungspflichtige*r")] public string Payer { get; set; } = string.Empty;

    [CsvColumn("Zahlungsempfänger*in")] public string Payee { get; set; } = string.Empty;

    [CsvColumn("Verwendungszweck")] public string Purpose { get; set; } = string.Empty;

    [CsvColumn("Umsatztyp")] public string TransactionType { get; set; } = string.Empty;

    [CsvColumn("IBAN")] public string Iban { get; set; } = string.Empty;

    [CsvColumn("Betrag (€)")]
    [CsvConverter(typeof(EuropeanDecimalConverter))]
    public decimal Amount { get; set; }

    [CsvColumn("Gläubiger-ID")] public string CreditorId { get; set; } = string.Empty;

    [CsvColumn("Mandatsreferenz")] public string MandateReference { get; set; } = string.Empty;

    [CsvColumn("Kundenreferenz")] public string CustomerReference { get; set; } = string.Empty;
}

public class EuropeanDecimalConverter : ICsvConverter<decimal>
{
    public decimal Read(CsvReader reader, int index)
    {
        var text = reader[index].ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        text = text
            .Replace(".", "")
            .Replace(",", ".");

        return decimal.TryParse(
            text, CultureInfo.InvariantCulture,
            out var result)
            ?
            result
            :
            0m;
    }

    public void Write(CsvWriter writer, decimal value) =>
        writer.WriteField(value.ToString(CultureInfo.InvariantCulture));
}