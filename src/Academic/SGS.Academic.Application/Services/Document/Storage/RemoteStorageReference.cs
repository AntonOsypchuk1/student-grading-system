using System.Diagnostics.CodeAnalysis;

namespace SGS.Application.Services.Document.Storage;

// Existing FilePath values are legacy keys, not service storage IDs. Reserve a
// versioned prefix so enabling/disabling new writes never changes read routing.
internal static class RemoteStorageReference
{
    private const string Prefix = "dp-v1:";

    public static string Create(string storageId)
    {
        ValidateId(storageId);
        return Prefix + storageId;
    }

    public static bool TryGetId(string reference, [NotNullWhen(true)] out string? storageId)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!reference.StartsWith(Prefix, StringComparison.Ordinal))
        {
            storageId = null;
            return false;
        }

        storageId = reference[Prefix.Length..];
        ValidateId(storageId);
        return true;
    }

    private static void ValidateId(string id)
    {
        if (id.Length != 64 || !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new InvalidDataException("Invalid remote document storage reference.");
        }
    }
}
