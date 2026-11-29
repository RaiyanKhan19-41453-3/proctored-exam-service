using System.Security.Cryptography;
using System.Text.Json;
using ExamService.Application.Common;
using ExamService.Application.DTOs;
using ExamService.Domain.Common;
using ExamService.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ExamService.Application.Features.Reports;

public sealed record PublishResults(Guid ExamId, bool IncludeFlagged = false) : IRequest<int>, IRequiresTenant;

public sealed class PublishResultsHandler(IAppDbContext db, ITenantContext current) : IRequestHandler<PublishResults, int>
{
    public async Task<int> Handle(PublishResults request, CancellationToken ct)
    {
        // Only eligible, not-yet-claimed reports take part in this publication. They stay
        // tracked so the claim and the outbox row commit in a single SaveChangesAsync.
        var claims = await db.Set<EvaluationReport>()
            .Where(r => r.ExamId == request.ExamId && r.PublishedAt == null &&
                        (r.Decision == ReviewDecision.Approved ||
                         (request.IncludeFlagged && r.Decision == ReviewDecision.Flagged)))
            .OrderBy(r => r.Id)
            .ToListAsync(ct);
        if (claims.Count == 0) return 0;

        var now = DateTimeOffset.UtcNow;
        foreach (var report in claims) report.PublishedAt = now;

        // Incremental publishes must only notify candidates claimed by *this* operation.
        // One entry per candidate keeps PublishedCount, CandidateIds and Scores in step.
        var scores = claims.GroupBy(r => r.CandidateId)
            .Select(g => new { CandidateId = g.Key, Score = g.First().TotalScore })
            .OrderBy(s => s.CandidateId)
            .ToList();
        var candidateIds = scores.Select(s => s.CandidateId).ToList();

        var eventId = EventIdFor(current.TenantId, request.ExamId, candidateIds);
        var payload = JsonSerializer.Serialize(new
        {
            EventId = eventId,
            TenantId = current.TenantId,
            ExamId = request.ExamId,
            PublishedCount = scores.Count,
            CandidateIds = candidateIds,
            Scores = scores,
        });

        // The deterministic id makes the outbox row idempotent. Together with the
        // PublishedAt concurrency check it prevents duplicate rows under concurrent calls.
        if (!await db.Set<OutboxMessage>().AnyAsync(m => m.Id == eventId, ct))
            db.Set<OutboxMessage>().Add(new OutboxMessage(eventId)
            {
                TenantId = current.TenantId,
                EventType = EventTypes.ResultsPublished,
                PayloadJson = payload,
                OccurredAt = now,
            });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another publish claimed one of these reports first; nothing was committed.
            return 0;
        }
        catch (DbUpdateException)
        {
            // Another publish already inserted the same deterministic outbox row.
            return 0;
        }
        return scores.Count;
    }

    /// <summary>Stable event identity for the exact set of candidates claimed by a publish.</summary>
    private static Guid EventIdFor(Guid tenantId, Guid examId, IReadOnlyList<Guid> candidateIds)
    {
        var input = new byte[16 * (2 + candidateIds.Count)];
        tenantId.TryWriteBytes(input.AsSpan(0, 16));
        examId.TryWriteBytes(input.AsSpan(16, 16));
        for (var i = 0; i < candidateIds.Count; i++)
            candidateIds[i].TryWriteBytes(input.AsSpan(32 + i * 16, 16));
        return new Guid(SHA256.HashData(input).AsSpan(0, 16));
    }
}

public sealed record GetMyResult(Guid AttemptId) : IRequest<ResultResponse?>, IRequiresTenant;

public sealed class GetMyResultHandler(IAppDbContext db, ITenantContext current) : IRequestHandler<GetMyResult, ResultResponse?>
{
    public async Task<ResultResponse?> Handle(GetMyResult request, CancellationToken ct)
    {
        await db.OwnedAsync(current, request.AttemptId, ct, allowPrivileged: true);
        var report = await db.Set<EvaluationReport>().AsNoTracking()
            .FirstOrDefaultAsync(r => r.AttemptId == request.AttemptId, ct);
        if (report is null || report.PublishedAt is null) return null;
        return new ResultResponse(report.Id, report.TotalScore, report.IntegrityScore,
            report.Decision, true, report.AiSummary);
    }
}
