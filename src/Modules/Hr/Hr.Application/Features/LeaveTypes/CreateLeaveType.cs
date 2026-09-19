using BuildingBlocks.Messaging;
using FluentValidation;
using Hr.Contracts.LeaveTypes;
using Hr.Domain;
using Hr.Domain.Errors;
using Hr.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Hr.Application.Features.LeaveTypes;

internal sealed class CreateLeaveTypeValidator : AbstractValidator<CreateLeaveTypeCommand>
{
    public CreateLeaveTypeValidator()
    {
        RuleFor(c => c.NameAr).NotEmpty().MaximumLength(150);
        RuleFor(c => c.NameEn).MaximumLength(150);
        RuleFor(c => c.AnnualBalanceDays).GreaterThanOrEqualTo(0);
    }
}

/// <summary>
/// HR.LeaveTypes.Create. Name-uniqueness on <c>NameAr</c>, ported from the source's real
/// `LeaveTypeService.CheckNameTakenAsync` - a query-time check, no DB unique index either side
/// (matches the source exactly). <see cref="LeaveType.Create"/> itself already re-validates the
/// name/balance (its own class doc comment: uniqueness is the only thing a pure domain type
/// cannot check for itself), so this handler's own checks and the domain's are deliberately
/// redundant at the edges, not duplicated business logic.
/// </summary>
internal sealed class CreateLeaveTypeHandler(HrDbContext db) : ICommandHandler<CreateLeaveTypeCommand, int>
{
    public async Task<Result<int>> HandleAsync(CreateLeaveTypeCommand command, CancellationToken ct = default)
    {
        string nameAr = command.NameAr.Trim();
        bool taken = await db.LeaveTypes.AnyAsync(l => l.NameAr == nameAr, ct);
        if (taken)
        {
            return Result.Failure<int>(LookupErrors.NameTaken);
        }

        Result<LeaveType> created = LeaveType.Create(
            command.NameAr, command.NameEn, command.IsPaid, command.RequiresApproval, command.AllowsHalfDay, command.AnnualBalanceDays);
        if (created.IsFailure)
        {
            return Result.Failure<int>(created.Error);
        }

        db.LeaveTypes.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return Result.Success(created.Value!.Id);
    }
}
