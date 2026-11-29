using ExamService.Application.Common;
using ExamService.Application.Features.Reports;
using Hangfire;
using ExamService.Domain.Common;
using ExamService.Application.Features.Sessions;
using ExamService.Application.Features.Anomalies;
using ExamService.Application.Features.Evidence;
using ExamService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ExamService.Api;

internal static class TenantJobs
{
    /// <summary>
    /// Hangfire scopes have no HttpContext, so global filters would see Guid.Empty and hide every row.
    /// Discover tenant ids with filters disabled, then run each job under that tenant's context.
    /// </summary>
    public static async Task RunAsync(IServiceScopeFactory scopes, ILogger logger, string job,
        Func<AppDbContext, Task<List<Guid>>> discover,
        Func<IServiceProvider, Guid, Task> work)
    {
        using var discovery = scopes.CreateScope();
        var db = discovery.ServiceProvider.GetRequiredService<AppDbContextShim>().Context;
        var tenants = await discover(db);
        foreach (var tenantId in tenants)
        {
            using var scope = scopes.CreateScope();
            var current = scope.ServiceProvider.GetRequiredService<StaticTenantContext>();
            current.TenantId = tenantId;
            current.UserId = null;
            current.Roles = ["Examiner"];
            try { await work(scope.ServiceProvider, tenantId); }
            catch (Exception ex) { logger.LogError(ex, "{Job} failed for tenant {TenantId}", job, tenantId); }
        }
    }
}

/// <summary>
/// Generates reports automatically for submitted attempts so examiners only review exceptions.
/// Hangfire storage is this service's own Postgres database.
/// </summary>
public sealed class ReportWorker(IServiceScopeFactory scopes, ILogger<ReportWorker> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task GeneratePendingAsync()
        => await TenantJobs.RunAsync(scopes, logger, "Report generation",
            db => db.Attempts.IgnoreQueryFilters()
                .Where(a => a.Status == AttemptStatus.UnderReview &&
                            !db.Reports.IgnoreQueryFilters().Any(r => r.AttemptId == a.Id))
                .Select(a => a.TenantId).Distinct().ToListAsync(),
            async (sp, _) =>
            {
                var db = sp.GetRequiredService<AppDbContextShim>().Context;
                var sender = sp.GetRequiredService<MediatR.ISender>();
                var pending = await db.Attempts
                    .Where(a => a.Status == AttemptStatus.UnderReview &&
                                !db.Reports.Any(r => r.AttemptId == a.Id))
                    .Select(a => a.Id).Take(100).ToListAsync();
                foreach (var id in pending)
                    await sender.Send(new GenerateReport(id, true));
            });
}

public sealed class AppDbContextShim(Infrastructure.Persistence.AppDbContext context)
{
    public Infrastructure.Persistence.AppDbContext Context => context;
}

public sealed class DeadlineWorker(IServiceScopeFactory scopes, ILogger<DeadlineWorker> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task ExpireAsync()
        => await TenantJobs.RunAsync(scopes, logger, "Deadline expiry",
            db => db.Attempts.IgnoreQueryFilters()
                .Where(a => a.Status == AttemptStatus.InProgress)
                .Select(a => a.TenantId).Distinct().ToListAsync(),
            async (sp, tenantId) =>
            {
                var sender = sp.GetRequiredService<MediatR.ISender>();
                var count = await sender.Send(new ExpireAttempts());
                if (count > 0) logger.LogInformation("Auto-submitted {Count} expired attempts for tenant {TenantId}",
                    count, tenantId);
            });
}

public sealed class AnomalyWorker(IServiceScopeFactory scopes, ILogger<AnomalyWorker> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task DetectAllAsync()
        => await TenantJobs.RunAsync(scopes, logger, "Anomaly detection",
            db => db.Exams.IgnoreQueryFilters()
                .Where(e => e.Status == ExamStatus.Published)
                .Select(e => e.TenantId).Distinct().ToListAsync(),
            async (sp, _) =>
            {
                var db = sp.GetRequiredService<AppDbContextShim>().Context;
                var sender = sp.GetRequiredService<MediatR.ISender>();
                var exams = await db.Exams.Where(e => e.Status == ExamStatus.Published)
                    .Select(e => e.Id).ToListAsync();
                foreach (var exam in exams)
                    await sender.Send(new DetectAnomalies(exam));
            });
}

public sealed class RetentionWorker(IServiceScopeFactory scopes, ILogger<RetentionWorker> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task CleanupAsync()
        => await TenantJobs.RunAsync(scopes, logger, "Evidence retention",
            db => db.Evidence.IgnoreQueryFilters()
                .Where(e => e.ExpiresAt != null && e.ExpiresAt < DateTimeOffset.UtcNow)
                .Select(e => e.TenantId).Distinct().ToListAsync(),
            async (sp, tenantId) =>
            {
                var sender = sp.GetRequiredService<MediatR.ISender>();
                var removed = await sender.Send(new CleanupExpiredEvidence());
                if (removed > 0) logger.LogInformation("Removed {Count} expired evidence records for tenant {TenantId}",
                    removed, tenantId);
            });
}

public sealed class ResultNotificationWorker(IServiceScopeFactory scopes, ILogger<ResultNotificationWorker> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task DispatchAsync()
        => await TenantJobs.RunAsync(scopes, logger, "Result notifications",
            db => db.OutboxMessages.IgnoreQueryFilters()
                .Where(m => m.EventType == EventTypes.ResultsPublished &&
                            m.ProcessedAt == null && m.RetryCount < 5)
                .Select(m => m.TenantId ?? Guid.Empty).Distinct().ToListAsync(),
            async (sp, tenantId) =>
            {
                var sender = sp.GetRequiredService<MediatR.ISender>();
                var sent = await sender.Send(new DispatchResultNotifications(tenantId));
                if (sent > 0) logger.LogInformation("Dispatched {Count} result notifications for tenant {TenantId}",
                    sent, tenantId);
            });
}
