namespace SGS.Application.Services.Document.Storage;

// The database stores an opaque, versioned remote storage reference, never a local path.
internal static class RemoteStorageReference
{
    private const string Prefix = "dp-v1:";

    public static string Create(string storageId)
    {
        ValidateId(storageId);
        return Prefix + storageId;
    }

    public static string GetId(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!reference.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Legacy document storage is not supported by this deployment.");
        }

        string storageId = reference[Prefix.Length..];
        ValidateId(storageId);
        return storageId;
    }

    private static void ValidateId(string id)
    {
        if (id.Length != 64 || !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new InvalidDataException("Invalid remote document storage reference.");
        }
    }
}
