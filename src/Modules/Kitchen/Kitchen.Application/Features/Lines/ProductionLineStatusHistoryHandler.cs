using BuildingBlocks;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Lines;

/// <summary>KV2 (BRD G-6): the one writer of <see cref="ProductionLineStatusHistory"/> - every line status change (creation
/// included) raises <see cref="ProductionLineStatusChanged"/>; this handler stages the row in the same transaction. A system
/// change carries no employee.</summary>
internal sealed class ProductionLineStatusHistoryHandler(KitchenDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IDomainEventHandler<ProductionLineStatusChanged>
{
    public Task Handle(ProductionLineStatusChanged domainEvent, CancellationToken ct)
    {
        Guid? employeeId = !domainEvent.BySystem && Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;
        db.ProductionLineStatusHistory.Add(ProductionLineStatusHistory.Record(
            domainEvent.LineId, domainEvent.From, domainEvent.To, domainEvent.Note, employeeId, timeProvider.GetUtcNow().UtcDateTime));
        return Task.CompletedTask;
    }
}
