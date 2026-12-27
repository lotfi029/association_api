using System.Globalization;
using BuildingBlocks;
using Finance.Application.Features.Lookups;
using Finance.Application.Features.Transactions;
using Finance.Contracts;
using Finance.Contracts.Entries;
using Finance.Domain.Categories;
using Finance.Domain.Entries;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Settings;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Finance.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Entries;

/// <summary>An entry's input once its template has fixed the places, the categories, the party and the fund.</summary>
internal sealed record ResolvedEntry(
    EntryTemplate Template, EntryPlace From, EntryPlace To, Guid? FromCategoryId, Guid? ToCategoryId, Guid? PartySupplierId, string? PartyText,
    Guid FundId, Guid? RelatedTransactionId, Guid? SourceEntryId);

/// <summary>The row lock of a simple entry (R2's "reader after lock" rule for entries). Several entries are locked in one
/// statement, by id - an entry and its mirror's original, or an E5 and its source.</summary>
internal static class EntryLock
{
    public static Task LockAsync(FinanceDbContext db, IReadOnlyCollection<Guid> entryIds, CancellationToken ct)
    {
        Guid[] ids = [.. entryIds.Distinct().OrderBy(i => i)];
        return db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"SimpleEntries\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);
    }
}

/// <summary>
/// Rev. 2 §3.4 / SR-6: the one place an entry's template is turned into its places and checked - at create, edit, submit
/// and approval alike, and by the preview sentence.
/// <list type="bullet">
/// <item>E1 Bill: WeOwe(party) → ExpenseType; E2 OwedToUs: IncomeType → OwedToUs(party);</item>
/// <item>E3 Retype: (old type) → (new type) of an approved income/expense of a normal category - never a reserved or
/// system category on either side (R8) - in its fund, for no more than what is left of it;</item>
/// <item>E4 Opening: Opening → WeOwe / OwedToUs / Assets / Loans, or WeOwe → Opening, dated on or before
/// <c>Finance.Entries.OpeningBalancesUntil</c>;</item>
/// <item>E5 Forgive: an approved OwedToUs entry (its party, its fund, enough still open) → «إعفاءات وديون معدومة»; a loan's
/// write-off is not an entry any more (association_docs#140), one that waits from before is only posted or cancelled;</item>
/// <item>E6 Free: any two places but the same place with the same category; E7 is payroll's only.</item>
/// </list>
/// A category on an ExpenseType / IncomeType place must be active, of that direction and fit the fund, and never reserved
/// or of a system-only kind (D-1, R8).
/// </summary>
internal static class EntryRules
{
    private static readonly EntryPlace[] OpeningSides = [EntryPlace.WeOwe, EntryPlace.OwedToUs];

    /// <summary>R2-FIX-1 (I-3): places no register reads from an entry. Opening assets are entered as assets (source
    /// Opening) and existing loans as opening loans (<c>POST /loans/opening</c>); <c>Loans</c> stays the system from-place of
    /// the loan write-off only.</summary>
    private static bool IsSystemPlace(EntryPlace place) => place is EntryPlace.Assets or EntryPlace.Loans;

    public static async Task<Result<ResolvedEntry>> ResolveAsync(
        FinanceDbContext db, IFundContext fundContext, ICurrentUser user, EntryInput input, Guid? selfId, bool forLoanWriteOff, CancellationToken ct, bool skipPermission = false)
    {
        if (!EnumInput.TryParseDefined(input.Template, out EntryTemplate template))
        {
            return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
        }

        if (template == EntryTemplate.Payroll
            || template is EntryTemplate.Forgive or EntryTemplate.Free && !forLoanWriteOff && !skipPermission && !user.HasPermission(FinancePermissions.Entries.Free))
        {
            return Result.Failure<ResolvedEntry>(EntryErrors.NotPermitted);
        }

        ResolvedEntry r;
        switch (template)
        {
            case EntryTemplate.Bill:
                r = new(template, EntryPlace.WeOwe, EntryPlace.ExpenseType, null, input.ToCategoryId, input.PartySupplierId, input.PartyText, input.FundId, null, null);
                break;
            case EntryTemplate.OwedToUs:
                r = new(template, EntryPlace.IncomeType, EntryPlace.OwedToUs, input.FromCategoryId, null, input.PartySupplierId, input.PartyText, input.FundId, null, null);
                break;
            case EntryTemplate.Retype:
                {
                    var doc = await db.FinancialTransactions.AsNoTracking().ApplyFundScope(fundContext)
                        .Where(t => t.Id == input.RelatedTransactionId)
                        .Select(t => new { t.Type, t.Status, t.ReversedByTransactionId, t.CategoryId, t.FundId, t.Amount })
                        .FirstOrDefaultAsync(ct);
                    if (doc is null || doc.Status != TransactionStatus.Approved || doc.ReversedByTransactionId is not null
                        || doc.Type is not (TransactionType.Income or TransactionType.Expense) || doc.CategoryId is null)
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.RelatedInvalid);
                    }

                    TransactionCategory old = await db.TransactionCategories.AsNoTracking().FirstAsync(c => c.Id == doc.CategoryId, ct);
                    if (TransactionRules.ReservedCodes.Contains(old.Code))
                    {
                        return Result.Failure<ResolvedEntry>(TransactionErrors.CategoryReserved);
                    }

                    if (old.Kind is not CategoryKind.Normal and not CategoryKind.AssetPurchase)
                    {
                        return Result.Failure<ResolvedEntry>(FinanceErrors.SystemCategory);
                    }

                    EntryPlace place = doc.Type == TransactionType.Expense ? EntryPlace.ExpenseType : EntryPlace.IncomeType;
                    decimal used = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext)
                        .Where(e => e.RelatedTransactionId == input.RelatedTransactionId && e.Template == EntryTemplate.Retype && e.Id != selfId
                            && e.ReversalOfId == null && (e.Status == EntryStatus.Approved || e.Status == EntryStatus.Pending))
                        .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
                    if (input.Amount > doc.Amount - used)
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.RetypeExceedsOriginal);
                    }

                    r = new(template, place, place, doc.CategoryId, input.ToCategoryId, null, null, doc.FundId, input.RelatedTransactionId, null);
                    break;
                }

            case EntryTemplate.Opening:
                {
                    if (!Place(input.FromPlace, out EntryPlace from) || !Place(input.ToPlace, out EntryPlace to))
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
                    }

                    if (IsSystemPlace(from) || IsSystemPlace(to))
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.SystemPlaceNotAllowed);
                    }

                    if (!(from == EntryPlace.Opening && OpeningSides.Contains(to) || from == EntryPlace.WeOwe && to == EntryPlace.Opening))
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
                    }

                    DateOnly? until = await FinanceSettingsReader.GetDateAsync(db, FinanceSettingKeys.EntriesOpeningBalancesUntil, ct);
                    if (until is null || input.Date > until)
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.OpeningClosed);
                    }

                    r = new(template, from, to, null, null, input.PartySupplierId, input.PartyText, input.FundId, null, null);
                    break;
                }

            case EntryTemplate.Forgive when forLoanWriteOff:
                r = new(template, EntryPlace.Loans, EntryPlace.ExpenseType, null, await WriteOffCategoryAsync(db, ct), null, input.PartyText, input.FundId, null, null);
                break;

            case EntryTemplate.Forgive:
                {
                    SimpleEntry? source = await db.SimpleEntries.AsNoTracking().ApplyFundScope(fundContext).FirstOrDefaultAsync(e => e.Id == input.SourceEntryId, ct);
                    if (source is null || source.Status != EntryStatus.Approved || source.ToPlace != EntryPlace.OwedToUs || source.OpenAmount is null)
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.SourceInvalid);
                    }

                    if (input.Amount > source.OpenAmount)
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.OverSettled);
                    }

                    r = new(template, EntryPlace.OwedToUs, EntryPlace.ExpenseType, null, await WriteOffCategoryAsync(db, ct), source.PartySupplierId, source.PartyText,
                        source.FundId, null, source.Id);
                    break;
                }

            case EntryTemplate.Free:
                {
                    if (!Place(input.FromPlace, out EntryPlace from) || !Place(input.ToPlace, out EntryPlace to))
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
                    }

                    if (IsSystemPlace(from) || IsSystemPlace(to))
                    {
                        return Result.Failure<ResolvedEntry>(EntryErrors.SystemPlaceNotAllowed);
                    }

                    r = new(template, from, to, input.FromCategoryId, input.ToCategoryId, input.PartySupplierId, input.PartyText, input.FundId, null, null);
                    break;
                }

            default:
                return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
        }

        // The places' own requirements: a category on a type place (and none elsewhere), a party on WeOwe / OwedToUs.
        r = r with
        {
            FromCategoryId = IsType(r.From) ? r.FromCategoryId : null,
            ToCategoryId = IsType(r.To) ? r.ToCategoryId : null,
        };
        if (r.From == r.To && r.FromCategoryId == r.ToCategoryId)
        {
            return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
        }

        bool needsParty = r.From is EntryPlace.WeOwe or EntryPlace.OwedToUs || r.To is EntryPlace.WeOwe or EntryPlace.OwedToUs;
        if (needsParty && r.PartySupplierId is null && string.IsNullOrWhiteSpace(r.PartyText))
        {
            return Result.Failure<ResolvedEntry>(EntryErrors.InvalidPlaces);
        }

        if (!needsParty && !forLoanWriteOff)
        {
            r = r with { PartySupplierId = null, PartyText = null };
        }

        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, r.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ResolvedEntry>(scope.Error);
        }

        var fund = await db.Funds.AsNoTracking().Where(f => f.Id == r.FundId).Select(f => new { f.Kind, f.IsActive }).FirstAsync(ct);
        if (!fund.IsActive)
        {
            return Result.Failure<ResolvedEntry>(FinanceErrors.FundInactive);
        }

        foreach ((EntryPlace place, Guid? categoryId) in new[] { (r.From, r.FromCategoryId), (r.To, r.ToCategoryId) })
        {
            if (!IsType(place))
            {
                continue;
            }

            if (categoryId is not Guid id)
            {
                return Result.Failure<ResolvedEntry>(EntryErrors.CategoryMismatch);
            }

            TransactionCategory? category = await db.TransactionCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
            CategoryDirection direction = place == EntryPlace.ExpenseType ? CategoryDirection.Expense : CategoryDirection.Income;
            if (category is null || !category.IsActive || category.Direction != direction || !CategoryRules.Fits(category.AppliesTo, fund.Kind))
            {
                return Result.Failure<ResolvedEntry>(EntryErrors.CategoryMismatch);
            }

            bool systemWriteOff = category.Code == TransactionCategory.SystemCodes.WriteOff && template == EntryTemplate.Forgive;
            bool retypeSource = template == EntryTemplate.Retype && categoryId == r.FromCategoryId;
            if (!systemWriteOff && !retypeSource && TransactionRules.ReservedCodes.Contains(category.Code))
            {
                return Result.Failure<ResolvedEntry>(TransactionErrors.CategoryReserved);
            }

            if (!retypeSource && TransactionRules.SystemOnlyKinds.Contains(category.Kind))
            {
                return Result.Failure<ResolvedEntry>(FinanceErrors.SystemCategory);
            }
        }

        return Result.Success(r);
    }

    /// <summary>D-R2-14: no future date, and after the latest approved reconciliation of any account that holds the fund's money (409
    /// <c>Finance.PeriodReconciled</c>) - an entry has no account, so the latest of those locks it.</summary>
#pragma warning disable AMS0002 // the caller's fund is checked by its own handler; the date lock holds whoever made the count
    public static async Task<Result> DateRuleAsync(FinanceDbContext db, TimeProvider timeProvider, Guid fundId, DateOnly date, CancellationToken ct)
    {
        if (date > OrganizationCalendar.Today(timeProvider))
        {
            return Result.Failure(FinanceErrors.FutureDate);
        }

        DateOnly? locked = await db.Reconciliations.AsNoTracking()
            .Where(r => r.Status == ReconciliationStatus.Approved && db.MoneyLedger.Any(e => e.AccountId == r.AccountId && e.FundId == fundId))
            .MaxAsync(r => (DateOnly?)r.AsOfDate, ct);
        return locked is DateOnly d && date <= d ? Result.Failure(TransactionErrors.PeriodReconciled) : Result.Success();
    }
#pragma warning restore AMS0002

    /// <summary>E4, E5 (not a loan's write-off, D-4) and E6 need an attachment before submit.</summary>
    public static bool NeedsAttachment(SimpleEntry e) =>
        e.ReversalOfId is null && (e.Template is EntryTemplate.Opening or EntryTemplate.Free || e.Template == EntryTemplate.Forgive && e.LoanId is null);

    public static async Task<Guid> WriteOffCategoryAsync(FinanceDbContext db, CancellationToken ct) =>
        await db.TransactionCategories.Where(c => c.Code == TransactionCategory.SystemCodes.WriteOff).Select(c => c.Id).FirstAsync(ct);

    private static bool IsType(EntryPlace place) => place is EntryPlace.ExpenseType or EntryPlace.IncomeType;

    private static bool Place(string? value, out EntryPlace place) => EnumInput.TryParseDefined(value, out place);

    // ---------------- SR-6.5: the effect sentence ----------------

    /// <summary>
    /// What each place will look like after approval, in plain Arabic, e.g. «ستزيد مصروفات «كهرباء ومياه» في صندوق الخير
    /// العام بمبلغ 3,250.00، وستزيد المستحقات علينا لشركة الكهرباء بمبلغ 3,250.00. لن تتغير أي خزينة أو بنك.». The value
    /// leaves the «from» place and enters the «to» place: the to side is the one that grows for an expense, owed-to-us,
    /// asset or loan place; the from side grows for an income or we-owe place.
    /// </summary>
    public static async Task<string> SentenceAsync(
        FinanceDbContext db, ISupplierDirectory suppliers, EntryPlace from, EntryPlace to, Guid? fromCategoryId, Guid? toCategoryId,
        Guid? partySupplierId, string? partyText, Guid fundId, decimal amount, CancellationToken ct)
    {
        Guid[] categoryIds = [.. new[] { fromCategoryId, toCategoryId }.OfType<Guid>()];
        Dictionary<Guid, string> categories = await db.TransactionCategories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.NameAr, ct);
        string fund = await db.Funds.AsNoTracking().Where(f => f.Id == fundId).Select(f => f.NameAr).FirstOrDefaultAsync(ct) ?? "";
        string party = partyText ?? "";
        if (partySupplierId is Guid sid)
        {
            party = (await suppliers.GetAsync([sid], ct)).FirstOrDefault()?.NameAr ?? party;
        }

        string? Name(Guid? id) => id is Guid c && categories.TryGetValue(c, out string? n) ? n : null;
        return Sentence(from, to, Name(fromCategoryId), Name(toCategoryId), party, fund, amount);
    }

    /// <summary>The sentence from already-resolved names - the register builds it per row from its batched lookups.</summary>
    public static string Sentence(EntryPlace from, EntryPlace to, string? fromCategory, string? toCategory, string party, string fund, decimal amount)
    {
        string money = amount.ToString("N2", CultureInfo.InvariantCulture);
        string Effect(EntryPlace place, string? categoryName, bool isTo)
        {
            string cat = categoryName is null ? "" : $"«{categoryName}»";
            bool grows = place is EntryPlace.ExpenseType or EntryPlace.OwedToUs or EntryPlace.Assets or EntryPlace.Loans ? isTo : !isTo;
            string verb = grows ? "ستزيد" : "ستقل";
            return place switch
            {
                EntryPlace.ExpenseType => $"{verb} مصروفات {cat} في {fund} بمبلغ {money}",
                EntryPlace.IncomeType => $"{verb} إيرادات {cat} في {fund} بمبلغ {money}",
                EntryPlace.WeOwe => $"{verb} المستحقات علينا{(party.Length > 0 ? " ل" + party : "")} بمبلغ {money}",
                EntryPlace.OwedToUs => $"{verb} المستحقات لنا{(party.Length > 0 ? " على " + party : "")} بمبلغ {money}",
                EntryPlace.Assets => $"{verb} قيمة الأصول الثابتة في {fund} بمبلغ {money}",
                EntryPlace.Loans => $"{verb} القروض لدى المستفيدين في {fund} بمبلغ {money}",
                _ => $"يُسجَّل المبلغ {money} في أرصدة البداية",
            };
        }

        return $"{Effect(to, toCategory, true)}، و{Effect(from, fromCategory, false)}. لن تتغير أي خزينة أو بنك.";
    }
}
