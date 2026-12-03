using Beneficiaries.Contracts;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Sponsorships;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Spn;

/// <summary>SPN: the small rules every sponsorship-engine handler shares - who is acting, the enum words, the event trail,
/// row locks, and the one current-cost rule.</summary>
internal static class SpnRules
{
    public static Guid Employee(ICurrentUser currentUser) => Guid.Parse(currentUser.UserId!);

    public static bool TryParse<T>(string? value, out T result)
        where T : struct, Enum => EnumInput.TryParseDefined(value, out result);

    public static void Record(
        BeneficiariesDbContext db, SpnSubject subject, Guid subjectId, Guid? sponsorshipId, Guid? familyId, string kind, string? noteAr,
        Guid? employeeId, TimeProvider timeProvider, Guid? recipientSupplierId = null) =>
        db.SpnEvents.Add(SpnEvent.Record(
            subject, subjectId, sponsorshipId, familyId, kind, noteAr, employeeId, timeProvider.GetUtcNow().UtcDateTime, recipientSupplierId));

    public static async Task<SponsorEngineSettings> SettingsAsync(BeneficiariesDbContext db, CancellationToken ct) =>
        await db.SponsorSettings.FirstOrDefaultAsync(s => s.Id == SponsorEngineSettings.RowId, ct) ?? SponsorEngineSettings.Default();

    /// <summary>Locks the given rows of one spn table <c>FOR UPDATE</c> in id order. Call it before the first tracked read.</summary>
    public static async Task LockAsync(BeneficiariesDbContext db, string table, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return;
        }

        Guid[] sorted = [.. ids.Distinct().Order()];
        string sql = table switch
        {
            "SponsorNeeds" => "SELECT \"Id\" AS \"Value\" FROM spn.\"Needs\" WHERE \"Id\" = ANY({0}) ORDER BY \"Id\" FOR UPDATE",
            "Sponsorships" => "SELECT \"Id\" AS \"Value\" FROM spn.\"Sponsorships\" WHERE \"Id\" = ANY({0}) ORDER BY \"Id\" FOR UPDATE",
            "SponsorshipMembers" => "SELECT \"Id\" AS \"Value\" FROM spn.\"SponsorshipMembers\" WHERE \"Id\" = ANY({0}) ORDER BY \"Id\" FOR UPDATE",
            "NeedAssignments" => "SELECT \"Id\" AS \"Value\" FROM spn.\"Assignments\" WHERE \"Id\" = ANY({0}) ORDER BY \"Id\" FOR UPDATE",
            "SponsorPayments" => "SELECT \"Id\" AS \"Value\" FROM spn.\"Payments\" WHERE \"Id\" = ANY({0}) ORDER BY \"Id\" FOR UPDATE",
            "DisbursementOrders" => "SELECT \"Id\" AS \"Value\" FROM spn.\"Orders\" WHERE \"Id\" = ANY({0}) ORDER BY \"Id\" FOR UPDATE",
            _ => throw new ArgumentOutOfRangeException(nameof(table)),
        };
#pragma warning disable EF1002 // the table name comes from the closed switch above; the ids are a parameter.
        await db.Database.SqlQueryRaw<Guid>(sql, sorted).ToListAsync(ct);
#pragma warning restore EF1002
    }

    /// <summary>The amount a need costs on <paramref name="day"/>: the approved row of that kind in force that day (the
    /// latest with EffectiveFrom ≤ day), else the first approved one (a need not due yet), else the newest proposal.</summary>
    public static decimal? CurrentAmount(IEnumerable<NeedCost> costs, NeedCostKind kind, DateOnly day) => CurrentRow(costs, kind, day)?.Amount;

    public static NeedCost? CurrentRow(IEnumerable<NeedCost> costs, NeedCostKind kind, DateOnly day)
    {
        List<NeedCost> ofKind = [.. costs.Where(c => c.Kind == kind)];
        List<NeedCost> approved = [.. ofKind.Where(c => c.Status == ChangeStatus.Approved).OrderBy(c => c.EffectiveFrom).ThenBy(c => c.ProposedAtUtc)];
        if (approved.Count > 0)
        {
            return approved.LastOrDefault(c => c.EffectiveFrom <= day) ?? approved[0];
        }

        return ofKind.Where(c => c.Status == ChangeStatus.Proposed).OrderByDescending(c => c.ProposedAtUtc).FirstOrDefault();
    }

    /// <summary>Builds a cost row for a need. Goods take a quantity (whole when the item's unit takes no fractions); an
    /// Inventory price reads the item's moving-average rate in the need's warehouse (0 → <c>Spn.NoInventoryRate</c>).</summary>
    public static async Task<Result<NeedCost>> BuildCostAsync(
        SponsorNeed need, SpnCostInput input, NeedCostKind kind, DateOnly effectiveFrom, string? reason, Guid employeeId, DateTime nowUtc,
        IProductDirectory products, IStockAvailabilityReader stock, CancellationToken ct)
    {
        if (kind == NeedCostKind.CashAlternative)
        {
            if (need.Nature != SponsorNeedNature.Goods)
            {
                return SponsorErrors.CashAltGoodsOnly;
            }

            return NeedCost.Propose(need.Id, kind, null, null, input.Amount, PriceSource.Manual, effectiveFrom, reason, employeeId, nowUtc);
        }

        if (need.Nature == SponsorNeedNature.Cash)
        {
            return NeedCost.Propose(need.Id, kind, input.Quantity, input.UnitPrice, input.Amount, PriceSource.Manual, effectiveFrom, reason, employeeId, nowUtc);
        }

        if (input.Quantity is not { } quantity || quantity <= 0)
        {
            return SponsorErrors.ItemRequired;
        }

        ProductRef? item = (await products.GetAsync([need.ItemId!.Value], ct)).FirstOrDefault();
        if (item is null)
        {
            return SponsorErrors.ItemNotFound;
        }

        if (!item.AllowsFractions && quantity != decimal.Truncate(quantity))
        {
            return SponsorErrors.QuantityNotWhole;
        }

        decimal? unitPrice = input.UnitPrice;
        if (need.PriceSource == PriceSource.Inventory)
        {
            StockAvailability? row = (await stock.GetAsync([new StockKey(item.Id, need.WarehouseId!.Value)], ct)).FirstOrDefault();
            if (row is null || row.ValuationRate <= 0)
            {
                return SponsorErrors.NoInventoryRate;
            }

            unitPrice = row.ValuationRate;
        }

        return unitPrice is null
            ? SponsorErrors.AmountInvalid
            : NeedCost.Propose(need.Id, kind, quantity, unitPrice, null, need.PriceSource, effectiveFrom, reason, employeeId, nowUtc);
    }
}
