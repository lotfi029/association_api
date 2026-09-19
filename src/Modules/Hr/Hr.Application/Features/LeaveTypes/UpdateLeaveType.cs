using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.LeaveTypes;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.LeaveTypes;

internal sealed class UpdateLeaveTypeValidator : AbstractValidator<UpdateLeaveTypeCommand>
{
    public UpdateLeaveTypeValidator()
    {
        RuleFor(c => c.Id).GreaterThan(0);
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.AnnualBalanceDays).GreaterThanOrEqualTo(0);
    }
}

/// <summary>HR.LeaveTypes.Update. BR-007: deactivation is folded into this one command
/// (<c>IsActive</c> travels with the other six fields) - the source has no separate
/// deactivate/delete permission for leave types at all, confirmed by its own
/// `LeaveTypeCommands.cs` header comment ("no soft-delete column, deactivation is IsActive
/// travelling with Update"). Name-uniqueness excludes this row's own id.</summary>
internal sealed class UpdateLeaveTypeHandler(HrDbContext db) : ICommandHandler<UpdateLeaveTypeCommand>
{
    public async Task<Result> HandleAsync(UpdateLeaveTypeCommand command, CancellationToken ct = default)
    {
        LeaveType? leaveType = await db.LeaveTypes.FindAsync([command.Id], ct);
        if (leaveType is null)
        {
            return Result.Failure(LookupErrors.LeaveTypeNotFound);
        }

        string nameAr = command.NameAr.Trim();
        bool taken = await db.LeaveTypes.AnyAsync(l => l.Id != command.Id && l.NameAr == nameAr, ct);
        if (taken)
        {
            return Result.Failure(LookupErrors.NameTaken);
        }

        Result updated = leaveType.Update(
            command.NameAr, command.NameEn, command.IsPaid, command.RequiresApproval, command.AllowsHalfDay,
            command.AnnualBalanceDays, command.IsActive);
        if (updated.IsFailure)
        {
            return updated;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
