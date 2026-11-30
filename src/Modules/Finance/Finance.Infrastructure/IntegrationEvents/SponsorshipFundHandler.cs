using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Finance.Contracts.Events;
using Finance.Domain.Funds;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SharedKernel;

namespace Finance.Infrastructure.IntegrationEvents;

/// <summary>SPN: creates the fund a sponsorship asked for (<see cref="SponsorshipFundRequested"/>). Never throws for a business
/// reason: an existing id is a no-op; a code already taken by another fund is logged and nothing is created (the sponsorship
/// shows the fund as missing). Stages only - <c>InboxDedupeDecorator</c> owns the commit.</summary>
internal sealed class SponsorshipFundHandler(FinanceDbContext db, ILogger<SponsorshipFundHandler> logger) : IIntegrationEventHandler<SponsorshipFundRequested>
{
    public async Task HandleAsync(SponsorshipFundRequested @event, CancellationToken ct)
    {
        if (await db.Funds.AnyAsync(f => f.Id == @event.FundId, ct))
        {
            return;
        }

        string code = @event.Code.Trim().ToUpperInvariant();
        if (await db.Funds.AnyAsync(f => f.Code == code, ct))
        {
            logger.LogWarning("Sponsorship fund {Code}: the code is taken by another fund - not created", code);
            return;
        }

        Result<Fund> fund = Fund.CreateWithId(@event.FundId, code, @event.NameAr, "أُنشئ تلقائيًا لكفالة").AddTo(db.Funds);
        if (fund.IsFailure)
        {
            logger.LogWarning("Sponsorship fund {Code}: {Error}", code, fund.Error.Code);
        }
    }
}
