using BuildingBlocks.Events;
using Finance.Contracts.Events;
using Finance.Domain.Funds;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>SPN: makes the pocket a sponsorship program asked for, or gives it the program's new name
/// (<see cref="SponsorshipFundRequested"/>). Stages only - <c>InboxDedupeDecorator</c> owns the commit.</summary>
internal sealed class SponsorshipFundHandler(FinanceDbContext db, ILogger<SponsorshipFundHandler> logger) : IIntegrationEventHandler<SponsorshipFundRequested>
{
    public async Task HandleAsync(SponsorshipFundRequested @event, CancellationToken ct)
    {
        Fund fund = await SponsorshipPockets.EnsureAsync(db, @event.FundId, @event.Code, @event.NameAr, ct);
        string name = SponsorshipPockets.NameFor(@event.NameAr);
        Result named = fund.IsPocket && fund.NameAr != name ? fund.Update(name, fund.Notes) : Result.Success();
        if (named.IsFailure)
        {
            logger.LogWarning("Sponsorship pocket {Code}: {Error}", fund.Code, named.Error.Code);
        }
    }
}
