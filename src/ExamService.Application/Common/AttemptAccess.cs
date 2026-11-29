using ExamService.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExamService.Application.Common;

public static class AttemptAccess
{
    /// <summary>
    /// Loads an attempt and binds it to the authenticated candidate. Examiner/system bypass is
    /// opt-in and only for read or grading paths — state-changing candidate actions stay bound.
    /// </summary>
    public static async Task<ExamAttempt> OwnedAsync(this IAppDbContext db, ITenantContext current,
        Guid attemptId, CancellationToken ct = default, bool allowPrivileged = false)
    {
        var attempt = await db.Set<ExamAttempt>().FirstOrDefaultAsync(a => a.Id == attemptId, ct)
                      ?? throw new AppException("Attempt not found.", 404);
        var privileged = allowPrivileged &&
                         current.Roles.Any(r => r is "Admin" or "Teacher" or "Examiner");
        if (!privileged && current.UserId != attempt.CandidateId)
            throw new AppException("Not your attempt.", 403);
        return attempt;
    }
}
