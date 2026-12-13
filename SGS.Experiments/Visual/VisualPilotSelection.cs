namespace SGS.Experiments.Visual;

// Dataset-specific experimental sampling only, not a production visual routing policy.
internal static class VisualPilotSelection
{
    public static bool IsSuggested(string caseId, string imageId) => (caseId, imageId) switch
    {
        ("ex01", "img-000023" or "img-000033" or "img-000034") => true,
        ("ex02", "img-000032") => true,
        ("ex03", "img-000003") => true,
        ("ex04", "img-000003") => true,
        ("ex05", "img-000001") => true,
        ("ex06", "img-000009") => true,
        ("ex07", "img-000001") => true,
        ("ex08", "img-000003") => true,
        ("ex10", "img-000006") => true,
        ("ex12", "img-000033" or "img-000034") => true,
        _ => false
    };
}
