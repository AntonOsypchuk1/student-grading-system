namespace SGS.Application.Services.Grading;

// Single Academic host only. Serialize job admission and explicit document deletion.
// The database also enforces one job per document. Do not scale this MVP to multiple replicas.
internal static class AtomicEvaluationAdmission
{
    internal static readonly SemaphoreSlim Gate = new(1, 1);
}
