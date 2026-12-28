using System.Text;
using BuildingBlocks.Web.Csv;
using Finance.Contracts.Families;

namespace Finance.Infrastructure.Endpoints;

/// <summary>The CSV of «ما صُرف للأسر»: Arabic headers, every cell through <see cref="CsvFormat"/>.</summary>
internal static class FamilyReceivedCsv
{
    public static string Write(FamilyReceivedReport r)
    {
        StringBuilder csv = new();
        csv.AppendLine(CsvFormat.Row("ما صُرف للأسر", "من", CsvFormat.Date(r.From), "إلى", CsvFormat.Date(r.To)));
        csv.AppendLine(CsvFormat.Row("رقم الأسرة", "الأسرة", "الكفالة", "الدافع", "المبلغ"));
        foreach (FamilyReceivedLine l in r.Lines)
        {
            csv.AppendLine(CsvFormat.Row(l.FamilyNumber, l.FamilyNameAr, l.SponsorshipNumber, l.PayerNameAr, l.Amount));
        }

        csv.AppendLine(CsvFormat.Row("الإجمالي", null, null, null, r.Total));
        return csv.ToString();
    }
}
