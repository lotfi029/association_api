using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using SharedKernel;

namespace Kitchen.Domain.Costing;

/// <summary>
/// MC-A2 (M5, C4/C5): a donation quote - «خدمة التبرع بالوجبات». A donor (a Suppliers record, or a walk-in name and phone
/// until accepted) asks what <see cref="Servings"/> meals of <see cref="MealId"/> cost, in money, ingredients or a mix.
/// Draft → Sent → Accepted → Converted (into a production request, sponsor = the donor), or Declined; a Draft or Sent
/// quote past <see cref="ValidUntil"/> reads as Expired (<see cref="EffectiveStatus"/>). Informational only (C5): the
/// agreed amount is a number, never a payment. The lines are a snapshot taken at save.
/// </summary>
internal sealed class DonationQuote : Entity, IAuditable
{
    private DonationQuote()
    {
    }

    private DonationQuote(string number, Guid mealId, int servings, QuoteMode mode, DateOnly validUntil)
    {
        Number = number;
        MealId = mealId;
        Servings = servings;
        Mode = mode;
        ValidUntil = validUntil;
        Status = QuoteStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid? SeasonId { get; private set; }
    public Guid? KitchenId { get; private set; }
    public Guid? DonorSupplierId { get; private set; }
    public string? DonorNameAr { get; private set; }
    public string? DonorPhone { get; private set; }
    public Guid MealId { get; private set; }
    public int Servings { get; private set; }
    public QuoteMode Mode { get; private set; }
    public DateOnly ValidUntil { get; private set; }
    public QuoteStatus Status { get; private set; }
    public decimal? AgreedAmount { get; private set; }
    public Guid? ProductionOrderId { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>Snapshot totals (with the lines): per meal and for all servings; the money part excludes the lines the
    /// donor provides in kind.</summary>
    public decimal PerMealTotal { get; private set; }
    public decimal Total { get; private set; }
    public decimal MoneyTotal { get; private set; }
    public decimal InKindTotal { get; private set; }
    public int UnpricedCount { get; private set; }

    public static DonationQuote Create(string number, Guid mealId, int servings, QuoteMode mode, DateOnly validUntil)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        return servings <= 0
            ? throw new ArgumentOutOfRangeException(nameof(servings), "Servings must be positive.")
            : new DonationQuote(number, mealId, servings, mode, validUntil);
    }

    public QuoteStatus EffectiveStatus(DateOnly today) =>
        Status is QuoteStatus.Draft or QuoteStatus.Sent && ValidUntil < today ? QuoteStatus.Expired : Status;

    /// <summary>Draft only (the caller checks <see cref="EffectiveStatus"/>).</summary>
    public void SetHeader(Guid mealId, int servings, QuoteMode mode, DateOnly validUntil, Guid? kitchenId, Guid? seasonId, string? notes)
    {
        MealId = mealId;
        Servings = servings;
        Mode = mode;
        ValidUntil = validUntil;
        KitchenId = kitchenId;
        SeasonId = seasonId;
        Notes = notes;
    }

    public void SetDonor(Guid? donorSupplierId, string? donorNameAr, string? donorPhone)
    {
        DonorSupplierId = donorSupplierId;
        DonorNameAr = donorNameAr;
        DonorPhone = donorPhone;
    }

    public void SetTotals(decimal perMealTotal, decimal total, decimal moneyTotal, decimal inKindTotal, int unpricedCount)
    {
        PerMealTotal = perMealTotal;
        Total = total;
        MoneyTotal = moneyTotal;
        InKindTotal = inKindTotal;
        UnpricedCount = unpricedCount;
    }

    public Result Send(DateOnly today)
    {
        QuoteStatus status = EffectiveStatus(today);
        if (status == QuoteStatus.Expired)
        {
            return Result.Failure(QuoteErrors.Expired);
        }

        if (status != QuoteStatus.Draft)
        {
            return Result.Failure(QuoteErrors.NotEditable);
        }

        Status = QuoteStatus.Sent;
        return Result.Success();
    }

    /// <summary>FIX-2 (B11): accepting also fixes the kitchen and stamps its Active season (so the quote shows in that
    /// season's R2 and dashboard).</summary>
    public Result Accept(DateOnly today, Guid donorSupplierId, decimal? agreedAmount, Guid kitchenId, Guid seasonId)
    {
        QuoteStatus status = EffectiveStatus(today);
        if (status == QuoteStatus.Expired)
        {
            return Result.Failure(QuoteErrors.Expired);
        }

        if (status is not (QuoteStatus.Draft or QuoteStatus.Sent))
        {
            return Result.Failure(QuoteErrors.NotEditable);
        }

        DonorSupplierId = donorSupplierId;
        AgreedAmount = agreedAmount;
        KitchenId = kitchenId;
        SeasonId = seasonId;
        Status = QuoteStatus.Accepted;
        return Result.Success();
    }

    public Result Decline(DateOnly today)
    {
        if (EffectiveStatus(today) is not (QuoteStatus.Draft or QuoteStatus.Sent))
        {
            return Result.Failure(QuoteErrors.NotEditable);
        }

        Status = QuoteStatus.Declined;
        return Result.Success();
    }

    public Result Convert(Guid productionOrderId, Guid kitchenId, Guid? seasonId)
    {
        if (Status != QuoteStatus.Accepted)
        {
            return Result.Failure(QuoteErrors.NotAccepted);
        }

        ProductionOrderId = productionOrderId;
        KitchenId = kitchenId;
        SeasonId = seasonId ?? SeasonId;
        Status = QuoteStatus.Converted;
        return Result.Success();
    }
}

/// <summary>MC-A2 (M6): one snapshotted line of a quote - the calculator's per-meal line and its total for the quote's
/// servings. <see cref="DonorProvides"/>: the donor brings this line in kind (Ingredients mode: every ingredient; Mixed:
/// the ticked lines).</summary>
internal sealed class DonationQuoteLine
{
    private DonationQuoteLine()
    {
    }

    public Guid Id { get; private set; }
    public Guid QuoteId { get; private set; }
    public QuoteLineKind Kind { get; private set; }
    public Guid? ProductId { get; private set; }
    public string NameAr { get; private set; } = null!;
    public string? UnitAr { get; private set; }
    public decimal QtyPerMeal { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal? UnitPrice { get; private set; }
    public decimal? ValuePerMeal { get; private set; }
    public decimal? Value { get; private set; }
    public PriceSource PriceSource { get; private set; }
    public bool DonorProvides { get; private set; }

    public static DonationQuoteLine Snapshot(
        Guid quoteId, QuoteLineKind kind, Guid? productId, string nameAr, string? unitAr, decimal qtyPerMeal, decimal quantity,
        decimal? unitPrice, decimal? valuePerMeal, decimal? value, PriceSource priceSource, bool donorProvides) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            QuoteId = quoteId,
            Kind = kind,
            ProductId = productId,
            NameAr = nameAr,
            UnitAr = unitAr,
            QtyPerMeal = qtyPerMeal,
            Quantity = quantity,
            UnitPrice = unitPrice,
            ValuePerMeal = valuePerMeal,
            Value = value,
            PriceSource = priceSource,
            DonorProvides = donorProvides,
        };
}
