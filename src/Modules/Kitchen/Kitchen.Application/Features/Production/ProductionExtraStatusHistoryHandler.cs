using BuildingBlocks;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

/// <summary>
/// KX (plan §2.3): the ONE writer of <see cref="ProductionExtraStatusHistory"/> - the shape of
/// <see cref="ProductionOrderStatusHistoryHandler"/>. Every status change (and same-status note) of a
/// <see cref="ProductionExtra"/> raises <see cref="ProductionExtraStatusChanged"/>; this handler adds the row in the
/// same transaction. A system change (auto-approval, a purchase order closed short or cancelled), or one with no
/// signed-in caller, carries no employee.
/// </summary>
internal sealed class ProductionExtraStatusHistoryHandler(KitchenDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IDomainEventHandler<ProductionExtraStatusChanged>
{
    public Task Handle(ProductionExtraStatusChanged domainEvent, CancellationToken ct)
    {
        Guid? employeeId = !domainEvent.BySystem && Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;
        db.ProductionExtraStatusHistory.Add(ProductionExtraStatusHistory.Record(
            domainEvent.ExtraId, domainEvent.FromStatus, domainEvent.ToStatus, timeProvider.GetUtcNow().UtcDateTime, employeeId, domainEvent.Note));
        return Task.CompletedTask;
    }
}
