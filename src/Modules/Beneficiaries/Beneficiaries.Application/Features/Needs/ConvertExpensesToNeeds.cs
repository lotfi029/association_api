using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.CaseData;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

internal sealed class ConvertExpensesToNeedsValidator : AbstractValidator<ConvertExpensesToNeedsCommand>
{
    public const int MaxLines = 50;

    public ConvertExpensesToNeedsValidator()
    {
        RuleFor(c => c.Lines).NotEmpty().WithMessage("اختر مصروفًا واحدًا على الأقل.");
        RuleFor(c => c.Lines).Must(l => l is null || l.Select(x => x.ExpenseLineId).Distinct().Count() == l.Count)
            .WithMessage("المصروف مكرر في الطلب.");
        RuleForEach(c => c.Lines).ChildRules(l =>
        {
            l.RuleFor(x => x.ExpenseLineId).NotEmpty().WithMessage("اختر المصروف.");
            l.RuleFor(x => x.AfterConvert)
                .Must(a => a is ExpenseAfterConvertNames.Keep or ExpenseAfterConvertNames.CompleteNow or ExpenseAfterConvertNames.CompleteWithNeed)
                .WithMessage("اختر ما يحدث للمصروف بعد التحويل.");
            l.RuleFor(x => x.Need).NotNull().WithMessage("بيانات الاحتياج مطلوبة.").SetValidator(new NeedInputValidator());
        });
    }
}

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/families/{id}/expenses/to-needs</c> (04, D26-D28): all or nothing.
/// Every row is checked - the line is one of this family's expense lines, Open, with no Draft need made from it, and its
/// <see cref="NeedInput"/> passes the same rules as a create (<see cref="NeedInputResolver"/>, not copied) - and either every
/// need is created (Draft, linked to its line) or none, with the refused rows in <c>extensions.rows</c>. «يُعلَّم مكتملًا
/// الآن» completes the line in the same transaction. Takes the family key (every expense-line writer takes it).</summary>
internal sealed class ConvertExpensesToNeedsHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, NeedSources sources)
    : ICommandHandler<ConvertExpensesToNeedsCommand, IReadOnlyList<NeedCreated>>
{
    public async Task<Result<IReadOnlyList<NeedCreated>>> HandleAsync(ConvertExpensesToNeedsCommand command, CancellationToken ct = default)
    {
        if (command.Lines.Count > ConvertExpensesToNeedsValidator.MaxLines)
        {
            return CaseDataErrors.NeedConvertTooMany;
        }

        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        Result family = await NeedFamily.CheckWritableAsync(db, command.FamilyId, ct);
        if (family.IsFailure)
        {
            return family.Error;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        List<ConvertRow> rows = await CheckRowsAsync(command, today, ct);
        if (rows.Any(r => r.Error is not null))
        {
            return Refused(rows);
        }

        Result<List<NeedCreated>> created = await CreateAsync(command.FamilyId, rows, today, ct);
        if (created.IsFailure)
        {
            return created.Error;
        }

        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, command.FamilyId, ct);
        return created.Value!;
    }

    private async Task<List<ConvertRow>> CheckRowsAsync(ConvertExpensesToNeedsCommand command, DateOnly today, CancellationToken ct)
    {
        Guid[] lineIds = [.. command.Lines.Select(l => l.ExpenseLineId)];
        Dictionary<Guid, FamilyExpense> lines = await db.FamilyExpenses
            .Where(l => lineIds.Contains(l.Id) && l.FamilyId == command.FamilyId).ToDictionaryAsync(l => l.Id, ct);
        // F4 / 08 §3.3: a medical Draft need is not named to a caller without Members.Health - the line answers the generic
        // Expense.CannotConvert (the line can't take a second Draft need: UX_Needs_SourceExpense_Open).
        bool health = currentUser.HasHealth();
        IQueryable<Guid> sensitive = SensitiveNeeds.CategoryIds(db);
        Dictionary<Guid, string?> openNeeds = await db.Needs.AsNoTracking()
            .Where(n => n.Status == NeedStatus.Draft && n.SourceExpenseLineId != null && lineIds.Contains(n.SourceExpenseLineId.Value))
            .Select(n => new { Line = n.SourceExpenseLineId!.Value, Number = health || !sensitive.Contains(n.CategoryId) ? n.Number : null })
            .ToDictionaryAsync(n => n.Line, n => n.Number, ct);
        var resolver = new NeedInputResolver(db, currentUser, sources);
        var rows = new List<ConvertRow>(command.Lines.Count);
        foreach (ExpenseToNeedLine input in command.Lines)
        {
            Error? lineError = LineError(lines.GetValueOrDefault(input.ExpenseLineId), openNeeds.TryGetValue(input.ExpenseLineId, out string? number), number);
            Result<NeedFields> fields = lineError is null
                ? await resolver.ResolveAsync(command.FamilyId, input.Need, null, today, ct)
                : lineError;
            rows.Add(new ConvertRow(input, lines.GetValueOrDefault(input.ExpenseLineId), fields.IsSuccess ? fields.Value : null, fields.IsFailure ? fields.Error : null));
        }

        return rows;
    }

    /// <summary>04: the line is this family's (404 otherwise, never revealing another family's line), Open (D28), and has no
    /// Draft need yet (D27).</summary>
    private static Error? LineError(FamilyExpense? line, bool hasOpenNeed, string? openNeedNumber)
    {
        if (line is null)
        {
            return CaseDataErrors.MoneyLineNotFound;
        }

        if (line.Status != FamilyExpenseStatus.Open)
        {
            return CaseDataErrors.ExpenseLineNotOpen;
        }

        if (!hasOpenNeed)
        {
            return null;
        }

        return openNeedNumber is null ? CaseDataErrors.ExpenseCannotConvert : CaseDataErrors.ExpenseHasOpenNeed(openNeedNumber);
    }

    private async Task<Result<List<NeedCreated>>> CreateAsync(Guid familyId, List<ConvertRow> rows, DateOnly today, CancellationToken ct)
    {
        var author = Guid.Parse(currentUser.UserId!);
        var created = new List<NeedCreated>(rows.Count);
        foreach (ConvertRow row in rows)
        {
            string number = await NeedNumbers.NextAsync(db, today, ct);
            var creation = new NeedCreation(number, familyId, author, row.Fields!, today);
            bool completesWithNeed = row.Input.AfterConvert == ExpenseAfterConvertNames.CompleteWithNeed;
            Result<Need> need = Need.CreateFromExpense(creation, row.Line!.Id, completesWithNeed);
            Result completed = need.IsSuccess && row.Input.AfterConvert == ExpenseAfterConvertNames.CompleteNow
                ? row.Line.Complete(today)
                : Result.Success();
            if (need.IsFailure || completed.IsFailure)
            {
                return need.IsFailure ? need.Error : completed.Error; // a failure Result rolls the whole request back
            }

            db.Needs.Add(need.Value!);
            created.Add(new NeedCreated(need.Value!.Id, number));
        }

        return created;
    }

    /// <summary>The first refused row's error, with every refused row as <c>{ index, code }</c>.</summary>
    private static Error Refused(List<ConvertRow> rows)
    {
        List<Dictionary<string, object?>> refused = [.. rows
            .Select((r, i) => (r.Error, i))
            .Where(x => x.Error is not null)
            .Select(x => new Dictionary<string, object?> { ["index"] = x.i, ["code"] = x.Error!.Code })];
        Error first = rows.First(r => r.Error is not null).Error!;
        return first with { Extensions = new Dictionary<string, object?> { ["rows"] = refused } };
    }

    private sealed record ConvertRow(ExpenseToNeedLine Input, FamilyExpense? Line, NeedFields? Fields, Error? Error);
}
