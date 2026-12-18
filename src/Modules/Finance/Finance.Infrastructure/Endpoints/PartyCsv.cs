using System.Text;
using BuildingBlocks.Web.Csv;
using Finance.Contracts.Parties;
using Finance.Domain.Enums;
using Finance.Domain.Parties;

namespace Finance.Infrastructure.Endpoints;

/// <summary>PTY phase 5: the CSV shape of the party statement and the three party reports. Arabic headers; every cell
/// through <see cref="CsvFormat"/> (the formula guard, <c>dd/MM/yyyy</c> dates); every enum word through
/// <see cref="FinanceEnumLabels"/>. A redacted amount (null - no Finance.Transactions.View) is an empty cell.</summary>
internal static class PartyCsv
{
    private const string Free = "رصيد حر";

    public static string Statement(PartyStatement r)
    {
        StringBuilder csv = new();
        csv.AppendLine(CsvFormat.Row("كشف حساب", r.Number, r.NameAr, FinanceEnumLabels.Ar<PartyType>(r.PartyType)));
        csv.AppendLine(CsvFormat.Row("من", CsvFormat.Date(r.From), "إلى", CsvFormat.Date(r.To)));
        csv.AppendLine(CsvFormat.Row("الرصيد الافتتاحي", r.Opening));
        csv.AppendLine(CsvFormat.Row("التاريخ", "رقم المستند", "الصندوق", "الجيب", "النوع", "الأسرة / الدافع", "وارد", "صادر", "الرصيد"));
        foreach (PartyStatementRow x in r.Rows)
        {
            csv.AppendLine(CsvFormat.Row(
                CsvFormat.Date(x.Date), x.DocumentNumber, x.FundNameAr, x.SponsorshipNumber ?? Free,
                FinanceEnumLabels.Ar<PartyLedgerKind>(x.Kind), x.CounterpartNameAr, x.In, x.Out, x.Running));
        }

        csv.AppendLine(CsvFormat.Row("الرصيد الختامي", r.Closing));
        if (r.Waiting.Count > 0)
        {
            csv.AppendLine(CsvFormat.Row("بانتظار الترحيل"));
            csv.AppendLine(CsvFormat.Row("التاريخ", "رقم المستند", "الصندوق", "الجيب", "النوع", "الاتجاه", "المبلغ"));
            foreach (PartyStatementWaiting w in r.Waiting)
            {
                csv.AppendLine(CsvFormat.Row(
                    CsvFormat.Date(w.Date), w.DocumentNumber, w.FundNameAr, w.SponsorshipNumber ?? Free,
                    FinanceEnumLabels.Ar<PartyLedgerKind>(w.Kind), FinanceEnumLabels.Ar<PartyDirection>(w.Direction), w.Amount));
            }
        }

        return csv.ToString();
    }

    public static string Balances(PartyBalancesReport r)
    {
        StringBuilder csv = new();
        csv.AppendLine(CsvFormat.Row("أرصدة الكفلاء", FinanceEnumLabels.Ar<PartyType>(r.Type), "في", CsvFormat.Date(r.AsOf)));
        csv.AppendLine(CsvFormat.Row("رقم الحساب", "الاسم", "الصندوق", "الجيب", "الرصيد"));
        foreach (PartyBalanceLine l in r.Lines)
        {
            csv.AppendLine(CsvFormat.Row(l.Number, l.NameAr, l.FundNameAr, l.SponsorshipNumber ?? Free, l.Balance));
        }

        csv.AppendLine(CsvFormat.Row("الإجمالي", null, null, null, r.Total));
        return csv.ToString();
    }

    public static string FamilyReceived(FamilyReceivedReport r)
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

    public static string AssociationMoney(AssociationMoneyReport r)
    {
        StringBuilder csv = new();
        csv.AppendLine(CsvFormat.Row("أموال الجمعية", "في", CsvFormat.Date(r.AsOf)));
        csv.AppendLine(CsvFormat.Row("الصندوق", "النوع", "الرصيد"));
        foreach (AssociationMoneyLine l in r.Lines)
        {
            csv.AppendLine(CsvFormat.Row(l.FundNameAr, FinanceEnumLabels.Ar<FundKind>(l.FundKind), l.Balance));
        }

        csv.AppendLine(CsvFormat.Row("الإجمالي", null, r.Total));
        return csv.ToString();
    }
}
