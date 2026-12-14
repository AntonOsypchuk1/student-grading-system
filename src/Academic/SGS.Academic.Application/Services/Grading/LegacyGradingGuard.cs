using Microsoft.EntityFrameworkCore;
using SGS.DbContext.Data;

namespace SGS.Application.Services.Grading;

/// <summary>Prevents the remaining legacy HTTP write paths from bypassing the atomic review audit.</summary>
public sealed class LegacyGradingGuard(AppDbContext db)
{
    public async Task<T?> RunAnalysisAsync<T>(Guid documentId, Func<Task<T>> analyze, CancellationToken token)
        where T : class
    {
        // Until legacy analysis is retired, serialize its admission and completion with atomic job
        // admission. Existing legacy grades are not modified by this guard.
        await AtomicEvaluationAdmission.Gate.WaitAsync(token);
        try
        {
            if (await db.AtomicEvaluationJobs.AnyAsync(j => j.DocumentId == documentId, token))
            {
                return null;
            }

            return await analyze();
        }
        finally
        {
            AtomicEvaluationAdmission.Gate.Release();
        }
    }

    public Task<bool> IsAtomicGradeAsync(Guid gradeId, CancellationToken token) =>
        db.AtomicGradeReviews.AnyAsync(r => r.GradeId == gradeId, token);
}
