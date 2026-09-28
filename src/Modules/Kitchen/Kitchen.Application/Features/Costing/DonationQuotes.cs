using System.Globalization;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Kitchen.Application.Features.Meals;
using Kitchen.Application.Features.Production;
using Kitchen.Contracts;
using Kitchen.Contracts.Costing;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Costing;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Costing;

/// <summary>MC-A2 (M6): turns the calculator's result into the quote's snapshot lines and totals - per meal first (C6),
/// then × servings. Money mode: the donor pays every line; Ingredients: the donor brings every ingredient (extras stay
/// money); Mixed: the donor brings the ticked ingredients. A Draft's lines are replaced as a set on edit (nothing has
/// been printed from a Draft that must survive - the same exception as a Draft receipt line); once Sent they never change.</summary>
internal static class QuoteSnapshot
{
    public static async Task<Result> WriteAsync(
        KitchenDbContext db, MealCostCalculator calculator, DonationQuote quote, IReadOnlyCollection<Guid>? donorProvides, DateOnly today, CancellationToken ct)
    {
        MealStandardCostResult? standard = await calculator.StandardAsync(quote.MealId, quote.Servings, today, ct);
        if (standard is null)
        {
            return Result.Failure(MealErrors.NotFound);
        }

        List<DonationQuoteLine> old = await db.DonationQuoteLines.Where(l => l.QuoteId == quote.Id).ToListAsync(ct);
        db.DonationQuoteLines.RemoveRange(old);

        HashSet<Guid> provided = [.. donorProvides ?? []];
        decimal inKind = 0;
        for (int i = 0; i < standard.PerMeal.Lines.Count; i++)
        {
            MealCostLine perMeal = standard.PerMeal.Lines[i];
            MealCostLine forAll = standard.ForServings.Lines[i];
            bool ingredient = perMeal.Kind == "Ingredient";
            bool donorBrings = ingredient && (quote.Mode == QuoteMode.Ingredients
                || quote.Mode == QuoteMode.Mixed && perMeal.ProductId is { } p && provided.Contains(p));
            if (donorBrings)
            {
                inKind += forAll.Value ?? 0;
            }

            db.DonationQuoteLines.Add(DonationQuoteLine.Snapshot(
                quote.Id, ingredient ? QuoteLineKind.Ingredient : QuoteLineKind.Extra, perMeal.ProductId, perMeal.NameAr, perMeal.UnitNameAr,
                perMeal.Quantity, forAll.Quantity, perMeal.UnitPrice, perMeal.Value, forAll.Value,
                Enum.Parse<PriceSource>(perMeal.PriceSource), donorBrings));
        }

        quote.SetTotals(standard.PerMeal.Total, standard.ForServings.Total, standard.ForServings.Total - inKind, inKind, standard.PerMeal.UnpricedCount);
        return Result.Success();
    }
}

internal static class QuoteReads
{
    public static async Task<QuoteDetail?> DetailAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, Guid id, DateOnly today, CancellationToken ct)
    {
        DonationQuote? quote = await db.DonationQuotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == id, ct);
        if (quote is null || !InScope(kitchenContext, quote.KitchenId))
        {
            return null;
        }

        var meal = await db.Meals.AsNoTracking().Where(m => m.Id == quote.MealId).Select(m => new { m.NameAr, m.YieldServings }).FirstAsync(ct);
        List<DonationQuoteLine> lines = await db.DonationQuoteLines.AsNoTracking().Where(l => l.QuoteId == id).ToListAsync(ct);
        string? orderNumber = quote.ProductionOrderId is { } orderId
            ? await db.ProductionOrders.ApplyKitchenScope(kitchenContext).Where(o => o.Id == orderId).Select(o => o.Number).FirstOrDefaultAsync(ct)
            : null;
        string? donorName = quote.DonorSupplierId is { } donorId ? Sponsors.Name(await Sponsors.NamesAsync(suppliers, [donorId], ct), donorId) : quote.DonorNameAr;
        int batches = (int)Planning.RecipeRequirement.Batches(quote.Servings, meal.YieldServings);
        return new QuoteDetail(
            Summary(quote, meal.NameAr, donorName, today), quote.DonorPhone, quote.Notes, quote.InKindTotal, quote.UnpricedCount, meal.YieldServings,
            batches, batches * meal.YieldServings, batches * meal.YieldServings - quote.Servings,
            [.. lines.OrderBy(l => l.Kind).ThenBy(l => l.NameAr, StringComparer.Ordinal).Select(l => new QuoteLineItem(
                l.Id, l.Kind.ToString(), l.ProductId, l.NameAr, l.UnitAr, l.QtyPerMeal, l.Quantity, l.UnitPrice, l.ValuePerMeal, l.Value,
                l.PriceSource.ToString(), l.DonorProvides))],
            orderNumber);
    }

    public static QuoteSummary Summary(DonationQuote q, string mealName, string? donorName, DateOnly today) =>
        new(q.Id, q.Number, q.MealId, mealName, q.Servings, q.Mode.ToString(), q.EffectiveStatus(today).ToString(), q.ValidUntil,
            q.DonorSupplierId, donorName, q.PerMealTotal, q.Total, q.MoneyTotal, q.AgreedAmount, q.ProductionOrderId, q.KitchenId, q.SeasonId,
            q.CreatedAtUtc);

    /// <summary>A quote tied to a kitchen is visible within the caller's kitchen scope; one with no kitchen yet to anyone
    /// holding <c>Kitchen.DonationQuotes.View</c>.</summary>
    public static bool InScope(IKitchenContext kitchenContext, Guid? kitchenId) =>
        kitchenId is not { } k || kitchenContext.HasAllKitchens || kitchenContext.StaffedKitchenIds.Contains(k);
}

/// <summary>Kitchen.DonationQuotes.View. Newest first; the status filter matches the effective status (Expired included).</summary>
internal sealed class GetDonationQuotesHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, TimeProvider timeProvider)
    : IQueryHandler<GetDonationQuotesQuery, IReadOnlyList<QuoteSummary>>
{
    public async Task<Result<IReadOnlyList<QuoteSummary>>> HandleAsync(GetDonationQuotesQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        List<DonationQuote> quotes = await db.DonationQuotes.AsNoTracking()
            .Where(q => query.KitchenId == null || q.KitchenId == query.KitchenId)
            .OrderByDescending(q => q.Number)
            .ToListAsync(ct);
        quotes = [.. quotes.Where(q => QuoteReads.InScope(kitchenContext, q.KitchenId))];
        Dictionary<Guid, string> meals = await db.Meals.AsNoTracking().ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        Dictionary<Guid, string> donors = await Sponsors.NamesAsync(suppliers, quotes.Select(q => q.DonorSupplierId), ct);
        return Result.Success<IReadOnlyList<QuoteSummary>>([.. quotes
            .Select(q => QuoteReads.Summary(q, meals.GetValueOrDefault(q.MealId) ?? string.Empty, Sponsors.Name(donors, q.DonorSupplierId) ?? q.DonorNameAr, today))
            .Where(s => query.Status is null || string.Equals(s.Status, query.Status, StringComparison.OrdinalIgnoreCase))]);
    }
}

internal sealed class GetDonationQuoteHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, TimeProvider timeProvider)
    : IQueryHandler<GetDonationQuoteQuery, QuoteDetail>
{
    public async Task<Result<QuoteDetail>> HandleAsync(GetDonationQuoteQuery query, CancellationToken ct = default) =>
        await QuoteReads.DetailAsync(db, kitchenContext, suppliers, query.Id, OrganizationCalendar.Today(timeProvider), ct) is { } detail
            ? Result.Success(detail)
            : Result.Failure<QuoteDetail>(QuoteErrors.NotFound);
}

internal sealed class CreateDonationQuoteValidator : AbstractValidator<CreateDonationQuoteCommand>
{
    public CreateDonationQuoteValidator()
    {
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.Servings).GreaterThan(0).WithMessage("عدد الوجبات يجب أن يكون أكبر من صفر.");
        RuleFor(c => c.Mode).Must(m => EnumInput.TryParseDefined<QuoteMode>(m, out _)).WithMessage("نوع العرض غير صحيح (مبلغ أو مكوّنات أو مختلط).");
        RuleFor(c => c.DonorNameAr).MaximumLength(150);
        RuleFor(c => c.DonorPhone).MaximumLength(30);
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>Kitchen.DonationQuotes.Manage. MC-A2: a Draft quote with its lines snapshotted from the calculator. An inactive
/// meal can be quoted (C1: a quote-only meal); a kitchen, if given, must be in scope, and its Active season is recorded.</summary>
internal sealed class CreateDonationQuoteHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IUnitCostEstimator estimator, ISupplierDirectory suppliers,
    TimeProvider timeProvider)
    : ICommandHandler<CreateDonationQuoteCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateDonationQuoteCommand command, CancellationToken ct = default)
    {
        Result header = await QuoteRules.CheckHeaderAsync(db, kitchenContext, suppliers, command.MealId, command.KitchenId, command.DonorSupplierId, ct);
        if (header.IsFailure)
        {
            return Result.Failure<Guid>(header.Error);
        }

        EnumInput.TryParseDefined(command.Mode, out QuoteMode mode);
        string number = await DocumentNumbering.NextAsync(db, "dq_number_seq", "DQ", 6, ct);
        var quote = DonationQuote.Create(number, command.MealId, command.Servings, mode, command.ValidUntil);
        Guid? seasonId = command.SeasonId ?? (command.KitchenId is { } k ? await SeasonStamping.ActiveSeasonIdAsync(db, k, ct) : null);
        quote.SetHeader(command.MealId, command.Servings, mode, command.ValidUntil, command.KitchenId, seasonId, command.Notes?.Trim());
        quote.SetDonor(command.DonorSupplierId, command.DonorNameAr?.Trim(), command.DonorPhone?.Trim());
        db.DonationQuotes.Add(quote);

        Result lines = await QuoteSnapshot.WriteAsync(
            db, new MealCostCalculator(db, estimator, products), quote, command.DonorProvidesProductIds, OrganizationCalendar.Today(timeProvider), ct);
        if (lines.IsFailure)
        {
            return Result.Failure<Guid>(lines.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(quote.Id);
    }
}

internal sealed class UpdateDonationQuoteValidator : AbstractValidator<UpdateDonationQuoteCommand>
{
    public UpdateDonationQuoteValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.Servings).GreaterThan(0).WithMessage("عدد الوجبات يجب أن يكون أكبر من صفر.");
        RuleFor(c => c.Mode).Must(m => EnumInput.TryParseDefined<QuoteMode>(m, out _)).WithMessage("نوع العرض غير صحيح (مبلغ أو مكوّنات أو مختلط).");
        RuleFor(c => c.DonorNameAr).MaximumLength(150);
        RuleFor(c => c.DonorPhone).MaximumLength(30);
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>Kitchen.DonationQuotes.Manage. Draft only (409 <c>Quote.NotEditable</c>; past ValidUntil → <c>Quote.Expired</c>);
/// the lines are re-snapshotted at today's prices.</summary>
internal sealed class UpdateDonationQuoteHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IProductDirectory products, IUnitCostEstimator estimator, ISupplierDirectory suppliers,
    TimeProvider timeProvider)
    : ICommandHandler<UpdateDonationQuoteCommand>
{
    public async Task<Result> HandleAsync(UpdateDonationQuoteCommand command, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<DonationQuote> found = await QuoteRules.FindAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return found;
        }

        DonationQuote quote = found.Value!;
        QuoteStatus status = quote.EffectiveStatus(today);
        if (status != QuoteStatus.Draft)
        {
            return Result.Failure(status == QuoteStatus.Expired ? QuoteErrors.Expired : QuoteErrors.NotEditable);
        }

        Result header = await QuoteRules.CheckHeaderAsync(db, kitchenContext, suppliers, command.MealId, command.KitchenId, command.DonorSupplierId, ct);
        if (header.IsFailure)
        {
            return header;
        }

        EnumInput.TryParseDefined(command.Mode, out QuoteMode mode);
        Guid? seasonId = command.SeasonId ?? (command.KitchenId is { } k ? await SeasonStamping.ActiveSeasonIdAsync(db, k, ct) : null);
        quote.SetHeader(command.MealId, command.Servings, mode, command.ValidUntil, command.KitchenId, seasonId, command.Notes?.Trim());
        quote.SetDonor(command.DonorSupplierId, command.DonorNameAr?.Trim(), command.DonorPhone?.Trim());
        Result lines = await QuoteSnapshot.WriteAsync(db, new MealCostCalculator(db, estimator, products), quote, command.DonorProvidesProductIds, today, ct);
        if (lines.IsFailure)
        {
            return lines;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Kitchen.DonationQuotes.Manage. Draft → Sent (the printed/sent quote no longer changes).</summary>
internal sealed class SendDonationQuoteHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<SendDonationQuoteCommand>
{
    public async Task<Result> HandleAsync(SendDonationQuoteCommand command, CancellationToken ct = default)
    {
        Result<DonationQuote> found = await QuoteRules.FindAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return found;
        }

        Result sent = found.Value!.Send(OrganizationCalendar.Today(timeProvider));
        if (sent.IsFailure)
        {
            return sent;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AcceptDonationQuoteValidator : AbstractValidator<AcceptDonationQuoteCommand>
{
    public AcceptDonationQuoteValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.AgreedAmount).GreaterThanOrEqualTo(0).When(c => c.AgreedAmount is not null).WithMessage("المبلغ المتفق عليه لا يكون سالبًا.");
        RuleFor(c => c.CreateDonor!.NameAr).NotEmpty().MaximumLength(150).When(c => c.CreateDonor is not null).WithMessage("اسم المتبرع مطلوب.");
        RuleFor(c => c.CreateDonor!.SupplierType)
            .Must(t => t is "DonorIndividual" or "DonorOrganisation").When(c => c.CreateDonor is not null)
            .WithMessage("نوع المتبرع: فرد أو جهة.");
    }
}

/// <summary>
/// Kitchen.DonationQuotes.Manage. MC-A2 (§4.2, C4, C7): Draft or Sent → Accepted with the agreed amount (a number only,
/// C5). The donor comes first: an existing active supplier, or <c>createDonor</c>, or the walk-in name on the quote -
/// created (or matched on phone) through <see cref="ISupplierWriter.CreateDonorAsync"/>; none → 400
/// <c>Quote.DonorRequired</c>. <b>Non-atomic by design (C7):</b> the donor is written by the Suppliers module in its own
/// transaction before the quote is updated in Kitchen's; if the quote update then fails, the donor stays - harmless, and a
/// retry matches it by phone instead of creating a second one.
/// <para>
/// <b>FIX-2:</b> (B9/B10) the writer matches the normalised phone on <b>active</b> suppliers only (donor types first);
/// an inactive-only match → 409 <c>Quote.DonorInactive</c>, a phone-less walk-in with no exact active name match → 400
/// <c>Quote.DonorPhoneRequired</c> (nothing is created); the resolved donor is re-checked active. "Never a duplicate"
/// holds only for the same (normalised) phone - two spellings of a phone-less name are two donors. (B11) a kitchen is
/// required (the quote's, else <c>kitchenId</c>) and its Active season is stamped on the quote (none → 409
/// <c>Quote.NoActiveSeason</c>) - checked before the donor is written, so a refused accept leaves no donor behind.
/// </para>
/// </summary>
internal sealed class AcceptDonationQuoteHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, ISupplierWriter supplierWriter, TimeProvider timeProvider)
    : ICommandHandler<AcceptDonationQuoteCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AcceptDonationQuoteCommand command, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<DonationQuote> found = await QuoteRules.FindAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return Result.Failure<Guid>(found.Error);
        }

        DonationQuote quote = found.Value!;
        QuoteStatus status = quote.EffectiveStatus(today);
        if (status == QuoteStatus.Expired)
        {
            return Result.Failure<Guid>(QuoteErrors.Expired);
        }

        if (status is not (QuoteStatus.Draft or QuoteStatus.Sent))
        {
            return Result.Failure<Guid>(QuoteErrors.NotEditable);
        }

        // FIX-2 (B11): the kitchen and its Active season first - nothing is written in Suppliers if this fails.
        if ((quote.KitchenId ?? command.KitchenId) is not { } kitchenId)
        {
            return Result.Failure<Guid>(QuoteErrors.KitchenRequired);
        }

        Result kitchenScope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, kitchenId, ct);
        if (kitchenScope.IsFailure)
        {
            return Result.Failure<Guid>(kitchenScope.Error);
        }

        if (await SeasonStamping.ActiveSeasonIdAsync(db, kitchenId, ct) is not { } seasonId)
        {
            return Result.Failure<Guid>(QuoteErrors.NoActiveSeason);
        }

        Guid? donorId = command.DonorSupplierId ?? (command.CreateDonor is null ? quote.DonorSupplierId : null);
        if (donorId is null)
        {
            NewDonor? newDonor = command.CreateDonor
                ?? (string.IsNullOrWhiteSpace(quote.DonorNameAr) ? null : new NewDonor(quote.DonorNameAr, quote.DonorPhone, "DonorIndividual"));
            if (newDonor is null)
            {
                return Result.Failure<Guid>(QuoteErrors.DonorRequired);
            }

            DonorWriteResult written = await supplierWriter.CreateDonorAsync(newDonor.NameAr, newDonor.Phone, newDonor.SupplierType, ct);
            if (written.Outcome == DonorWriteOutcome.InactiveMatch)
            {
                return Result.Failure<Guid>(QuoteErrors.DonorInactive);
            }

            if (written.Outcome == DonorWriteOutcome.PhoneRequired || written.SupplierId is null)
            {
                return Result.Failure<Guid>(QuoteErrors.DonorPhoneRequired);
            }

            donorId = written.SupplierId;
        }

        // FIX-2 (B9): whichever way the donor was found, it must be an active supplier.
        IReadOnlyList<SupplierRef> donor = await suppliers.GetAsync([donorId.Value], ct);
        if (donor.Count == 0)
        {
            return Result.Failure<Guid>(MealErrors.SponsorNotFound);
        }

        if (!donor[0].IsActive)
        {
            return Result.Failure<Guid>(QuoteErrors.DonorInactive);
        }

        Result accepted = quote.Accept(today, donorId.Value, command.AgreedAmount, kitchenId, seasonId);
        if (accepted.IsFailure)
        {
            return Result.Failure<Guid>(accepted.Error);
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(donorId.Value);
    }
}

/// <summary>Kitchen.DonationQuotes.Manage. Draft or Sent → Declined.</summary>
internal sealed class DeclineDonationQuoteHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<DeclineDonationQuoteCommand>
{
    public async Task<Result> HandleAsync(DeclineDonationQuoteCommand command, CancellationToken ct = default)
    {
        Result<DonationQuote> found = await QuoteRules.FindAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return found;
        }

        Result declined = found.Value!.Decline(OrganizationCalendar.Today(timeProvider));
        if (declined.IsFailure)
        {
            return declined;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ConvertDonationQuoteValidator : AbstractValidator<ConvertDonationQuoteCommand>
{
    public ConvertDonationQuoteValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.KitchenId).NotEmpty();
    }
}

/// <summary>
/// Kitchen.DonationQuotes.Manage + Kitchen.Production.Create. MC-A2 (§4.2, C4): Accepted → Converted through the SAME KS
/// production-requests step (<see cref="CreateProductionRequestHandler"/>, constructed here so it joins this command's own
/// transaction rather than opening a nested one): servings = the quote's, sponsor = the donor, the normal §3 release
/// (store request + PO for what is missing). Needs the kitchen's Active season (409 <c>Quote.NoActiveSeason</c>) and an
/// active meal (409 <c>Quote.MealInactive</c> - a quote-only meal is inactive by design, C1).
/// </summary>
internal sealed class ConvertDonationQuoteHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products, IWarehouseDirectory warehouses,
    ISupplierDirectory suppliers, IPurchaseOrderDirectory purchaseOrders, TimeProvider timeProvider)
    : ICommandHandler<ConvertDonationQuoteCommand, ProductionRequestResult>
{
    public async Task<Result<ProductionRequestResult>> HandleAsync(ConvertDonationQuoteCommand command, CancellationToken ct = default)
    {
        Result<DonationQuote> found = await QuoteRules.FindAsync(db, kitchenContext, command.Id, ct);
        if (found.IsFailure)
        {
            return Result.Failure<ProductionRequestResult>(found.Error);
        }

        DonationQuote quote = found.Value!;
        if (quote.Status != QuoteStatus.Accepted)
        {
            return Result.Failure<ProductionRequestResult>(QuoteErrors.NotAccepted);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionRequestResult>(scope.Error);
        }

        Guid? seasonId = await SeasonStamping.ActiveSeasonIdAsync(db, command.KitchenId, ct);
        if (seasonId is null)
        {
            return Result.Failure<ProductionRequestResult>(QuoteErrors.NoActiveSeason);
        }

        if (!await db.Meals.AnyAsync(m => m.Id == quote.MealId && m.IsActive, ct))
        {
            return Result.Failure<ProductionRequestResult>(QuoteErrors.MealInactive);
        }

        var request = new CreateProductionRequestHandler(db, kitchenContext, stores, products, warehouses, suppliers, purchaseOrders, timeProvider);
        Result<ProductionRequestResult> created = await request.HandleAsync(new CreateProductionRequestCommand(
            command.KitchenId, quote.MealId, quote.Servings, command.ProductionDate, quote.DonorSupplierId, command.StoreWarehouseId,
            $"عرض التبرع {quote.Number}"), ct);
        if (created.IsFailure)
        {
            return created;
        }

        Result converted = quote.Convert(created.Value!.ProductionOrderId, command.KitchenId, seasonId);
        if (converted.IsFailure)
        {
            return Result.Failure<ProductionRequestResult>(converted.Error);
        }

        await db.SaveChangesAsync(ct);
        return created;
    }
}

/// <summary>Kitchen.DonationQuotes.View. The Arabic A4 quote's text (the per-meal price first, then the total, the money /
/// in-kind split and the validity) with the full detail.</summary>
internal sealed class GetDonationQuotePrintHandler(KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, TimeProvider timeProvider)
    : IQueryHandler<GetDonationQuotePrintQuery, QuotePrint>
{
    public async Task<Result<QuotePrint>> HandleAsync(GetDonationQuotePrintQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        QuoteDetail? detail = await QuoteReads.DetailAsync(db, kitchenContext, suppliers, query.Id, today, ct);
        if (detail is null)
        {
            return Result.Failure<QuotePrint>(QuoteErrors.NotFound);
        }

        static string N(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        QuoteSummary s = detail.Summary;
        List<string> paragraphs =
        [
            $"السادة / {s.DonorNameAr ?? "المتبرع الكريم"}",
            $"بناءً على طلبكم، نفيدكم بتكلفة إعداد {s.Servings} وجبة من «{s.MealNameAr}».",
            $"تكلفة الوجبة الواحدة: {N(s.PerMealTotal)} ج.م، والإجمالي: {N(s.Total)} ج.م.",
        ];
        if (detail.InKindTotal > 0)
        {
            paragraphs.Add($"منها ما تتبرعون به عينيًا بقيمة تقديرية {N(detail.InKindTotal)} ج.م، والمبلغ النقدي المطلوب {N(s.MoneyTotal)} ج.م.");
        }

        if (detail.UnpricedCount > 0)
        {
            paragraphs.Add($"ملاحظة: {detail.UnpricedCount} مكوّن بلا سعر لم يُحتسب في الإجمالي.");
        }

        paragraphs.Add($"يُطبخ فعليًا {detail.ServingsCooked} حصة ({detail.Batches} دفعة).");
        paragraphs.Add($"هذا العرض ساري حتى {s.ValidUntil:yyyy-MM-dd}.");
        return Result.Success(new QuotePrint(detail, $"عرض تكلفة التبرع بالوجبات رقم {s.Number}", paragraphs, today));
    }
}

internal static class QuoteRules
{
    public static async Task<Result<DonationQuote>> FindAsync(KitchenDbContext db, IKitchenContext kitchenContext, Guid id, CancellationToken ct)
    {
        DonationQuote? quote = await db.DonationQuotes.FirstOrDefaultAsync(q => q.Id == id, ct);
        return quote is null || !QuoteReads.InScope(kitchenContext, quote.KitchenId)
            ? Result.Failure<DonationQuote>(QuoteErrors.NotFound)
            : Result.Success(quote);
    }

    public static async Task<Result> CheckHeaderAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, ISupplierDirectory suppliers, Guid mealId, Guid? kitchenId, Guid? donorSupplierId, CancellationToken ct)
    {
        if (!await db.Meals.AnyAsync(m => m.Id == mealId, ct))
        {
            return Result.Failure(MealErrors.NotFound);
        }

        if (kitchenId is { } k)
        {
            Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, k, ct);
            if (scope.IsFailure)
            {
                return scope;
            }
        }

        return donorSupplierId is not null && !await Sponsors.IsActiveAsync(suppliers, donorSupplierId, ct)
            ? Result.Failure(MealErrors.SponsorNotFound)
            : Result.Success();
    }
}
