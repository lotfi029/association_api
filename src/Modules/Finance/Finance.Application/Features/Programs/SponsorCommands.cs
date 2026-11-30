using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Finance.Application.Features.Programs;

/// <summary>SE-1: a sponsor must exist, be a donor (never a Vendor) and be active - the sponsorship rule.</summary>
internal static class ProgramSponsorRules
{
    public static async Task<Result> SponsorUsableAsync(ISupplierDirectory suppliers, Guid supplierId, CancellationToken ct)
    {
        SupplierRef? sponsor = (await suppliers.GetAsync([supplierId], ct)).FirstOrDefault();
        if (sponsor is null)
        {
            return TransactionErrors.SupplierNotFound;
        }

        if (sponsor.SupplierType == "Vendor")
        {
            return SponsorshipErrors.SponsorNotDonor;
        }

        return sponsor.IsActive ? Result.Success() : Result.Failure(SponsorshipErrors.SponsorInactive);
    }

    /// <summary>The commitment on this program, in the caller's funds; a linked one is changed from its sponsorship.</summary>
    public static async Task<Result<ProgramSponsor>> LoadWritableAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, Guid id, CancellationToken ct)
    {
        ProgramSponsor? s = await db.ProgramSponsors.ApplyFundScope(db, fundContext)
            .FirstOrDefaultAsync(x => x.Id == id && x.ProgramId == programId, ct);
        if (s is null)
        {
            return Result.Failure<ProgramSponsor>(ProgramErrors.SponsorNotFound);
        }

        return s.IsLinked ? Result.Failure<ProgramSponsor>(ProgramErrors.CommitmentLinked) : Result.Success(s);
    }

    /// <summary>Ending a commitment retires its live shares (their enrollments fall back on the pool).</summary>
    public static async Task RetireSharesAsync(FinanceDbContext db, Guid programSponsorId, CancellationToken ct)
    {
        List<EnrollmentShare> shares = await db.EnrollmentShares.Where(x => x.ProgramSponsorId == programSponsorId && x.IsActive).ToListAsync(ct);
        foreach (EnrollmentShare share in shares)
        {
            share.Retire();
        }
    }
}

internal sealed class AddProgramSponsorHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, ISupplierDirectory suppliers)
    : ICommandHandler<AddProgramSponsorCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddProgramSponsorCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (!EnumInput.TryParseDefined(command.Kind, out CommitmentKind kind))
        {
            return DomainErrors.ValueInvalid;
        }

        Result sponsor = await ProgramSponsorRules.SponsorUsableAsync(suppliers, command.SponsorSupplierId, ct);
        if (sponsor.IsFailure)
        {
            return sponsor.Error;
        }

        bool duplicate = await db.ProgramSponsors.ApplyFundScope(db, fundContext).AnyAsync(
            s => s.ProgramId == command.ProgramId && s.SponsorSupplierId == command.SponsorSupplierId && s.Status != CommitmentStatus.Ended, ct);
        if (duplicate)
        {
            return ProgramErrors.SponsorDuplicate;
        }

        Result<ProgramSponsor> created = ProgramSponsor.Create(
            command.ProgramId, command.SponsorSupplierId, kind, command.MonthlyAmount, command.StartMonth, command.EndMonth,
            command.IsEarmarked, null, command.Notes).AddTo(db.ProgramSponsors);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.SponsorAdded, created.Value!.Id, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class AddProgramSponsorValidator : AbstractValidator<AddProgramSponsorCommand>
{
    public AddProgramSponsorValidator()
    {
        RuleFor(c => c.SponsorSupplierId).NotEmpty().WithMessage("اختر الكفيل.");
        RuleFor(c => c.Kind).NotEmpty().WithMessage("اختر نوع الالتزام.");
        RuleFor(c => c.MonthlyAmount).InclusiveBetween(0.01m, 10_000_000m).WithMessage("المبلغ الشهري غير صحيح.");
        RuleFor(c => c.Notes).MaximumLength(SupportProgram.TextMax);
    }
}

internal sealed class AmendProgramSponsorHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<AmendProgramSponsorCommand>
{
    public async Task<Result> HandleAsync(AmendProgramSponsorCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Result<ProgramSponsor> s = await ProgramSponsorRules.LoadWritableAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (s.IsFailure)
        {
            return s.Error;
        }

        Result amended = s.Value!.Amend(command.MonthlyAmount, command.StartMonth, command.EndMonth, command.IsEarmarked, command.Notes);
        if (amended.IsFailure)
        {
            return amended;
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.SponsorAmended, command.Id, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class AmendProgramSponsorValidator : AbstractValidator<AmendProgramSponsorCommand>
{
    public AmendProgramSponsorValidator()
    {
        RuleFor(c => c.MonthlyAmount).InclusiveBetween(0.01m, 10_000_000m).WithMessage("المبلغ الشهري غير صحيح.");
        RuleFor(c => c.Notes).MaximumLength(SupportProgram.TextMax);
    }
}

/// <summary>Pause / resume / end. A program that is closed takes none (it has no live commitment anyway).</summary>
internal sealed class ProgramSponsorActionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<ProgramSponsorActionCommand>
{
    public async Task<Result> HandleAsync(ProgramSponsorActionCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Result<ProgramSponsor> loadedSponsor = await ProgramSponsorRules.LoadWritableAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (loadedSponsor.IsFailure)
        {
            return loadedSponsor.Error;
        }

        ProgramSponsor s = loadedSponsor.Value!;
        (Result result, ProgramEventKind kind) = command.Action switch
        {
            "pause" => (s.Pause(), ProgramEventKind.SponsorPaused),
            "resume" => (s.Resume(), ProgramEventKind.SponsorResumed),
            _ => (s.End(command.LastMonth ?? ProgramRules.Today(clock)), ProgramEventKind.SponsorEnded),
        };
        if (result.IsFailure)
        {
            return result;
        }

        if (kind == ProgramEventKind.SponsorEnded)
        {
            await ProgramSponsorRules.RetireSharesAsync(db, s.Id, ct);
        }

        ProgramRules.Record(db, command.ProgramId, kind, s.Id, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class ProgramSponsorActionValidator : AbstractValidator<ProgramSponsorActionCommand>
{
    public ProgramSponsorActionValidator() =>
        RuleFor(c => c.Action).Must(a => a is "pause" or "resume" or "end").WithMessage("الإجراء غير صحيح.");
}
