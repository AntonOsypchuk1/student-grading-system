using System.Security.Cryptography;

namespace SemanticAnalysis.Service.Prompts;

internal static class PromptTemplateLoader
{
    public static async Task<LoadedPromptTemplate> LoadAsync(string contentRootPath, PromptDefinition definition,
        CancellationToken cancellationToken)
    {
        string directory = Path.Combine(contentRootPath, "Prompts");
        if (!definition.IsAtomic)
        {
            directory = Path.Combine(directory, "Legacy");
        }
        string path = Path.Combine(directory, definition.Name + ".prompt.yaml");
        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);

        // Preserve BOM-aware decoding; the hash must identify the original file bytes.
        using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
        string yaml = await reader.ReadToEndAsync(cancellationToken);
        return new LoadedPromptTemplate(yaml, bytes);
    }
}

internal sealed class LoadedPromptTemplate(string yaml, byte[] bytes)
{
    public string Yaml { get; } = yaml;

    public string ComputeSha256() => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
