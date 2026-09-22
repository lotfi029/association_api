using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts.Beneficiaries;
using Inventory.Domain.Beneficiaries;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Beneficiaries;

internal sealed class UpdateNeedValidator : AbstractValidator<UpdateNeedCommand>
{
    public UpdateNeedValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.RequiredQuantity).GreaterThan(0);
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

internal sealed class UpdateNeedHandler(InventoryDbContext db) : ICommandHandler<UpdateNeedCommand>
{
    public async Task<Result> HandleAsync(UpdateNeedCommand command, CancellationToken ct = default)
    {
        BeneficiaryNeed? need = await db.BeneficiaryNeeds.FirstOrDefaultAsync(n => n.Id == command.Id, ct);
        if (need is null)
        {
            return Result.Failure(NeedErrors.NotFound);
        }

        if (need.Status is NeedStatus.Completed or NeedStatus.Cancelled)
        {
            return Result.Failure(NeedErrors.AlreadyTerminal);
        }

        if (command.EndDate is not null && command.EndDate.Value < need.StartDate)
        {
            return Result.Failure(NeedErrors.InvalidDateRange);
        }

        bool overlaps = await CreateNeedHandler.HasOverlapAsync(
            db, need.BeneficiaryId, need.ProductId, need.StartDate, command.EndDate, excludeId: need.Id, ct);
        if (overlaps)
        {
            return Result.Failure(NeedErrors.Overlap);
        }

        need.Update(command.RequiredQuantity, command.EndDate, command.Notes);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
