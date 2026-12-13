using System.Text.Json;
using SGS.Experiments.Datasets;
using SGS.Experiments.Serialization;

namespace SGS.Experiments.Visual;

internal sealed record VisualApprovalManifest(string InventorySha256, IReadOnlyList<VisualApproval> Assets);
internal sealed record VisualApproval(string Sha256, bool Approved);
internal sealed record ApprovedVisualAsset(VisualAsset Asset, byte[] Bytes);

internal static class VisualApprovalPreflight
{
    private const int MaxImageBytes = 16 * 1024 * 1024;

    public static async Task<IReadOnlyList<ApprovedVisualAsset>> LoadAsync(string inventoryPath,
        string approvalPath, int budget, CancellationToken cancellationToken)
    {
        byte[] inventoryBytes = await File.ReadAllBytesAsync(inventoryPath, cancellationToken);
        var inventory = Deserialize<VisualInventory>(inventoryBytes);
        var approval = Deserialize<VisualApprovalManifest>(await File.ReadAllBytesAsync(approvalPath, cancellationToken));
        if (inventory.Profile != "visual-inventory-v1" || approval.InventorySha256 != DatasetPreparer.Sha256(inventoryBytes))
        {
            throw new InvalidDataException("Approval does not match the exact visual inventory.");
        }

        var eligible = inventory.Assets.Where(asset => asset.SuggestedPilot && asset.SupportedImageFormat)
            .ToDictionary(asset => asset.Sha256, StringComparer.Ordinal);
        if (approval.Assets.Count != approval.Assets.Select(asset => asset.Sha256).Distinct(StringComparer.Ordinal).Count() ||
            !eligible.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(approval.Assets.Select(asset => asset.Sha256)))
        {
            throw new InvalidDataException("Approval must contain one decision for every eligible asset.");
        }

        var approved = approval.Assets.Where(asset => asset.Approved).ToArray();
        if (approved.Length == 0 || approved.Length > budget)
        {
            throw new InvalidDataException("Approve at least one image and set a sufficient explicit request budget.");
        }

        string directory = Path.GetDirectoryName(Path.GetFullPath(inventoryPath))!;
        var inputs = new List<ApprovedVisualAsset>();
        foreach (var decision in approved)
        {
            var asset = eligible[decision.Sha256];
            inputs.Add(new ApprovedVisualAsset(asset, await ReadVerifiedImageAsync(directory, asset, cancellationToken)));
        }

        return inputs;
    }

    private static async Task<byte[]> ReadVerifiedImageAsync(string directory, VisualAsset asset,
        CancellationToken cancellationToken)
    {
        string extension = asset.ContentType == "image/png" ? ".png" : ".jpg";
        if (asset.Sha256.Length != 64 || !asset.Sha256.All(Uri.IsHexDigit) ||
            asset.RelativePath != $"images/{asset.Sha256}{extension}" || asset.Bytes is <= 0 or > MaxImageBytes)
        {
            throw new InvalidDataException("Invalid image identity, format or size.");
        }

        string path = Path.Combine(directory, asset.RelativePath);
        if (new FileInfo(path).Length != asset.Bytes)
        {
            throw new InvalidDataException("Approved image size changed.");
        }

        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        if (bytes.Length != asset.Bytes || DatasetPreparer.Sha256(bytes) != asset.Sha256)
        {
            throw new InvalidDataException("Approved image bytes changed.");
        }

        return bytes;
    }

    private static T Deserialize<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(bytes, BenchmarkJson.Options) ?? throw new InvalidDataException("Empty JSON input.");
}
