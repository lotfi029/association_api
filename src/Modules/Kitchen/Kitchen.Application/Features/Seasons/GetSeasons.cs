using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Seasons;

internal sealed class GetSeasonsValidator : AbstractValidator<GetSeasonsQuery>
{
    public GetSeasonsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<SeasonStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("حالة الموسم غير صحيحة.");
}

/// <summary>Kitchen.Seasons.View. SE-A1: the caller's kitchens' seasons, newest start first.</summary>
internal sealed class GetSeasonsHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetSeasonsQuery, IReadOnlyList<SeasonSummary>>
{
    public async Task<Result<IReadOnlyList<SeasonSummary>>> HandleAsync(GetSeasonsQuery query, CancellationToken ct = default)
    {
        IQueryable<Season> seasons = db.Seasons.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } kitchenId)
        {
            seasons = seasons.Where(s => s.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out SeasonStatus status))
        {
            seasons = seasons.Where(s => s.Status == status);
        }

        var rows = await seasons
            .Join(db.Kitchens, s => s.KitchenId, k => k.Id, (s, k) => new { Season = s, KitchenNameAr = k.NameAr })
            .OrderByDescending(x => x.Season.StartDate).ThenByDescending(x => x.Season.Code)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SeasonSummary>>([.. rows.Select(x => new SeasonSummary(
            x.Season.Id, x.Season.Code, x.Season.NameAr, x.Season.KitchenId, x.KitchenNameAr, x.Season.StartDate, x.Season.EndDate,
            x.Season.Status.ToString(), x.Season.ClosedAtUtc))]);
    }
}

/// <summary>Kitchen.Seasons.View. Out of scope → 404.</summary>
internal sealed class GetSeasonHandler(KitchenDbContext db, IKitchenContext kitchenContext) : IQueryHandler<GetSeasonQuery, SeasonDetail>
{
    public async Task<Result<SeasonDetail>> HandleAsync(GetSeasonQuery query, CancellationToken ct = default)
    {
        var row = await db.Seasons.ApplyKitchenScope(kitchenContext)
            .Where(s => s.Id == query.Id)
            .Join(db.Kitchens, s => s.KitchenId, k => k.Id, (s, k) => new { Season = s, KitchenNameAr = k.NameAr, KitchenIsActive = k.IsActive })
            .FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return Result.Failure<SeasonDetail>(SeasonErrors.NotFound);
        }

        Season s = row.Season;
        return Result.Success(new SeasonDetail(
            s.Id, s.Code, s.NameAr, s.KitchenId, row.KitchenNameAr, s.StartDate, s.EndDate, s.Status.ToString(), s.ClosedAtUtc,
            s.ClosedByEmployeeId, s.CloseNotes, row.KitchenIsActive, s.Description, s.CarryOverToSeasonId, s.CancelReason));
    }
}
