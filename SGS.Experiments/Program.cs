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
    if (args is ["prepare-visual", var manifest, var prepared, var output])
    {
        return await PrepareVisualCommand.RunAsync(manifest, prepared, output, cancellation.Token);
    }
    if (args is ["recognize-visual", var inventory, var approvals, var destination,
        var model, var provider, var budget])
    {
        return await RecognizeVisualCommand.RunAsync(inventory, approvals, destination, model, provider, budget,
            cancellation.Token);
    }
    if (args is ["attach-visual", var sourceManifest, var frozenPrepared, var visualInventory, var visualRun,
        var visualResults, var enrichedOutput])
    {
        return await AttachVisualCommand.RunAsync(sourceManifest, frozenPrepared, visualInventory, visualRun,
            visualResults, enrichedOutput, cancellation.Token);
    }
    if (args.Length >= 9 && args[0] == "attach-visual" && args[5] == "--runs" && (args.Length - 6) % 3 == 0)
    {
        var inputs = new List<AttachVisualCommand.ReplayInput>();
        for (int index = 6; index < args.Length; index += 3)
        {
            inputs.Add(new AttachVisualCommand.ReplayInput(args[index], args[index + 1], args[index + 2]));
        }

        return await AttachVisualCommand.RunAsync(args[1], args[2], args[3], args[4], inputs, cancellation.Token);
    }
    if (!ExperimentConfiguration.IsSupportedCommand(args))
    {
        Console.WriteLine("Configure SGS.Experiments/appsettings.json or .env, then run:\n  prepare\n  ablate\n  run\n  compare\n  compare-input\n  compare-atomic\n  recognize-visual <inventory.json> <approvals.json> <output-directory> <model> <provider> <max-requests>\n  attach-visual <manifest.json> <prepared.json> <inventory.json> <run.json> <results.jsonl> <output.json>\n  attach-visual <manifest.json> <prepared.json> <final-inventory.json> <output.json> --runs <inventory.json> <run.json> <results.jsonl> [...]\n  prepare-visual <manifest.json> <prepared.json> <output-directory>\n  retrieve <prepared.json> <annotations.json> <output.json> <topK> [embeddings.json]");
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
