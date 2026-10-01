using Beneficiaries.Contracts;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Enums;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Infrastructure;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features;

internal sealed class CreateNeedValidator : AbstractValidator<CreateNeedCommand>
{
    public CreateNeedValidator()
    {
        RuleFor(c => c.BeneficiaryId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.RequiredQuantity).GreaterThan(0);
        RuleFor(c => c.Frequency).Must(f => EnumInput.TryParseDefined<NeedFrequency>(f, out _))
            .WithMessage("Frequency must be a valid need frequency.");
        RuleFor(c => c.EndDate).GreaterThanOrEqualTo(c => c.StartDate).When(c => c.EndDate is not null);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Inventory.Needs.Create. FR-NED-006: an Active need for the same beneficiary+product
/// must not overlap another Active one's date range.
/// <para>
/// <b>split-sup-ben Phase 4:</b> the product-exists check is now <see cref="IProductDirectory.GetAsync"/>
/// (Inventory.Contracts) rather than a direct <c>db.Products.AnyAsync</c> - <c>ProductId</c> is a
/// bare <see cref="Guid"/> with no database foreign key since <c>Product</c> lives in Inventory's
/// own schema (D-SPL-6). <c>NeedErrors.ProductNotFound</c> is this module's own pre-existing code
/// (not a copy of Inventory's <c>Product.NotFound</c> - see Phase 0's own C4 finding that this
/// call site never shared that error in the first place), unaffected by the contract swap.
/// </para>
/// </summary>
internal sealed class CreateNeedHandler(BeneficiariesDbContext db, IProductDirectory productDirectory) : ICommandHandler<CreateNeedCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateNeedCommand command, CancellationToken ct = default)
    {
        if (!await db.Beneficiaries.AnyAsync(b => b.Id == command.BeneficiaryId, ct))
        {
            return Result.Failure<Guid>(NeedErrors.BeneficiaryNotFound);
        }

        if ((await productDirectory.GetAsync([command.ProductId], ct)).Count == 0)
        {
            return Result.Failure<Guid>(NeedErrors.ProductNotFound);
        }

        if (command.EndDate is not null && command.EndDate.Value < command.StartDate)
        {
            return Result.Failure<Guid>(NeedErrors.InvalidDateRange);
        }

        bool overlaps = await HasOverlapAsync(db, command.BeneficiaryId, command.ProductId, command.StartDate, command.EndDate, excludeId: null, ct);
        if (overlaps)
        {
            return Result.Failure<Guid>(NeedErrors.Overlap);
        }

        // INV-FIX-7/R4: parsed the same way the validator checked it (case-insensitive,
        // EnumInput.TryParseDefined), not a case-sensitive Enum.Parse.
        if (!EnumInput.TryParseDefined(command.Frequency, out NeedFrequency frequency))
        {
            return Result.Failure<Guid>(Error.Unexpected($"'{command.Frequency}' is not a valid NeedFrequency despite validation."));
        }

        var need = BeneficiaryNeed.Create(
            command.BeneficiaryId, command.ProductId, command.RequiredQuantity, frequency,
            command.StartDate, command.EndDate, command.Notes);

        db.BeneficiaryNeeds.Add(need);
        await db.SaveChangesAsync(ct);
        return Result.Success(need.Id);
    }

    /// <summary>FR-NED-006's overlap check, shared with <c>UpdateNeedHandler</c>/<c>ResumeNeedHandler</c> -
    /// two open date ranges (a null <c>EndDate</c> meaning "no end") overlap unless one starts
    /// strictly after the other ends.</summary>
    internal static async Task<bool> HasOverlapAsync(
        BeneficiariesDbContext db, Guid beneficiaryId, Guid productId, DateOnly startDate, DateOnly? endDate, Guid? excludeId, CancellationToken ct)
    {
        // RV3 (INV-F9): serialise the check-then-insert per (beneficiary, product). Two concurrent creates
        // both saw no overlap and inserted two Active, overlapping needs (double entitlement). Held until
        // the command's transaction ends. Lock order: a caller holding a need lock (Update, Resume) takes
        // it first - need lock, then this one - and nothing takes them the other way round.
        await AdvisoryLock.AcquireXactAsync(db, [NeedPairLock.KeyFor(beneficiaryId, productId)], ct);

        List<(DateOnly StartDate, DateOnly? EndDate)> activeRanges = await db.BeneficiaryNeeds
            .Where(n => n.BeneficiaryId == beneficiaryId && n.ProductId == productId && n.Status == NeedStatus.Active)
            .Where(n => excludeId == null || n.Id != excludeId)
            .Select(n => new ValueTuple<DateOnly, DateOnly?>(n.StartDate, n.EndDate))
            .ToListAsync(ct);

        return activeRanges.Exists(r =>
            startDate <= (r.EndDate ?? DateOnly.MaxValue) && r.StartDate <= (endDate ?? DateOnly.MaxValue));
    }
}
