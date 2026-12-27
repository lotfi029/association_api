using System.Globalization;
using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Domain.Categories;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
using Finance.Domain.Parties;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>
/// INT-1: the money a sponsorship moves reaches the ledger. A confirmed sponsor payment becomes a Draft income («كفالات») and
/// an executed cash order a Draft expense («صرف كفالات»), both on the sponsorship's fund, with no account - the accountant
/// picks it and submits («ترحيل»); amount and fund stay as the sponsorship set them (<c>Finance.SponsorshipDocumentLocked</c>).
/// <para>
/// <b>Never throws for a business reason</b> (K0): a missing fund falls back to the General system fund, an inactive fund or
/// category is recorded with <c>NeedsReview</c>. <b>Idempotent</b>: the inbox dedupes the event id, an existing
/// <c>SourceSponsorshipDocumentId</c> makes a replay a no-op, and <c>UX_FinancialTransactions_SourceSponsorshipDocumentId</c>
/// is the backstop. No backfill: payments and orders finished before this release stay out of the ledger.
/// </para>
/// <para><b>AMS0002-exempt, per-method</b>: system-authored reactions to a Beneficiaries event - no caller to scope by
/// (the <c>VendorReceiptConfirmedHandler</c> precedent). Listed in CLAUDE.md.</para>
/// </summary>
internal static class SponsorshipMoney
{
#pragma warning disable AMS0002 // system-authored reaction to a Beneficiaries event - see class doc comment
    public static async Task<FinancialTransaction?> RecordAsync(
        FinanceDbContext db, TransactionType type, Guid sourceId, Guid fundId, decimal amount, DateOnly date,
        Guid? supplierId, Guid? familyId, string reference, string notes, string? extraReason, CancellationToken ct,
        Guid? sponsorshipId = null, IReadOnlyList<SponsorOrderCharge>? charges = null, IReadOnlyList<SponsorOrderPayee>? payees = null)
    {
        FinancialTransaction? existing = await db.FinancialTransactions.FirstOrDefaultAsync(t => t.SourceSponsorshipDocumentId == sourceId, ct);
        if (existing is not null)
        {
            return existing;
        }

        List<string> reasons = [];
        Fund? fund = await db.Funds.FirstOrDefaultAsync(f => f.Id == fundId, ct);
        if (fund is null)
        {
            reasons.Add("صندوق الكفالة غير موجود - سُجِّل على الصندوق العام");
            fund = await db.Funds.Where(f => f.IsSystem && f.Kind == FundKind.General).OrderBy(f => f.CreatedAtUtc).FirstOrDefaultAsync(ct);
            if (fund is null)
            {
                // The General fund is seeded on every boot (FinanceSeeder); nothing to record against without one.
                return null;
            }
        }

        if (!fund.IsActive)
        {
            reasons.Add(FinancialTransaction.FundInactiveReason);
        }

        string code = type == TransactionType.Income ? TransactionCategory.SystemCodes.Sponsorships : TransactionCategory.SystemCodes.SponsorshipPayouts;
        TransactionCategory? category = await db.TransactionCategories.FirstOrDefaultAsync(c => c.Code == code, ct);
        if (category is null || !category.IsActive)
        {
            reasons.Add("تصنيف الكفالات غير موجود أو غير نشط");
        }

        if (amount > FinancialTransaction.MaxAmount)
        {
            reasons.Add($"المبلغ {amount.ToString("0.00", CultureInfo.InvariantCulture)} يتجاوز الحد الأقصى للحركة");
        }

        if (extraReason is not null)
        {
            reasons.Add(extraReason);
        }

        if (amount <= 0)
        {
            return null;
        }

        string number = type == TransactionType.Income
            ? await DocumentNumbering.NextAsync(db, "inc", "INC", ct)
            : await DocumentNumbering.NextAsync(db, "exp", "EXP", ct);
        decimal recorded = Math.Min(amount, FinancialTransaction.MaxAmount);
        FinancialTransaction doc = FinancialTransaction.NewSponsorshipDraft(
            type, number, date, recorded, fund.Id, fund.Kind,
            category?.IsActive == true ? category.Id : null, sourceId,
            sourceSupplierId: type == TransactionType.Income ? supplierId : null,
            payeeSupplierId: type == TransactionType.Expense ? supplierId : null,
            payeeFamilyId: type == TransactionType.Expense ? familyId : null,
            partyText: null, reference, notes, reasons.Count == 0 ? null : string.Join("؛ ", reasons)).ValueOrThrow();
        db.FinancialTransactions.Add(doc);

        // PTY: a sponsor payment goes into the sponsor's pocket for this sponsorship in this fund once it is posted.
        if (type == TransactionType.Income && supplierId is { } sponsor)
        {
            db.TransactionPartyLines.Add(TransactionPartyLine.Create(
                doc.Id, PartyType.Sponsor, sponsor, fund.Id, sponsorshipId, PartyDirection.In, recorded, PartyLedgerKind.Payment,
                null, null, null, null).ValueOrThrow());
        }

        // The families an order pays, each with its own amount: always, whatever the charges, the fund or the cap. An event
        // that names one family but no lines gives it the whole amount.
        if (type == TransactionType.Expense)
        {
            IEnumerable<(Guid FamilyId, decimal Amount, Guid? OrderLineId)> paid = payees is { Count: > 0 }
                ? payees.Where(p => p.Amount > 0).Select(p => (p.FamilyId, p.Amount, (Guid?)p.OrderLineId))
                : familyId is Guid only ? [(only, recorded, null)] : [];
            foreach ((Guid family, decimal share, Guid? orderLineId) in paid)
            {
                db.TransactionFamilies.Add(TransactionFamily.Create(doc.Id, family, share, orderLineId).ValueOrThrow());
            }
        }

        // PTY phase 2: an executed order names who paid each line - the sponsors' pockets (Spending) and, phase 3, the
        // association (ChargedForOther) - and which family received it (the family's statement). Lines are written only when
        // they describe this very document: the sponsorship's own fund and the whole amount (no fallback, no cap); otherwise
        // the posting leaves the money to the association's account, as before party accounts.
        if (type == TransactionType.Expense && charges is { Count: > 0 } && fund.Id == fundId && recorded == amount
            && charges.Sum(c => c.Amount) == amount)
        {
            var familyOf = (payees ?? []).ToDictionary(p => p.OrderLineId, p => p.FamilyId);
            foreach (SponsorOrderCharge charge in charges.Where(c => c.Amount > 0))
            {
                Guid? forFamily = familyOf.TryGetValue(charge.OrderLineId, out Guid f) ? f : null;
                db.TransactionPartyLines.Add(TransactionPartyLine.Create(
                    doc.Id, charge.SupplierId is null ? PartyType.Association : PartyType.Sponsor, charge.SupplierId, fund.Id,
                    charge.SupplierId is null ? null : charge.SponsorshipId, PartyDirection.Out, charge.Amount,
                    charge.SupplierId is null ? PartyLedgerKind.ChargedForOther : PartyLedgerKind.Spending,
                    forFamily is null ? null : PartyType.Family, forFamily, sourceId, charge.OrderLineId).ValueOrThrow());
            }

            foreach (SponsorOrderPayee payee in (payees ?? []).Where(p => p.Amount > 0))
            {
                db.TransactionPartyLines.Add(TransactionPartyLine.Create(
                    doc.Id, PartyType.Family, payee.FamilyId, fund.Id, null, PartyDirection.In, payee.Amount, PartyLedgerKind.Received,
                    null, null, sourceId, payee.OrderLineId).ValueOrThrow());
            }
        }

        await db.SaveChangesAsync(ct);
        return doc;
    }
#pragma warning restore AMS0002

    /// <summary>The Draft income of a confirmed sponsor payment (or the one already recorded for it).</summary>
    public static Task<FinancialTransaction?> ForPaymentAsync(FinanceDbContext db, SponsorPaymentConfirmed e, CancellationToken ct) =>
        RecordAsync(
            db, TransactionType.Income, e.PaymentId, e.FundId, e.Amount, e.PaidOn, e.SponsorSupplierId, null,
            e.PaymentNumber, $"دفعة كفالة {e.PaymentNumber} - {e.SponsorshipNumber}", null, ct, e.SponsorshipId);

    /// <summary>The Draft expense of an executed cash order (or the one already recorded for it).</summary>
    public static Task<FinancialTransaction?> ForOrderAsync(FinanceDbContext db, SponsorOrderExecuted e, CancellationToken ct) =>
        RecordAsync(
            db, TransactionType.Expense, e.OrderId, e.FundId, e.Total, e.Date, e.PayeeSupplierId, e.PayeeFamilyId,
            e.OrderNumber,
            $"صرف كفالة {e.OrderNumber} - {e.SponsorshipNumber} ({e.LineCount.ToString(CultureInfo.InvariantCulture)} بند)",
            null, ct, e.SponsorshipId, e.Charges, e.Payees);
}

/// <summary>INT-1: a sponsor payment was confirmed («تأكيد») - a Draft income on the sponsorship's fund. See <see cref="SponsorshipMoney"/>.</summary>
internal sealed class SponsorPaymentConfirmedHandler(FinanceDbContext db) : IIntegrationEventHandler<SponsorPaymentConfirmed>
{
    public Task HandleAsync(SponsorPaymentConfirmed @event, CancellationToken ct) => SponsorshipMoney.ForPaymentAsync(db, @event, ct);
}

/// <summary>INT-1: a sponsorship's cash order was executed («تنفيذ») - a Draft expense on the sponsorship's fund. One payee is
/// named when every line goes to the same family or sponsor; otherwise the notes say how many lines it covers. See
/// <see cref="SponsorshipMoney"/>.</summary>
internal sealed class SponsorOrderExecutedHandler(FinanceDbContext db) : IIntegrationEventHandler<SponsorOrderExecuted>
{
    public Task HandleAsync(SponsorOrderExecuted @event, CancellationToken ct) => SponsorshipMoney.ForOrderAsync(db, @event, ct);
}
