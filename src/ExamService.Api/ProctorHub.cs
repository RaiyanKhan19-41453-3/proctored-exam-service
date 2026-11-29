using CoachingPlatform.Shared;
using ExamService.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ExamService.Api;

[Authorize(Roles = "Admin,Teacher,Examiner")]
public sealed class ProctorHub(AppDbContext db) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirst("tenant_id")?.Value, out var tenantId))
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, $"tenant:{tenantId:N}");

        var query = Context.GetHttpContext()?.Request.Query;
        var examRaw = query?["examId"].ToString();
        if (Guid.TryParse(examRaw, out var examId) &&
            await db.Exams.IgnoreQueryFilters().AnyAsync(e => e.Id == examId && e.TenantId == tenantId))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"tenant:{tenantId:N}:exam:{examId:N}");

        var attemptRaw = query?["attemptId"].ToString();
        if (Guid.TryParse(attemptRaw, out var attemptId) &&
            await db.Attempts.IgnoreQueryFilters().AnyAsync(a => a.Id == attemptId && a.TenantId == tenantId))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"tenant:{tenantId:N}:attempt:{attemptId:N}");

        await base.OnConnectedAsync();
    }
}
