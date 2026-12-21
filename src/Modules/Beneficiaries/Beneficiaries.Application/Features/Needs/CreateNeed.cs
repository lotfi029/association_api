using System.Globalization;
using Beneficiaries.Contracts;
using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain;
using Beneficiaries.Domain.Errors;
using Beneficiaries.Domain.Needs;
using Beneficiaries.Infrastructure;
using Beneficiaries.Infrastructure.Needs;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>Inventory.Beneficiaries.Update. <c>POST /api/families/{id}/needs</c> (04): a Draft need, numbered
/// <c>NED-YYYY-NNNNNN</c>, under the family key (a merge can't move the family away mid-create).</summary>
internal sealed class CreateNeedHandler(
    BeneficiariesDbContext db, ICurrentUser currentUser, TimeProvider timeProvider, NeedSources sources)
    : ICommandHandler<CreateNeedCommand, NeedCreated>
{
    public async Task<Result<NeedCreated>> HandleAsync(CreateNeedCommand command, CancellationToken ct = default)
    {
        await AdvisoryLock.AcquireXactAsync(db, [FamilyLinkLock.KeyFor(command.FamilyId)], ct);
        Result family = await NeedFamily.CheckWritableAsync(db, command.FamilyId, ct);
        if (family.IsFailure)
        {
            return family.Error;
        }

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        Result<NeedFields> fields = await new NeedInputResolver(db, currentUser, sources).ResolveAsync(command.FamilyId, command.Need, null, today, ct);
        if (fields.IsFailure)
        {
            return fields.Error;
        }

        string number = await NeedNumbers.NextAsync(db, today, ct);
        Result<Need> need = Need.Create(new NeedCreation(number, command.FamilyId, Guid.Parse(currentUser.UserId!), fields.Value!, today));
        if (need.IsFailure)
        {
            return need.Error;
        }

        db.Needs.Add(need.Value!);
        await db.SaveChangesAsync(ct);
        await FamilyTotalsService.RecomputeAsync(db, command.FamilyId, ct);
        return new NeedCreated(need.Value!.Id, number);
    }
}

/// <summary>A need is written only on a family that exists and was not merged away (its people and needs moved on).</summary>
internal static class NeedFamily
{
    public static async Task<Result> CheckWritableAsync(BeneficiariesDbContext db, Guid familyId, CancellationToken ct)
    {
        var family = await db.Families.AsNoTracking().Where(f => f.Id == familyId).Select(f => new { f.MergedIntoId }).FirstOrDefaultAsync(ct);
        if (family is null)
        {
            return FamilyErrors.NotFound;
        }

        return family.MergedIntoId is null ? Result.Success() : FamilyErrors.AlreadyMerged;
    }
}

/// <summary>03: <c>NED-YYYY-NNNNNN</c> from <c>ben.need_number_seq</c> (restarted by the NWF migration). The year is the
/// Cairo year of creation; the counter runs on across years, like <c>EXP-</c>.</summary>
internal static class NeedNumbers
{
    public static async Task<string> NextAsync(BeneficiariesDbContext db, DateOnly today, CancellationToken ct)
    {
        string raw = await DocumentNumbering.NextAsync(db, "need_number_seq", "NED", 6, ct);
        return $"NED-{today.Year.ToString(CultureInfo.InvariantCulture)}-{raw[4..]}";
    }
}
