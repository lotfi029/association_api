namespace Hr.Domain.Enums;

/// <summary>
/// LEAVE-2. The owner's three request shapes, replacing the deleted <c>LeaveType</c> lookup table
/// entirely - there is no admin-configurable "type" anymore, just these three fixed kinds, each
/// with its own validation and its own contribution to <c>GET /api/leaves/summary</c>.
/// <c>AnnualVacation</c> deducts from the employee's entitlement; <c>UnpaidVacation</c> does not,
/// but is still recorded and still blocks the same calendar days via the vacation exclusion
/// constraint; <c>HourlyPermission</c> is a same-day partial absence, capped per request and per
/// month by <see cref="SettingKeys"/>'s <c>Leave.Permission.*</c> settings.
/// </summary>
internal enum LeaveKind
{
    AnnualVacation = 1,
    UnpaidVacation = 2,
    HourlyPermission = 3,
}
