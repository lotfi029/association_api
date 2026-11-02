using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>
/// Plan §1, amended by R3 (owner review) and R4 (owner review). <see cref="ProductionDate"/> is
/// nullable and set only by K7's Produce step (<c>OrganizationCalendar.Today</c> at the moment of
/// production, never a client-supplied create-time value) - a backdated order could otherwise
/// consume lots that were already expired "today" while stamping a fresh <see cref="ProducedAtUtc"/>-
/// derived use-by on the resulting meal batch. <see cref="PlanLineId"/> carries a partial unique
/// index (<c>WHERE PlanLineId IS NOT NULL AND Status &lt;&gt; Cancelled</c>, K1's migration) so
/// K9's "generate orders" can regenerate exactly the line whose own order was cancelled, never
/// silently skip it as "already generated."
/// </summary>
internal sealed class ProductionOrder : Entity, IAuditable, ISeasonStamped
{
    private ProductionOrder()
    {
    }

    private ProductionOrder(string number, Guid kitchenId, Guid mealId, Guid? planLineId, int servings)
    {
        Number = number;
        KitchenId = kitchenId;
        MealId = mealId;
        PlanLineId = planLineId;
        Servings = servings;
        Status = ProductionOrderStatus.Draft;
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }

    /// <summary>SE-A1 (N3): the kitchen's Active season when this was created (stamped by
    /// <c>KitchenDbContext</c>); null only for rows the backfill could not place.</summary>
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;
    public Guid MealId { get; private set; }
    public Guid? PlanLineId { get; private set; }
    public int Servings { get; private set; }

    /// <summary>R3: null until <see cref="Produce"/>.</summary>
    public DateOnly? ProductionDate { get; private set; }

    public ProductionOrderStatus Status { get; private set; }
    public decimal TotalCost { get; private set; }
    public decimal ValuedQty { get; private set; }
    public decimal UnvaluedQty { get; private set; }


    /// <summary>KS-A2 (P2): copied from the meal when the order is created (plan release, manual,
    /// production request), overridable on create and while the order is open.</summary>
    public Guid? SponsorSupplierId { get; private set; }

    public void SetSponsor(Guid? sponsorSupplierId) => SponsorSupplierId = sponsorSupplierId;

    /// <summary>KS-A2 (P11): the purchase order raised for this order's missing ingredients (a
    /// pre-assigned id - the PO is created by Inventory from the kitchen's event).</summary>
    public Guid? PurchaseOrderId { get; private set; }

    /// <summary>KW-A: the states an order can still be edited or cancelled in (KS-A2 adds
    /// AwaitingPurchase).</summary>
    public bool IsOpen => Status is ProductionOrderStatus.Draft or ProductionOrderStatus.AwaitingMaterials
        or ProductionOrderStatus.Ready or ProductionOrderStatus.MaterialsRejected or ProductionOrderStatus.AwaitingPurchase;

    /// <summary>KS-A2 (P11/P13): from Draft - something is missing, a purchase order was raised.</summary>
    public Result AwaitPurchase(Guid purchaseOrderId)
    {
        if (Status != ProductionOrderStatus.Draft)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        PurchaseOrderId = purchaseOrderId;
        ChangeStatus(ProductionOrderStatus.AwaitingPurchase, bySystem: false, "purchase requested");
        return Result.Success();
    }

    /// <summary>KW-A (K7): a manual Draft order, or a plan order whose materials are in.</summary>
    public bool CanProduce => Status is ProductionOrderStatus.Draft or ProductionOrderStatus.Ready;

    public static Result<ProductionOrder> Create(string number, Guid kitchenId, Guid mealId, Guid? planLineId, int servings)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (servings <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        var order = new ProductionOrder(number, kitchenId, mealId, planLineId, servings);
        order.AddDomainEvent(new ProductionOrderStatusChanged(order.Id, null, ProductionOrderStatus.Draft, BySystem: false, "created"));
        return order;
    }

    public Result UpdateServings(int servings)
    {
        if (servings <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Servings = servings;

        return Result.Success();
    }

    /// <summary>D-KIT-19, widened by KW-A (K2): any open state - the handler checks
    /// <see cref="IsOpen"/> before calling (nothing has moved stock before Produce).</summary>
    public void Cancel() => ChangeStatus(ProductionOrderStatus.Cancelled, bySystem: false, null);

    /// <summary>KW-A (K4): a Draft order released from its plan waits for materials. SE-A2 (F2): the
    /// requests it waits on are <see cref="ProductionOrderRequest"/> links the caller adds - none when the
    /// kitchen already holds (or has in transit) everything. Also from AwaitingPurchase once the purchase is in
    /// (the top-up, <paramref name="bySystem"/> true, or the manual fallback).</summary>
    public Result AwaitMaterials(bool bySystem = false, string? note = null)
    {
        if (Status is not (ProductionOrderStatus.Draft or ProductionOrderStatus.AwaitingPurchase))
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        ChangeStatus(ProductionOrderStatus.AwaitingMaterials, bySystem, note);
        return Result.Success();
    }

    /// <summary>KW-A (K5): from <see cref="ProductionOrderStatus.AwaitingMaterials"/> only.</summary>
    public Result MarkReady()
    {
        if (Status != ProductionOrderStatus.AwaitingMaterials)
        {
            return Result.Failure(ProductionErrors.NotAwaitingMaterials);
        }

        ChangeStatus(ProductionOrderStatus.Ready, bySystem: true, "materials in");
        return Result.Success();
    }

    /// <summary>KW-A (K5): the order's request was rejected by Inventory. From
    /// <see cref="ProductionOrderStatus.AwaitingMaterials"/> only.</summary>
    public Result MarkMaterialsRejected()
    {
        if (Status != ProductionOrderStatus.AwaitingMaterials)
        {
            return Result.Failure(ProductionErrors.NotAwaitingMaterials);
        }

        ChangeStatus(ProductionOrderStatus.MaterialsRejected, bySystem: true, "request rejected");
        return Result.Success();
    }

    /// <summary>KW-A (K6, R2), SE-A2: re-request - from <see cref="ProductionOrderStatus.MaterialsRejected"/>, or
    /// from <see cref="ProductionOrderStatus.AwaitingMaterials"/> when the order has no open linked request
    /// (the caller checks that; an AwaitingMaterials order stays AwaitingMaterials, still recorded).</summary>
    public Result ReawaitMaterials()
    {
        if (Status is not (ProductionOrderStatus.MaterialsRejected or ProductionOrderStatus.AwaitingMaterials))
        {
            return Result.Failure(ProductionErrors.NotRejected);
        }

        ChangeStatus(ProductionOrderStatus.AwaitingMaterials, bySystem: false, "re-requested");
        return Result.Success();
    }

    /// <summary>FIX-1 (A2): the purchase order this order waited on was cancelled - the prompt's "ReawaitMaterials(null)",
    /// named for what it does. The PO link is dropped; an AwaitingPurchase order goes to AwaitingMaterials (a system change,
    /// through <see cref="ChangeStatus"/> so the history is written) and readiness / a re-request by plan take it on from
    /// there. An order already AwaitingMaterials (the manual fallback ran) just loses the link.</summary>
    public void DetachPurchase(string? note)
    {
        PurchaseOrderId = null;
        if (Status == ProductionOrderStatus.AwaitingPurchase)
        {
            ChangeStatus(ProductionOrderStatus.AwaitingMaterials, bySystem: true, note);
        }
    }

    /// <summary>R3: the server-computed date, set here at the moment of production. R15/K7:
    /// costing fields are set in the same call so the entity has no separate "costing applied"
    /// state.</summary>
    public void Produce(DateOnly productionDate, decimal totalCost, decimal valuedQty, decimal unvaluedQty)
    {
        ProductionDate = productionDate;
        ChangeStatus(ProductionOrderStatus.Produced, bySystem: false, null);
        TotalCost = totalCost;
        ValuedQty = valuedQty;
        UnvaluedQty = unvaluedQty;
    }

    /// <summary>KX (X-D19/C4): the cost of the consumed extras charged to the production - inside
    /// <see cref="TotalCost"/>. Null on an order produced before KX (read as 0, R4).</summary>
    public decimal? ExtrasChargedCost { get; private set; }

    /// <summary>KX (X-D19/C4): the cost of the consumed overhead extras - OUTSIDE <see cref="TotalCost"/>, reported
    /// only. Null on an order produced before KX (read as 0, R4).</summary>
    public decimal? OverheadCost { get; private set; }

    public void SetExtrasCost(decimal extrasChargedCost, decimal overheadCost)
    {
        ExtrasChargedCost = extrasChargedCost;
        OverheadCost = overheadCost;
    }

    /// <summary>KX (X-D12): an extra approved on a Ready order needs a store issue or a purchase - the order waits for
    /// materials again. A system change, so the history says why. The order never takes the extra's PO into
    /// <see cref="PurchaseOrderId"/> (that stays for the plan's own PO); readiness waits on the extra's PO itself.</summary>
    public Result ReopenForExtra(string note)
    {
        if (Status != ProductionOrderStatus.Ready)
        {
            return Result.Failure(ProductionErrors.NotDraft);
        }

        ChangeStatus(ProductionOrderStatus.AwaitingMaterials, bySystem: true, note);
        return Result.Success();
    }

    public void MarkLinesChanged() => Touch();

    /// <summary>SE-A3 (F7): the E4 estimate of the unvalued consumption, taken at produce.</summary>
    public decimal? EstimatedUnvaluedValue { get; private set; }

    /// <summary>SE-A3 (F7): <see cref="TotalCost"/> + <see cref="EstimatedUnvaluedValue"/>, taken at produce.</summary>
    public decimal? EstimatedFullCost { get; private set; }

    /// <summary>FIX-2 (B3): the number of products consumed unvalued with no estimate at produce («بلا سعر»); null on
    /// an order produced before FIX-2 (its report falls back to the live estimate).</summary>
    public int? UnpricedCount { get; private set; }

    public void SnapshotEstimates(decimal estimatedUnvaluedValue, int unpricedCount)
    {
        EstimatedUnvaluedValue = estimatedUnvaluedValue;
        EstimatedFullCost = TotalCost + estimatedUnvaluedValue;
        UnpricedCount = unpricedCount;
    }

    /// <summary>FIX-5 (§3): the batch money a manager set by hand - the meal-cost read (and R1's cost section, the plan
    /// report rows and live R2) use it instead of the computed value. It never changes <see cref="TotalCost"/> or the meal
    /// batch's <c>UnitCost</c> - those are the recorded actuals at produce. Null = not overridden.</summary>
    public decimal? BatchMoneyOverride { get; private set; }

    public string? BatchMoneyOverrideNote { get; private set; }

    public Guid? BatchMoneyOverriddenBy { get; private set; }

    public DateTime? BatchMoneyOverriddenAtUtc { get; private set; }

    /// <summary>FIX-5: sets (<paramref name="amount"/> ≥ 0, with a note) or clears (null) the batch money override. The
    /// caller refuses a Cancelled order and a closed season; the audit interceptor records every change.</summary>
    public Result SetBatchMoneyOverride(decimal? amount, string? note, Guid employeeId, DateTime nowUtc)
    {
        if (amount is { } value)
        {
            if (value < 0)
            {
                return DomainErrors.ValueOutOfRange;
            }

            if (DomainErrors.Blank(note))
            {
                return DomainErrors.ValueRequired;
            }

            BatchMoneyOverride = value;
            BatchMoneyOverrideNote = note.Trim();
        }
        else
        {
            BatchMoneyOverride = null;
            BatchMoneyOverrideNote = null;
        }

        BatchMoneyOverriddenBy = employeeId;
        BatchMoneyOverriddenAtUtc = nowUtc;

        return Result.Success();
    }

    /// <summary>SE-A2 (F6): every status change goes through here and raises
    /// <see cref="ProductionOrderStatusChanged"/> - the history row is written by its one handler.</summary>
    private void ChangeStatus(ProductionOrderStatus to, bool bySystem, string? note)
    {
        ProductionOrderStatus from = Status;
        Status = to;
        AddDomainEvent(new ProductionOrderStatusChanged(Id, from, to, bySystem, note));
    }
}
