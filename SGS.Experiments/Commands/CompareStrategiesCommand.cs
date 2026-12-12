using SGS.Experiments.Comparisons;
using SGS.Experiments.Configuration;
using SGS.Experiments.Reporting;

namespace SGS.Experiments.Commands;

internal static class CompareStrategiesCommand
{
    public static async Task<int> RunAsync(ExperimentSettings settings, CancellationToken cancellationToken)
    {
        var comparison = await StrategyComparison.CompareAsync(settings.PreparedPath,
            settings.ComparisonSourceDirectory, cancellationToken);
        await ExperimentArtifactWriter.WriteNewJsonAsync(settings.ComparisonOutputPath, comparison, cancellationToken);
        Console.WriteLine($"Compared {comparison.Methods.Count} strategies on {comparison.PairedAttempts}/{comparison.PlannedAttempts} shared evidence sets.");
        return comparison.PairedAttempts > 0 ? 0 : 2;
    }
}
