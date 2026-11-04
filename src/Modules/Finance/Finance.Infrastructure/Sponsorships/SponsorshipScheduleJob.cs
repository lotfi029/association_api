using BuildingBlocks;
using Finance.Domain.Enums;
using Finance.Domain.Sponsorships;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Sponsorships;

/// <summary>
/// BS-A5 (A4): keeps every ACTIVE open-ended sponsorship's schedule 12 months ahead (<see cref="SponsorshipScheduleExtender"/>).
/// The <c>MealExpiryWriteOffJob</c> shape: a <see cref="BackgroundService"/> gated by <see cref="BackgroundLoops.Enabled"/>,
/// ticking every <c>Finance:SponsorshipScheduleJobTickSeconds</c> (default 60) and running at most once per
/// <c>Finance:SponsorshipScheduleJobIntervalMinutes</c> (default 1440 - daily; the first tick after boot always runs).
/// <para>
/// <b>One sponsorship per scope and transaction (R2).</b> Candidates are found without a lock; each is then taken with the
/// payment approval's own order - the sponsorship row <c>FOR UPDATE</c>, then its installments <c>FOR UPDATE</c> by id - and
/// re-read: still Active, still open-ended, then extended and committed. The job holds no document or account lock, so it
/// never waits on an approval in the reverse order. A Suspended sponsorship is skipped (Resume extends it); a Cancelled or
/// Completed one is never extended. Open-ended sponsorships are never completed automatically.
/// </para>
/// <para><b>AMS0002-exempt, per-method</b> - system-wide background work with no caller to scope by (the
/// <c>LoanRepackSeeder</c> shape); on Finance's non-handler list.</para>
/// <para><b>BS-A8 (review M5): one failure never stops the run.</b> Each sponsorship is tried on its own: an exception is
/// logged with the sponsorship id and counted, and the run goes on to the next. When any failed, the next run is due within
/// <c>Finance:SponsorshipScheduleJobRetryMinutes</c> (default 5) instead of the full interval.</para>
/// </summary>
internal sealed partial class SponsorshipScheduleJob(
    IServiceScopeFactory scopeFactory, TimeProvider timeProvider, IConfiguration configuration, ILogger<SponsorshipScheduleJob> logger) : BackgroundService
{
    private DateTimeOffset _nextRunAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!BackgroundLoops.Enabled(configuration))
        {
            return;
        }

        int tickSeconds = Math.Max(1, configuration.GetValue("Finance:SponsorshipScheduleJobTickSeconds", 60));
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(tickSeconds));
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CheckAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Host shutting down - the loop condition ends the loop.
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Sponsorship schedule extension cycle failed");
            }
        }
    }

#pragma warning disable AMS0002 // BS-A5: system-wide background work, no caller to scope by; see the class doc comment.
    public async Task CheckAsync(CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (now < _nextRunAt)
        {
            return;
        }

        int intervalMinutes = configuration.GetValue("Finance:SponsorshipScheduleJobIntervalMinutes", 1440);
        int retryMinutes = configuration.GetValue("Finance:SponsorshipScheduleJobRetryMinutes", 5);
        _nextRunAt = now + TimeSpan.FromMinutes(intervalMinutes);
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly horizon = SponsorshipScheduleBuilder.RollingHorizon(today);

        List<Guid> candidates;
        await using (AsyncServiceScope probe = scopeFactory.CreateAsyncScope())
        {
            FinanceDbContext probeDb = probe.ServiceProvider.GetRequiredService<FinanceDbContext>();
            // An Active open-ended sponsorship whose last generated period starts before the horizon may need a row (the
            // extender decides exactly - this only narrows the scan).
            candidates = await probeDb.Sponsorships.AsNoTracking()
                .Where(s => s.Status == SponsorshipStatus.Active && s.EndDate == null && s.Model == SponsorshipModel.Legacy) // SPM (M4)
                .Where(s => !probeDb.SponsorshipInstallments.Any(i => i.SponsorshipId == s.Id && i.PeriodStart > horizon))
                .OrderBy(s => s.Id)
                .Select(s => s.Id)
                .ToListAsync(ct);
        }

        int sponsorships = 0, rows = 0, failures = 0;
        foreach (Guid id in candidates)
        {
            try
            {
                int added = await ExtendOneAsync(id, today, ct);
                if (added > 0)
                {
                    sponsorships++;
                    rows += added;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // M5: log it and go on - every other candidate is still extended this run.
                failures++;
                LogFailure(logger, ex, id);
            }
        }

        if (failures > 0)
        {
            DateTimeOffset retryAt = now + TimeSpan.FromMinutes(retryMinutes);
            if (retryAt < _nextRunAt)
            {
                _nextRunAt = retryAt;
            }
        }

        LogRun(logger, candidates.Count, sponsorships, rows, failures);
    }

    private async Task<int> ExtendOneAsync(Guid sponsorshipId, DateOnly today, CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        FinanceDbContext db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        // The payment approval's order (SponsorshipLedger.LockAsync): the sponsorship row, then its installments by id.
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"Sponsorships\" WHERE \"Id\" = {sponsorshipId} FOR UPDATE").ToListAsync(ct);
        await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM fin.\"SponsorshipInstallments\" WHERE \"SponsorshipId\" = {sponsorshipId} ORDER BY \"Id\" FOR UPDATE")
            .ToListAsync(ct);

        Sponsorship? sponsorship = await db.Sponsorships.FirstOrDefaultAsync(s => s.Id == sponsorshipId, ct);
        if (sponsorship is null || sponsorship.Status != SponsorshipStatus.Active || sponsorship.EndDate is not null)
        {
            await transaction.RollbackAsync(ct);
            return 0;
        }

        List<SponsorshipInstallment> installments = await db.SponsorshipInstallments.Where(i => i.SponsorshipId == sponsorshipId).ToListAsync(ct);
        int added = SponsorshipScheduleExtender.Extend(db, sponsorship, installments, today);
        if (added == 0)
        {
            await transaction.RollbackAsync(ct);
            return 0;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return added;
    }
#pragma warning restore AMS0002

    [LoggerMessage(Level = LogLevel.Information,
        Message = "SponsorshipScheduleJob: {Candidates} candidate(s), extended {Sponsorships} sponsorship(s) by {Rows} installment(s), {Failures} failure(s).")]
    private static partial void LogRun(ILogger logger, int candidates, int sponsorships, int rows, int failures);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sponsorship schedule extension failed for sponsorship {SponsorshipId}; it is retried on the next run.")]
    private static partial void LogFailure(ILogger logger, Exception ex, Guid sponsorshipId);
}
