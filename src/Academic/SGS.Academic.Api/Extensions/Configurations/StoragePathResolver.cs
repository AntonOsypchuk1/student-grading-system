namespace SGS.API.Extensions.Configurations;

public static class StoragePathResolver
{
    public static string Resolve(string basePath, string contentRootPath)
    {
        if (Path.IsPathFullyQualified(basePath))
        {
            return Path.GetFullPath(basePath);
        }

        // The legacy API lived directly below the repository root. Keep relative
        // storage paths anchored there when running the relocated source project.
        var contentRoot = new DirectoryInfo(contentRootPath);
        var repositoryRoot = contentRoot.Parent?.Parent?.Parent;
        if (repositoryRoot is not null &&
            File.Exists(Path.Combine(contentRoot.FullName, "SGS.Academic.Api.csproj")) &&
            File.Exists(Path.Combine(repositoryRoot.FullName, "SGS.sln")))
        {
            return Path.GetFullPath(basePath, repositoryRoot.FullName);
        }

        // Published applications retain the legacy relative-path behavior.
        // Use an absolute Storage:BasePath for deployed instances.
        return basePath;
    }
}
