using System.Text.Json;
using Grpc.Core;
using SGS.Experiments.Commands;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Configuration;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };

try
{
    if ((args.Length is 5 or 6) && args[0] == "retrieve")
    {
        return await RetrieveEvidenceCommand.RunAsync(args, cancellation.Token);
    }
    if (args is ["prepare-visual" or "prepare-visual-normalized", var manifest, var prepared, var output])
    {
        return await PrepareVisualCommand.RunAsync(manifest, prepared, output, cancellation.Token,
            normalizeSoftMasks: args[0] == "prepare-visual-normalized");
    }
    if (args is ["compare-visual" or "compare-visual-precision", var inventory, var approvals, var destination,
        var model, var provider, var budget])
    {
        return await CompareVisualCommand.RunAsync(inventory, approvals, destination, model, provider, budget,
            cancellation.Token, precisionOriented: args[0] == "compare-visual-precision");
    }
    if (args is ["attach-visual", var sourceManifest, var frozenPrepared, var visualInventory, var visualRun,
        var visualResults, var enrichedOutput])
    {
        return await AttachVisualCommand.RunAsync(sourceManifest, frozenPrepared, visualInventory, visualRun,
            visualResults, enrichedOutput, cancellation.Token);
    }
    if (!ExperimentConfiguration.IsSupportedCommand(args))
    {
        Console.WriteLine("Configure SGS.Experiments/appsettings.json or .env, then run:\n  prepare\n  ablate\n  run\n  compare\n  compare-input\n  compare-atomic\n  compare-visual[-precision] <inventory.json> <approvals.json> <output-directory> <model> <provider> <max-requests>\n  attach-visual <manifest.json> <prepared.json> <inventory.json> <run.json> <results.jsonl> <output.json>\n  prepare-visual <manifest.json> <prepared.json> <output-directory>\n  prepare-visual-normalized <manifest.json> <prepared.json> <output-directory>\n  retrieve <prepared.json> <annotations.json> <output.json> <topK> [embeddings.json]");
        return 1;
    }

    var settings = ExperimentConfiguration.Load(args, AppContext.BaseDirectory);
    switch (args[0])
    {
        case "compare-atomic":
            return await AtomicGradingComparison.RunAsync(settings, cancellation.Token);
        case "compare-input":
            return await PageInputComparison.RunAsync(settings, cancellation.Token);
        case "ablate":
            return await AblateEvidenceCommand.RunAsync(settings, cancellation.Token);
        case "compare":
            return await CompareStrategiesCommand.RunAsync(settings, cancellation.Token);
        case "prepare":
            return await PrepareDatasetCommand.RunAsync(settings, cancellation.Token);
        case "run":
            return await RunExperimentCommand.RunAsync(settings, cancellation.Token);
        default:
            return 1;
    }
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Cancelled. Completed result lines remain on disk.");
    return 130;
}
catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or JsonException or RpcException or InvalidOperationException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
