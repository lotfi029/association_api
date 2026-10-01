using BuildingBlocks.Outbox;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Api;

/// <summary>
/// RV2 (X-L8): the readiness check behind <c>/health/ready</c>. <c>/health</c> stays liveness only (the
/// process answers); readiness also needs the database, so a load balancer or a deploy script doesn't
/// route traffic to an API whose Postgres is down. One cheap round trip on the shared context.
/// </summary>
internal sealed class DatabaseHealthCheck(SharedDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The database is not reachable.");
}
