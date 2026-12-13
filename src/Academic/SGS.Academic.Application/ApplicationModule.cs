using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.Common.Options;
using SGS.Application.Interfaces;
using SGS.Application.Services.Analysis;
using SGS.Application.Services.Assignment;
using SGS.Application.Services.Auth;
using SGS.Application.Services.Course;
using SGS.Application.Services.Document;
using SGS.Application.Services.Document.Storage;
using SGS.Application.Services.Grading;
using SGS.Application.Services.User;
using SGS.Application.Validation;
using SGS.DocumentProcessing;
using SGS.DocumentProcessing.Client;

namespace SGS.Application;

public static class ApplicationModule
{
    public static void AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        services.AddServices();
        services.AddApplicationValidation();
        services.AddDocumentStorageServices(configuration);
        services.AddDocumentProcessing(configuration);
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddLocalization();
    }

    private static void AddServices(this IServiceCollection services)
    {
        services.AddScoped<IAssignmentService, AssignmentService>();
        services.AddScoped<ICourseService, CourseService>();
        services.AddScoped<IGradingCriteriaService, GradingCriteriaService>();
        services.AddScoped<IGradingService, GradingService>();
        services.AddScoped<IAnalysisService, AnalysisService>();
        services.AddScoped<IAiService, SemanticKernelAiService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IStudentsGroupService, StudentsGroupService>();

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
    }

    private static void AddLocalization(this IServiceCollection services)
    {
        services.AddLocalization(options =>
            options.ResourcesPath = "Resources");

        // 2) (Optional) Configure supported cultures
        // services.Configure<RequestLocalizationOptions>(opts =>
        // {
        //     var supported = configureOptions;
        //     opts.SetDefaultCulture("en")
        //         .AddSupportedCultures(supported)
        //         .AddSupportedUICultures(supported);
        // });
    }

    private static void AddDocumentStorageServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<StorageOptions>(options =>
        {
            configuration.GetSection("Storage").Bind(options);
        });

        var providerSettings = configuration.GetSection("Storage");
        string provider = providerSettings["Provider"] ?? "Disk";

        // The legacy provider stays responsible for untagged records throughout cutover.
        const string legacy = "legacy-document-storage";
        if (provider.Equals("Azure", StringComparison.OrdinalIgnoreCase))
        {
            services.AddKeyedSingleton<IFileStorageService, BlobStorageService>(legacy);
        }
        else
        {
            services.AddKeyedSingleton<IFileStorageService, DiskFileStorageService>(legacy);
        }

        var remoteSettings = configuration.GetSection("DocumentProcessingService");
        bool useRemoteForNewUploads = remoteSettings.GetValue<bool>("UseForNewUploads");
        if (useRemoteForNewUploads || !string.IsNullOrWhiteSpace(remoteSettings["Url"]) ||
            !string.IsNullOrWhiteSpace(remoteSettings["ApiKey"]))
        {
            services.AddDocumentProcessingClient(configuration);
        }

        // The client is scoped. Never capture it in the singleton legacy provider.
        services.AddScoped<IFileStorageService>(sp => new RoutedFileStorageService(
            sp.GetRequiredKeyedService<IFileStorageService>(legacy),
            sp.GetService<IDocumentProcessingClient>(), useRemoteForNewUploads));
    }

}
