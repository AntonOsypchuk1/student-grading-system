using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Settings;

namespace SGS.SemanticAnalysisTests;

internal static class TestEvaluationSettings
{
    public static IOptions<EvaluationInputSettings> Default => Options.Create(new EvaluationInputSettings());
}
