using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Application.Features.SponsorMonth;
using Finance.Contracts;
using Finance.Contracts.Programs;
using Finance.Domain.Errors;
using Finance.Domain.Programs;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using FluentValidation;
using Inventory.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Programs;

/// <summary>SE-2: the support-entry rules every entry write shares - the enrollment, the kind against the program, the item,
/// whole units, and the need line.</summary>
internal static class SupportEntryRules
{
    /// <summary>The enrollment on this program, in the caller's funds, still live and not following a monthly sponsorship.</summary>
    public static async Task<Result<ProgramEnrollment>> EnrollmentAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, Guid enrollmentId, CancellationToken ct)
    {
        ProgramEnrollment? e = await db.ProgramEnrollments.ApplyFundScope(db, fundContext)
            .FirstOrDefaultAsync(x => x.Id == enrollmentId && x.ProgramId == programId, ct);
        if (e is null)
        {
            return Result.Failure<ProgramEnrollment>(ProgramErrors.EnrollmentNotFound);
        }

        if (e.SponsorshipId is not null)
        {
            return Result.Failure<ProgramEnrollment>(ProgramErrors.EnrollmentLinked);
        }

        return e.IsLive ? Result.Success(e) : Result.Failure<ProgramEnrollment>(ProgramErrors.EntryEnrollmentNotLive);
    }

    /// <summary>Cash needs a cash program. Goods needs a goods program, an active item of this program, and a whole quantity
    /// when the item's unit takes no fractions.</summary>
    public static async Task<Result> BodyAsync(
        FinanceDbContext db, IProductDirectory products, SupportProgram program, SupportKind kind, Guid? programItemId, decimal? quantity,
        CancellationToken ct)
    {
        if (kind == SupportKind.Cash)
        {
            return program.SupportsCash ? Result.Success() : Result.Failure(ProgramErrors.CashNotSupported);
        }

        if (!program.SupportsGoods)
        {
            return ProgramErrors.GoodsNotSupported;
        }

        ProgramItem? item = programItemId is Guid id
            ? await db.ProgramItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.ProgramId == program.Id && i.IsActive, ct)
            : null;
        if (item is null)
        {
            return ProgramErrors.ItemNotFound;
        }

        if (quantity is decimal q && q != decimal.Truncate(q))
        {
            IReadOnlyList<ProductRef> refs = await products.GetAsync([item.ItemId], ct);
            if (refs.Count == 0 || !refs[0].AllowsFractions)
            {
                return ProgramErrors.QuantityMustBeWhole;
            }
        }

        return Result.Success();
    }

    /// <summary>A need line must be an open line of the enrolled family (the Health rule applies: a medical line the caller
    /// can't see is refused like any other).</summary>
    public static async Task<Result> NeedLineAsync(
        INeedLineDirectory needLines, ICurrentUser currentUser, Guid? lineId, Guid familyId, CancellationToken ct)
    {
        if (lineId is not Guid id)
        {
            return Result.Success();
        }

        NeedLineCheck check = await needLines.CheckAsync(id, familyId, SponsorMonthAccess.Health(currentUser), ct);
        return check == NeedLineCheck.Ok ? Result.Success() : Result.Failure(ProgramErrors.EntryNeedLineInvalid);
    }

    /// <summary>The entry on this program, in the caller's funds.</summary>
    public static async Task<Result<SupportEntry>> LoadAsync(
        FinanceDbContext db, IFundContext fundContext, Guid programId, Guid id, CancellationToken ct)
    {
        SupportEntry? entry = await db.SupportEntries.ApplyFundScope(db, fundContext)
            .FirstOrDefaultAsync(x => x.Id == id && x.ProgramId == programId, ct);
        return entry is null ? Result.Failure<SupportEntry>(ProgramErrors.EntryNotFound) : Result.Success(entry);
    }

    public static string Note(SupportEntry e) => e.Kind == SupportKind.Cash
        ? $"{e.Amount:0.00} نقدًا، {FrequencyAr(e.Frequency)}"
        : $"{e.Quantity:0.###} عينيًا، {FrequencyAr(e.Frequency)}";

    public static string FrequencyAr(SupportFrequency f) => f switch
    {
        SupportFrequency.OneTime => "مرة واحدة",
        SupportFrequency.Daily => "يوميًا",
        SupportFrequency.Weekly => "أسبوعيًا",
        SupportFrequency.Monthly => "شهريًا",
        _ => "سنويًا",
    };
}

internal sealed class AddSupportEntryHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, INeedLineDirectory needLines,
    IProductDirectory products) : ICommandHandler<AddSupportEntryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddSupportEntryCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (!EnumInput.TryParseDefined(command.Kind, out SupportKind kind)
            || !EnumInput.TryParseDefined(command.Frequency, out SupportFrequency frequency))
        {
            return DomainErrors.ValueInvalid;
        }

        Result<ProgramEnrollment> enrollment = await SupportEntryRules.EnrollmentAsync(db, fundContext, command.ProgramId, command.EnrollmentId, ct);
        if (enrollment.IsFailure)
        {
            return enrollment.Error;
        }

        Result body = await SupportEntryRules.BodyAsync(db, products, loaded.Value!, kind, command.ProgramItemId, command.Quantity, ct);
        if (body.IsFailure)
        {
            return body.Error;
        }

        Result line = await SupportEntryRules.NeedLineAsync(needLines, currentUser, command.NeedLineId, enrollment.Value!.FamilyId, ct);
        if (line.IsFailure)
        {
            return line.Error;
        }

        Result<SupportEntry> created = SupportEntry.Create(
            command.ProgramId, command.EnrollmentId, command.NeedLineId, kind, command.Amount, command.ProgramItemId, command.Quantity,
            command.StartDate, command.EndDate, frequency, command.Notes).AddTo(db.SupportEntries);
        if (created.IsFailure)
        {
            return created.Error;
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.EntryAdded, created.Value!.Id, SupportEntryRules.Note(created.Value!),
            ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return created.Value!.Id;
    }
}

internal sealed class AddSupportEntryValidator : AbstractValidator<AddSupportEntryCommand>
{
    public AddSupportEntryValidator()
    {
        RuleFor(c => c.EnrollmentId).NotEmpty().WithMessage("اختر المستفيد المسجّل.");
        RuleFor(c => c.Kind).Must(k => EnumInput.TryParseDefined(k, out SupportKind _)).WithMessage("نوع الدعم غير صحيح.");
        RuleFor(c => c.Frequency).Must(f => EnumInput.TryParseDefined(f, out SupportFrequency _)).WithMessage("التكرار غير صحيح.");
        RuleFor(c => c.Amount).PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Quantity).PrecisionScale(18, 3, true).WithMessage("الكمية بثلاث خانات عشرية على الأكثر.");
        RuleFor(c => c.Notes).MaximumLength(SupportProgram.TextMax);
    }
}

/// <summary>The kind and the enrollment stay; a need line is checked only when it changes.</summary>
internal sealed class UpdateSupportEntryHandler(
    FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock, INeedLineDirectory needLines,
    IProductDirectory products) : ICommandHandler<UpdateSupportEntryCommand>
{
    public async Task<Result> HandleAsync(UpdateSupportEntryCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (!EnumInput.TryParseDefined(command.Frequency, out SupportFrequency frequency))
        {
            return DomainErrors.ValueInvalid;
        }

        Result<SupportEntry> found = await SupportEntryRules.LoadAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        SupportEntry entry = found.Value!;
        Result<ProgramEnrollment> enrollment = await SupportEntryRules.EnrollmentAsync(db, fundContext, command.ProgramId, entry.EnrollmentId, ct);
        if (enrollment.IsFailure)
        {
            return enrollment.Error;
        }

        Result body = await SupportEntryRules.BodyAsync(db, products, loaded.Value!, entry.Kind, command.ProgramItemId, command.Quantity, ct);
        if (body.IsFailure)
        {
            return body.Error;
        }

        if (command.NeedLineId != entry.NeedLineId)
        {
            Result line = await SupportEntryRules.NeedLineAsync(needLines, currentUser, command.NeedLineId, enrollment.Value!.FamilyId, ct);
            if (line.IsFailure)
            {
                return line.Error;
            }
        }

        Result updated = entry.Update(
            command.NeedLineId, command.Amount, command.ProgramItemId, command.Quantity, command.StartDate, command.EndDate, frequency,
            command.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        ProgramRules.Record(db, command.ProgramId, ProgramEventKind.EntryUpdated, entry.Id, SupportEntryRules.Note(entry),
            ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class UpdateSupportEntryValidator : AbstractValidator<UpdateSupportEntryCommand>
{
    public UpdateSupportEntryValidator()
    {
        RuleFor(c => c.Frequency).Must(f => EnumInput.TryParseDefined(f, out SupportFrequency _)).WithMessage("التكرار غير صحيح.");
        RuleFor(c => c.Amount).PrecisionScale(18, 2, true).WithMessage("المبلغ بخانتين عشريتين على الأكثر.");
        RuleFor(c => c.Quantity).PrecisionScale(18, 3, true).WithMessage("الكمية بثلاث خانات عشرية على الأكثر.");
        RuleFor(c => c.Notes).MaximumLength(SupportProgram.TextMax);
    }
}

/// <summary>Pause, resume (the enrollment must still be live) or end (its end date becomes today at the latest).</summary>
internal sealed class SupportEntryActionHandler(FinanceDbContext db, IFundContext fundContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<SupportEntryActionCommand>
{
    public async Task<Result> HandleAsync(SupportEntryActionCommand command, CancellationToken ct)
    {
        Result<SupportProgram> loaded = await ProgramRules.LockOpenAsync(db, fundContext, command.ProgramId, ct);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        Result<SupportEntry> found = await SupportEntryRules.LoadAsync(db, fundContext, command.ProgramId, command.Id, ct);
        if (found.IsFailure)
        {
            return found.Error;
        }

        SupportEntry entry = found.Value!;
        if (command.Action == "resume")
        {
            Result<ProgramEnrollment> enrollment = await SupportEntryRules.EnrollmentAsync(db, fundContext, command.ProgramId, entry.EnrollmentId, ct);
            if (enrollment.IsFailure)
            {
                return enrollment.Error;
            }
        }

        (Result result, ProgramEventKind kind) = command.Action switch
        {
            "pause" => (entry.Pause(), ProgramEventKind.EntryPaused),
            "resume" => (entry.Resume(), ProgramEventKind.EntryResumed),
            _ => (entry.End(ProgramRules.Today(clock)), ProgramEventKind.EntryEnded),
        };
        if (result.IsFailure)
        {
            return result;
        }

        ProgramRules.Record(db, command.ProgramId, kind, entry.Id, null, ProgramRules.UserId(currentUser), clock);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal sealed class SupportEntryActionValidator : AbstractValidator<SupportEntryActionCommand>
{
    public SupportEntryActionValidator() =>
        RuleFor(c => c.Action).Must(a => a is "pause" or "resume" or "end").WithMessage("الإجراء غير صحيح.");
}
