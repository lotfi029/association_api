using BuildingBlocks;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// SE-A2 (F6): the ONE writer of <see cref="ProductionOrderStatusHistory"/>. Every status change on a
/// <see cref="ProductionOrder"/> raises <see cref="ProductionOrderStatusChanged"/>; <c>DomainEventDispatcher</c>
/// runs this handler in the same transaction (commands through <c>DomainEventDispatchDecorator</c>, inbox events
/// through <c>InboxDedupeDecorator</c>) and saves. A system change (readiness, top-up) - or one with no signed-in
/// caller - carries no employee.
/// </summary>
internal sealed class ProductionOrderStatusHistoryHandler(KitchenDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IDomainEventHandler<ProductionOrderStatusChanged>
{
    public Task Handle(ProductionOrderStatusChanged domainEvent, CancellationToken ct)
    {
        Guid? employeeId = !domainEvent.BySystem && Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;
        db.ProductionOrderStatusHistory.Add(ProductionOrderStatusHistory.Record(
            domainEvent.OrderId, domainEvent.FromStatus, domainEvent.ToStatus, timeProvider.GetUtcNow().UtcDateTime, employeeId, domainEvent.Note));
        return Task.CompletedTask;
    }
}
