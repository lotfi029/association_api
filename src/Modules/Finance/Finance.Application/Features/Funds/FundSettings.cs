using System.Text.Json;
using BuildingBlocks;
using BuildingBlocks.Auditing;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Domain.Errors;
using Finance.Domain.Funds;
using Finance.Infrastructure;
using Finance.Infrastructure.Access;
using Hr.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Application.Features.Funds;

/// <summary>Finance.Funds.AllowNegative. A change is logged with who and when (<see cref="Fund"/> is audited).</summary>
internal sealed class SetFundAllowNegativeHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetFundAllowNegativeCommand>
{
    public async Task<Result> HandleAsync(SetFundAllowNegativeCommand command, CancellationToken ct = default)
    {
        Fund? fund = await db.Funds.ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (fund is null)
        {
            return Result.Failure(FinanceErrors.FundNotFound);
        }

        if (fund.IsPocket)
        {
            return Result.Failure(FinanceErrors.PocketSettings);
        }

        fund.SetAllowNegative(command.AllowNegative);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>Finance.Funds.Manage. A stopped fund may name a module another one serves: the rule is checked when it starts again.</summary>
internal sealed class SetFundModuleHandler(FinanceDbContext db, IFundContext fundContext) : ICommandHandler<SetFundModuleCommand>
{
    public async Task<Result> HandleAsync(SetFundModuleCommand command, CancellationToken ct = default)
    {
        Result<FundModule?> module = FundModules.Parse(command.Module);
        if (module.IsFailure)
        {
            return module.Error;
        }

        await FundModules.LockAsync(db, ct);
        Fund? fund = await db.Funds.ApplyFundScope(fundContext).FirstOrDefaultAsync(f => f.Id == command.Id, ct);
        if (fund is null)
        {
            return Result.Failure(FinanceErrors.FundNotFound);
        }

        if (fund.IsPocket)
        {
            return Result.Failure(FinanceErrors.PocketSettings);
        }

        if (fund.ServesModule == FundModule.Sponsorships && module.Value != FundModule.Sponsorships
            && await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.ParentFundId == fund.Id && f.IsActive, ct))
        {
            return Result.Failure(FinanceErrors.FundHasPockets);
        }

        if (fund.IsActive)
        {
            Result free = await FundModules.CheckFreeAsync(db, fundContext, module.Value, fund.Id, ct);
            if (free.IsFailure)
            {
                return free;
            }
        }

        fund.Serve(module.Value);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>"One active fund at most serves a module", in one place.</summary>
internal static class FundModules
{
    private const long NamespaceTag = 0x4653; // "FS"

    /// <summary>One key for every module: taken before the fund is read, so two funds can't both find a module free.</summary>
    public static Task LockAsync(FinanceDbContext db, CancellationToken ct) =>
        AdvisoryLock.AcquireXactAsync(db, [AdvisoryLockKey.For(NamespaceTag, Guid.Empty)], ct);

    public static Result<FundModule?> Parse(string? module) =>
        string.IsNullOrWhiteSpace(module) ? Result.Success<FundModule?>(null)
        : EnumInput.TryParseDefined(module, out FundModule parsed) ? Result.Success<FundModule?>(parsed)
        : Result.Failure<FundModule?>(FinanceErrors.FundModuleInvalid);

    /// <summary>Under <see cref="LockAsync"/>. The other fund is looked for in every fund, but named only to a caller who may see it.</summary>
    public static async Task<Result> CheckFreeAsync(FinanceDbContext db, IFundContext fundContext, FundModule? module, Guid? fundId, CancellationToken ct)
    {
        if (module is not FundModule wanted)
        {
            return Result.Success();
        }

        var other = await db.Funds.AsNoTracking()
            .Where(f => f.ServesModule == wanted && f.IsActive && f.Id != fundId)
            .Select(f => new { f.Id, f.NameAr }).FirstOrDefaultAsync(ct);
        return other is null ? Result.Success()
            : await db.Funds.ApplyFundScope(fundContext).AnyAsync(f => f.Id == other.Id, ct)
                ? Result.Failure(FinanceErrors.FundModuleTaken(other.NameAr))
                : Result.Failure(FinanceErrors.FundModuleTakenHidden);
    }
}

/// <summary>Finance.Funds.View. One fund in scope (else 404): what changed in it, by whom and when, from the audit rows written with
/// each change.</summary>
internal sealed class GetFundChangesHandler(FinanceDbContext db, IFundContext fundContext, IEmployeeDirectory employees)
    : IQueryHandler<GetFundChangesQuery, IReadOnlyList<FundChange>>
{
    private static readonly string[] Fields =
        [nameof(Fund.NameAr), nameof(Fund.IsActive), nameof(Fund.AllowNegative), nameof(Fund.ServesModule)];

    public async Task<Result<IReadOnlyList<FundChange>>> HandleAsync(GetFundChangesQuery query, CancellationToken ct = default)
    {
        Result scope = await FundScopeGuard.EnsureFundInScopeAsync(db, fundContext, query.FundId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<FundChange>>(scope.Error);
        }

        string entityId = query.FundId.ToString();
        List<AuditLog> audits = await db.Set<AuditLog>().AsNoTracking()
            .Where(a => a.EntityName == nameof(Fund) && a.EntityId == entityId)
            .OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id).ToListAsync(ct);
        Guid[] people = [.. audits.Select(a => Guid.TryParse(a.UserId, out Guid g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct()];
        var names = (await employees.GetAsync(people, ct)).ToDictionary(e => e.Id, e => e.FullNameAr);

        return Result.Success<IReadOnlyList<FundChange>>([.. audits.SelectMany(a =>
        {
            Guid? who = Guid.TryParse(a.UserId, out Guid g) ? g : null;
            string? name = who is Guid w ? names.GetValueOrDefault(w) : null;
            DateTime at = a.Timestamp.UtcDateTime;
            Dictionary<string, JsonElement> old = Read(a.OldValues), now = Read(a.NewValues);
            if (a.Action == AuditAction.Create)
            {
                // A setting chosen while the fund was made is a line of its own, above the first one.
                return new[] { nameof(Fund.AllowNegative), nameof(Fund.ServesModule) }
                    .Select(field => new FundChange(at, field, null, Text(field, now.GetValueOrDefault(field)), who, name))
                    .Where(c => c.To is not (null or "false"))
                    .Append(new FundChange(at, "Created", null, null, who, name));
            }

            return Fields.Where(now.ContainsKey)
                .Select(field => new FundChange(at, field, Text(field, old.GetValueOrDefault(field)), Text(field, now[field]), who, name));
        })]);
    }

    private static Dictionary<string, JsonElement> Read(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? [];

    private static string? Text(string field, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number when field == nameof(Fund.ServesModule) => ((FundModule)value.GetByte()).ToString(),
        JsonValueKind.String => value.GetString(),
        _ => null,
    };
}
