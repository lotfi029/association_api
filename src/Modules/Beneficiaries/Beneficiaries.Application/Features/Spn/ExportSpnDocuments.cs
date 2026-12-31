using Beneficiaries.Application.Features.Export;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Exports;
using Beneficiaries.Domain.Errors;
using BuildingBlocks;
using BuildingBlocks.Documents;
using BuildingBlocks.Exports;
using BuildingBlocks.Messaging;
using FluentValidation;
using SharedKernel;

namespace Beneficiaries.Application.Features.Spn;

// EXP-B: the chosen sponsorships, orders, payments and sponsored needs in one file. Each paper says what the record's own window says
// (web `features/sponsors/engine/`), from the same read, so a hidden medical need is «احتياج مخفي» here too. The log is left out.

internal sealed class ExportSpnSponsorshipsValidator : AbstractValidator<ExportSpnSponsorshipsQuery>
{
    public ExportSpnSponsorshipsValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportSpnOrdersValidator : AbstractValidator<ExportSpnOrdersQuery>
{
    public ExportSpnOrdersValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportSpnPaymentsValidator : AbstractValidator<ExportSpnPaymentsQuery>
{
    public ExportSpnPaymentsValidator() => SelectedExportRules.Apply(this);
}

internal sealed class ExportSpnNeedsValidator : AbstractValidator<ExportSpnNeedsQuery>
{
    public ExportSpnNeedsValidator() => SelectedExportRules.Apply(this);
}

internal static class SpnPaper
{
    public const string Pool = "رصيد الكفالة";

    public static SelectedExport File(IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user) =>
        new(branding, time, user, BeneficiariesPermissions.Sponsorships.Export, SponsorErrors.ExportNotPermitted);

    public static string Period(DateOnly from, DateOnly? to) =>
        to is null ? $"{ArabicFormat.Date(from)} - مفتوحة" : $"{ArabicFormat.Date(from)} - {ArabicFormat.Date(to)}";

    /// <summary>A title and its table, or what to say when it is empty.</summary>
    public static DocBlock[] Section(int number, string title, string empty, PdfColumn[] columns, IEnumerable<IReadOnlyList<string>> rows)
    {
        List<IReadOnlyList<string>> all = [.. rows];
        return [new DocSection(number, title), all.Count == 0 ? new DocText(empty) : new DocTable(columns, all)];
    }
}

internal sealed class ExportSpnSponsorshipsHandler(
    IQueryHandler<GetSpnSponsorshipQuery, SpnSponsorshipDetail> one, IQueryHandler<GetSpnSponsorshipMoneyQuery, SpnSponsorshipMoney> moneyOf,
    IQueryHandler<GetSpnPaymentsQuery, IReadOnlyList<SpnPaymentItem>> paymentsOf,
    IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportSpnSponsorshipsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الكفالات", FamilyDossierModel.Confidential,
        [
            "رقم الكفالة", "الاسم", "النوع", "الحالة", "الكفلاء", "الأسر", "الأسر المستهدفة", "الاحتياجات", "البداية", "النهاية", "المطلوب حتى اليوم",
            "المحصّل", "المتأخر", "المصروف", "المتبقي من المحصّل", "ملاحظات",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportSpnSponsorshipsQuery query, CancellationToken ct = default)
    {
        SelectedExport export = SpnPaper.File(branding, time, user);
        Result<IReadOnlyList<SpnSponsorshipDetail>> read = await export.ReadAsync(query, one, id => new GetSpnSponsorshipQuery(id), ct);
        if (read.IsFailure)
        {
            return Result.Failure<ExportFile>(read.Error);
        }

        var papers = new List<ExportDocument>();
        foreach (SpnSponsorshipDetail d in read.Value!)
        {
            Result<SpnSponsorshipMoney> money = await moneyOf.HandleAsync(new GetSpnSponsorshipMoneyQuery(d.Sponsorship.Id), ct);
            Result<IReadOnlyList<SpnPaymentItem>> payments = await paymentsOf.HandleAsync(
                new GetSpnPaymentsQuery(d.Sponsorship.Id, null, null, null, null, null, null, null, null), ct);
            if (money.IsFailure || payments.IsFailure)
            {
                return Result.Failure<ExportFile>(money.IsFailure ? money.Error : payments.Error);
            }

            papers.Add(Paper(d, money.Value!, payments.Value!));
        }

        return Result.Success(await export.FileAsync(query.Format!, Kind, papers, ct));
    }

    private static ExportDocument Paper(SpnSponsorshipDetail d, SpnSponsorshipMoney m, IReadOnlyList<SpnPaymentItem> payments)
    {
        SpnSponsorshipSummary s = d.Sponsorship;
        decimal required = m.Members.Sum(x => x.Required);
        decimal late = m.Members.Sum(x => x.Late);
        var moneyOf = m.Members.ToDictionary(x => x.MemberId);
        return new ExportDocument("كفالة", s.Number, SelectedExport.Stamp(s.Status),
            [
                SelectedExport.Facts(
                    ("الاسم", s.NameAr), ("النوع", SpnWords.Type(s.Type)), ("الحالة", SpnWords.Sponsorship(s.Status)), ("الصندوق", s.FundNameAr),
                    ("المدة", SpnPaper.Period(s.StartDate, s.EndDate)),
                    ("الأسر", s.TargetFamilies is int target ? $"{s.ActiveFamilies} من {target} مستهدفة" : ArabicFormat.Number(s.ActiveFamilies)),
                    ("الاحتياجات النشطة", ArabicFormat.Number(s.ActiveNeeds)), ("ملاحظات", d.Notes),
                    ("سبب الإغلاق", d.CloseReason), ("أُغلقت في", d.ClosedOn is null ? null : ArabicFormat.Date(d.ClosedOn))),
                new DocCards(
                [
                    ("المطلوب حتى اليوم", ArabicFormat.Money(required), false), ("المحصّل", ArabicFormat.Money(m.Received), false),
                    ("المتأخر", ArabicFormat.Money(late), late > 0), ("دفعات معلقة", ArabicFormat.Money(m.Pending), false),
                    ("المصروف", ArabicFormat.Money(m.Spent), false), ("المتبقي من المحصّل", ArabicFormat.Money(m.Fund.Balance), m.Fund.Balance < 0),
                ]),
                .. SpnPaper.Section(1, "الأعضاء", "لا أعضاء بعد.",
                    [
                        new PdfColumn("الكفيل", 3), new PdfColumn("المشاركة", 1.4f), new PdfColumn("المبلغ", 1.6f), new PdfColumn("المطلوب", 1.6f),
                        new PdfColumn("المدفوع", 1.6f), new PdfColumn("المتأخر", 1.6f), new PdfColumn("مقدمًا", 1.6f), new PdfColumn("الحالة", 1),
                    ],
                    d.Members.Select(x =>
                    {
                        SpnMemberMoney? his = moneyOf.GetValueOrDefault(x.Id);
                        return (IReadOnlyList<string>)
                        [
                            ArabicFormat.Text(x.SupplierNameAr), SpnWords.Share(x.Share),
                            x.CurrentAmount is null ? ArabicFormat.Dash : $"{ArabicFormat.Money(x.CurrentAmount)}{(x.DurationNameAr is null ? "" : $" / {x.DurationNameAr}")}",
                            ArabicFormat.Money(his?.Required), ArabicFormat.Money(his?.Paid), ArabicFormat.Money(his?.Late), ArabicFormat.Money(his?.Advance),
                            SpnWords.Member(x.Status),
                        ];
                    })),
                .. SpnPaper.Section(2, "الاحتياجات المكفولة", "لم يُسند احتياج بعد.",
                    [
                        new PdfColumn("الاحتياج", 2.6f), new PdfColumn("المستفيد", 2.6f), new PdfColumn("الفرد", 1.6f), new PdfColumn("الطبيعة", 1.3f),
                        new PdfColumn("على", 1.8f), new PdfColumn("التكلفة", 1.5f), new PdfColumn("من", 1.4f), new PdfColumn("إلى", 1.4f),
                    ],
                    d.Assignments.Select(a => (IReadOnlyList<string>)
                    [
                        $"{a.NeedNumber}\n{a.TitleAr}", SpnDocs.Who(a.Recipient), ArabicFormat.Text(a.BeneficiaryNameAr), SpnWords.Nature(a.Nature),
                        a.MemberNameAr ?? SpnPaper.Pool, ArabicFormat.Money(a.CurrentAmount), ArabicFormat.Date(a.FromDate), ArabicFormat.Date(a.ToDate),
                    ])),
                .. SpnPaper.Section(3, "الدفعات", "لا دفعات.",
                    [
                        new PdfColumn("الرقم", 1.6f), new PdfColumn("الكفيل", 2.6f), new PdfColumn("المبلغ", 1.6f), new PdfColumn("التاريخ", 1.5f),
                        new PdfColumn("المرجع", 1.8f), new PdfColumn("الحالة", 1.2f),
                    ],
                    payments.Select(p => (IReadOnlyList<string>)
                    [
                        p.Number, ArabicFormat.Text(p.SupplierNameAr), ArabicFormat.Money(p.Amount), ArabicFormat.Date(p.PaidOn), ArabicFormat.Text(p.Reference),
                        SpnWords.Payment(p.Status),
                    ])),
            ],
            [
                s.Number, s.NameAr, SpnWords.Type(s.Type), SpnWords.Sponsorship(s.Status), s.SponsorsAr ?? "", SelectedExport.Cell(s.ActiveFamilies),
                SelectedExport.Cell(s.TargetFamilies), SelectedExport.Cell(s.ActiveNeeds), SelectedExport.Cell(s.StartDate), SelectedExport.Cell(s.EndDate),
                SelectedExport.Cell(required), SelectedExport.Cell(m.Received), SelectedExport.Cell(late), SelectedExport.Cell(m.Spent),
                SelectedExport.Cell(m.Fund.Balance), d.Notes ?? "",
            ]);
    }
}

internal sealed class ExportSpnOrdersHandler(
    IQueryHandler<GetSpnOrderQuery, SpnOrderDetail> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportSpnOrdersQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "أوامر الصرف", FamilyDossierModel.Confidential,
        [
            "رقم الأمر", "رقم الكفالة", "الكفالة", "الصندوق", "النوع", "الإجمالي", "البنود", "المؤكَّد", "أُعدّ في", "نُفّذ في", "الحالة", "المالية",
            "سبب الإلغاء", "ملاحظات",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportSpnOrdersQuery query, CancellationToken ct = default)
    {
        SelectedExport export = SpnPaper.File(branding, time, user);
        Result<IReadOnlyList<SpnOrderDetail>> read = await export.ReadAsync(query, one, id => new GetSpnOrderQuery(id), ct);
        return read.IsFailure
            ? Result.Failure<ExportFile>(read.Error)
            : Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(Paper)], ct));
    }

    private static ExportDocument Paper(SpnOrderDetail d)
    {
        SpnOrderSummary o = d.Order;
        return new ExportDocument("أمر صرف", o.Number, SelectedExport.Stamp(o.Status),
            [
                SelectedExport.Facts(
                    ("الكفالة", $"{o.SponsorshipNumber} - {o.SponsorshipNameAr}"), ("الصندوق", o.FundNameAr), ("النوع", SpnWords.Nature(o.Kind)),
                    ("الإجمالي", ArabicFormat.Money(o.Total)), ("الحالة", SpnWords.Order(o.Status)), ("المالية", SpnWords.Finance(o.FinanceState)),
                    ("البنود", $"{o.LineCount} - مؤكَّد {o.ConfirmedCount}"), ("أُعدّ في", ArabicFormat.Instant(o.CreatedAtUtc)),
                    ("اعتُمد في", o.ApprovedAtUtc is null ? null : ArabicFormat.Instant(o.ApprovedAtUtc)),
                    ("نُفّذ في", o.ExecutedAtUtc is null ? null : ArabicFormat.Instant(o.ExecutedAtUtc)),
                    ("رصيد الصندوق عند التنفيذ", d.FundBalanceAtExecution is null ? null : ArabicFormat.Money(d.FundBalanceAtExecution)),
                    ("سبب الإلغاء", o.CancelReason), ("ملاحظات", d.Notes)),
                .. SpnPaper.Section(1, "البنود", "لا بنود.",
                    [
                        new PdfColumn("الاحتياج", 2.4f), new PdfColumn("المستفيد", 2.6f), new PdfColumn("الاستحقاق", 1.4f), new PdfColumn("المبلغ / الكمية", 2),
                        new PdfColumn("التمويل", 1.8f), new PdfColumn("إذن الصرف", 1.6f), new PdfColumn("الاستلام", 1.8f),
                    ],
                    d.Lines.Select(l => (IReadOnlyList<string>)
                    [
                        $"{l.NeedNumber ?? ArabicFormat.Dash}\n{ArabicFormat.Text(l.NeedTitleAr)}",
                        Lines(SpnDocs.Who(l.Recipient), l.BeneficiaryNameAr), ArabicFormat.Date(l.DueDate),
                        l.Quantity is null
                            ? ArabicFormat.Money(l.Amount)
                            : Lines($"{ArabicFormat.Number(l.Quantity)} {l.ItemNameAr}".TrimEnd(), ArabicFormat.Money(l.Amount), l.WarehouseNameAr),
                        Lines(SpnWords.Funding(l.FundedBy), l.MemberNameAr),
                        l.IssueNumber is null ? ArabicFormat.Dash : Lines(l.IssueNumber, SpnWords.Issue(l.IssueStatus)),
                        Lines(SpnWords.Delivery(l.Delivery), l.DeliveryNote),
                    ])),
                SelectedExport.Signatures("أعدّه", "المستلم", "المدير المالي"),
            ],
            [
                o.Number, o.SponsorshipNumber, o.SponsorshipNameAr, o.FundNameAr ?? "", SpnWords.Nature(o.Kind), SelectedExport.Cell(o.Total),
                SelectedExport.Cell(o.LineCount), SelectedExport.Cell(o.ConfirmedCount), SelectedExport.Cell(Day(o.CreatedAtUtc)),
                SelectedExport.Cell(Day(o.ExecutedAtUtc)), SpnWords.Order(o.Status), SpnWords.Finance(o.FinanceState) ?? "", o.CancelReason ?? "", d.Notes ?? "",
            ]);
    }

    private static string Lines(params string?[] parts) => string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static DateOnly? Day(DateTime? utc) => utc is DateTime t ? DateOnly.FromDateTime(OrganizationCalendar.ToLocalTime(t)) : null;
}

internal sealed class ExportSpnPaymentsHandler(
    IQueryHandler<GetSpnPaymentQuery, SpnPaymentItem> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportSpnPaymentsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "دفعات الكفالات", FamilyDossierModel.Confidential,
        ["رقم الدفعة", "الكفيل", "رقم الكفالة", "الكفالة", "الصندوق", "المبلغ", "تاريخ الدفع", "المرجع", "الحالة", "المالية", "ملاحظة القرار", "ملاحظات"]);

    public async Task<Result<ExportFile>> HandleAsync(ExportSpnPaymentsQuery query, CancellationToken ct = default)
    {
        SelectedExport export = SpnPaper.File(branding, time, user);
        Result<IReadOnlyList<SpnPaymentItem>> read = await export.ReadAsync(query, one, id => new GetSpnPaymentQuery(id), ct);
        return read.IsFailure
            ? Result.Failure<ExportFile>(read.Error)
            : Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(Paper)], ct));
    }

    private static ExportDocument Paper(SpnPaymentItem p) => new("دفعة كفالة", p.Number, SelectedExport.Stamp(p.Status),
        [
            SelectedExport.Facts(
                ("الكفيل", p.SupplierNameAr), ("الكفالة", $"{p.SponsorshipNumber} - {p.SponsorshipNameAr}"), ("الصندوق", p.FundNameAr),
                ("المبلغ", ArabicFormat.Money(p.Amount)), ("تاريخ الدفع", ArabicFormat.Date(p.PaidOn)),
                ("المرجع", p.Reference is null ? null : ArabicFormat.Ltr(p.Reference)), ("الحالة", SpnWords.Payment(p.Status)),
                ("المالية", SpnWords.Finance(p.FinanceState)), ("ملاحظة القرار", p.DecisionNote), ("ملاحظات", p.Notes)),
            SelectedExport.Signatures("الكفيل", "المستلم"),
        ],
        [
            p.Number, p.SupplierNameAr ?? "", p.SponsorshipNumber, p.SponsorshipNameAr, p.FundNameAr ?? "", SelectedExport.Cell(p.Amount),
            SelectedExport.Cell(p.PaidOn), p.Reference ?? "", SpnWords.Payment(p.Status), SpnWords.Finance(p.FinanceState) ?? "", p.DecisionNote ?? "", p.Notes ?? "",
        ]);
}

internal sealed class ExportSpnNeedsHandler(
    IQueryHandler<GetSpnNeedQuery, SpnNeedDetail> one, IOrganizationBrandingSource branding, TimeProvider time, ICurrentUser user)
    : IQueryHandler<ExportSpnNeedsQuery, ExportFile>
{
    private static readonly ExportKind Kind = new(
        "الاحتياجات المكفولة", FamilyDossierModel.Confidential,
        [
            "رقم الاحتياج", "العنوان", "رقم المستفيد", "المستفيد", "الفرد", "النوع", "الطبيعة", "الاستحقاق", "حتى", "الكمية", "التكلفة", "البديل النقدي",
            "رقم الكفالة", "الكفالة", "الحالة",
        ]);

    public async Task<Result<ExportFile>> HandleAsync(ExportSpnNeedsQuery query, CancellationToken ct = default)
    {
        SelectedExport export = SpnPaper.File(branding, time, user);
        Result<IReadOnlyList<SpnNeedDetail>> read = await export.ReadAsync(query, one, id => new GetSpnNeedQuery(id), ct);
        return read.IsFailure
            ? Result.Failure<ExportFile>(read.Error)
            : Result.Success(await export.FileAsync(query.Format!, Kind, [.. read.Value!.Select(Paper)], ct));
    }

    private static ExportDocument Paper(SpnNeedDetail d)
    {
        SpnNeedSummary n = d.Need;
        string kind = $"{SpnWords.NeedKind(n.Kind)}{(n.DurationNameAr is null ? "" : $" - كل {n.DurationNameAr}")}";
        return new ExportDocument("احتياج مكفول", n.Number, SelectedExport.Stamp(n.Status),
            [
                SelectedExport.Facts(
                    ("العنوان", n.TitleAr), ("المستفيد", SpnDocs.Who(n.Recipient)),
                    ("الفرد", n.FamilyId is null ? null : n.BeneficiaryNameAr ?? "الأسرة كلها"), ("النوع", kind),
                    ("الطبيعة", n.Nature == "Goods" ? $"{SpnWords.Nature(n.Nature)} - {SpnWords.PriceSource(d.PriceSource)}" : SpnWords.Nature(n.Nature)),
                    ("الاستحقاق", n.EndDate is null ? ArabicFormat.Date(n.DueDate) : SpnPaper.Period(n.DueDate, n.EndDate)),
                    ("التكلفة الحالية", ArabicFormat.Money(n.CurrentAmount)), ("الكمية", n.Quantity is null ? null : ArabicFormat.Number(n.Quantity)),
                    ("البديل النقدي", n.CashAlternativeAmount is null ? null : ArabicFormat.Money(n.CashAlternativeAmount)),
                    ("الكفالة", n.SponsorshipNumber is null ? "لم يُكفل بعد" : $"{n.SponsorshipNumber} - {n.SponsorshipNameAr}"),
                    ("الحالة", SpnWords.Need(n.Status)), ("ملاحظات", d.Notes), ("سبب الإنهاء", d.EndReason),
                    ("انتهى في", d.EndedOn is null ? null : ArabicFormat.Date(d.EndedOn))),
                .. SpnPaper.Section(1, "التكاليف", "لا تكاليف.",
                    [
                        new PdfColumn("النوع", 1.6f), new PdfColumn("الكمية", 1), new PdfColumn("سعر الوحدة", 1.5f), new PdfColumn("المبلغ", 1.5f),
                        new PdfColumn("من", 1.4f), new PdfColumn("الحالة", 1), new PdfColumn("السبب", 2.4f),
                    ],
                    d.Costs.Select(c => (IReadOnlyList<string>)
                    [
                        SpnWords.CostKind(c.Kind), ArabicFormat.Number(c.Quantity), ArabicFormat.Money(c.UnitPrice), ArabicFormat.Money(c.Amount),
                        ArabicFormat.Date(c.EffectiveFrom), SpnWords.Cost(c.Status), ArabicFormat.Text(c.DecisionNote ?? c.Reason),
                    ])),
                .. SpnPaper.Section(2, "الكفالات المسندة", "لم يُسند لكفالة بعد.",
                    [
                        new PdfColumn("الكفالة", 1.6f), new PdfColumn("الكفيل", 3), new PdfColumn("من", 1.4f), new PdfColumn("إلى", 1.4f), new PdfColumn("الحالة", 1),
                    ],
                    d.Assignments.Select(a => (IReadOnlyList<string>)
                        [a.SponsorshipNumber, a.MemberNameAr ?? SpnPaper.Pool, ArabicFormat.Date(a.FromDate), ArabicFormat.Date(a.ToDate), SpnWords.Member(a.Status)])),
            ],
            [
                n.Number, n.TitleAr, n.Recipient.Number ?? "", n.Recipient.NameAr ?? "", n.BeneficiaryNameAr ?? "", kind, SpnWords.Nature(n.Nature),
                SelectedExport.Cell(n.DueDate), SelectedExport.Cell(n.EndDate), SelectedExport.Cell(n.Quantity), SelectedExport.Cell(n.CurrentAmount),
                SelectedExport.Cell(n.CashAlternativeAmount), n.SponsorshipNumber ?? "", n.SponsorshipNameAr ?? "", SpnWords.Need(n.Status),
            ]);
    }
}
