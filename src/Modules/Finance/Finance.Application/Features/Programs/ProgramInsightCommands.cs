using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using Finance.Application.Features.SponsorMonth;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Programs;

/// <summary>
/// SE-4: a sponsor's in-kind supply. The program row is locked first (like a cash contribution); the sponsor must be a donor
/// with a commitment on the program, the item one of the program's active items. Inventory makes the Draft donation receipt
/// from <see cref="ProgramGoodsDonated"/>, enqueued in this save; the goods count toward the sponsor once it is submitted
/// (<see cref="ProgramGoodsCounting"/>). The unit value = the given one, else the program price, else the stock value.
/// </summary>
internal sealed class RecordGoodsContributionHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, ISupplierDirectory suppliers, IProductDirectory products,
    IStockAvailabilityReader stock, TimeProvider clock) : ICommandHandler<RecordGoodsContributionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(RecordGoodsContributionCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        SupportProgram program = loaded.Value!;
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, program.FundId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        if (!program.SupportsGoods)
        {
            return ProgramErrors.GoodsNotSupported;
        }

        Result sponsor = await SponsorMonthChecks.SponsorAsync(suppliers, command.SupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor.Error;
        }

        bool onProgram = await db.ProgramSponsors.AnyAsync(s => s.ProgramId == program.Id && s.SponsorSupplierId == command.SupplierId, ct);
        if (!onProgram)
        {
            return ProgramErrors.SponsorNotOnProgram;
        }

        if (command.Date > OrganizationCalendar.Today(clock))
        {
            return FinanceErrors.FutureDate;
        }

        ProgramItem? item = await db.ProgramItems.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == command.ProgramItemId && i.ProgramId == program.Id && i.IsActive, ct);
        if (item is null)
        {
            return ProgramErrors.ItemNotFound;
        }

        if (command.Quantity != decimal.Truncate(command.Quantity))
        {
            IReadOnlyList<ProductRef> refs = await products.GetAsync([item.ItemId], ct);
            if (refs.Count == 0 || !refs[0].AllowsFractions)
            {
                return ProgramErrors.QuantityMustBeWhole;
            }
        }

        decimal? unitValue = command.UnitValue ?? item.Price;
        if (unitValue is null)
        {
            IReadOnlyList<StockAvailability> rows = await stock.GetAsync([new StockKey(item.ItemId, item.WarehouseId)], ct);
            decimal rate = rows.FirstOrDefault()?.ValuationRate ?? 0m;
            unitValue = rate > 0m ? rate : null;
        }

        if (unitValue is not decimal value)
        {
            return ProgramErrors.UnitValueRequired;
        }

        var recorder = Guid.Parse(currentUser.UserId!);
        Result<ProgramGoodsContribution> created = ProgramGoodsContribution.Create(
            program.Id, command.SupplierId, item, command.Quantity, value, command.Date, command.Notes, recorder);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProgramGoodsContribution contribution = created.Value!;
        db.ProgramGoodsContributions.Add(contribution);
        db.Outbox().Enqueue(new ProgramGoodsDonated(
            Guid.CreateVersion7(), clock.GetUtcNow(), program.Id, program.Number, contribution.Id, command.SupplierId, item.WarehouseId,
            command.Date, item.ItemId, contribution.Quantity, contribution.UnitValue));
        ProgramRules.Record(db, program.Id, ProgramEventKind.GoodsContributionRecorded, contribution.Id,
            $"{contribution.Quantity:0.###} - {contribution.Value:0.00}", recorder, clock);
        await db.SaveChangesAsync(ct);
        return contribution.Id;
    }
}

internal sealed class RecordGoodsContributionValidator : AbstractValidator<RecordGoodsContributionCommand>
{
    public RecordGoodsContributionValidator()
    {
        RuleFor(c => c.SupplierId).NotEmpty().WithMessage("اختر الكافل.");
        RuleFor(c => c.ProgramItemId).NotEmpty().WithMessage("اختر الصنف.");
        RuleFor(c => c.Quantity).GreaterThan(0).LessThanOrEqualTo(ProgramGoodsContribution.MaxQuantity).PrecisionScale(18, 3, true)
            .WithMessage("أدخل كمية أكبر من صفر.");
        RuleFor(c => c.UnitValue).GreaterThan(0).PrecisionScale(18, 6, true).When(c => c.UnitValue is not null)
            .WithMessage("سعر الوحدة غير صحيح.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}
