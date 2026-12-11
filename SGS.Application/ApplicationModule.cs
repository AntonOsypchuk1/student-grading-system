using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.Common.Options;
using SGS.Application.Interfaces;
using SGS.Application.Mappings;
using SGS.Application.Services.Analysis;
using SGS.Application.Services.Assignment;
using SGS.Application.Services.Auth;
using SGS.Application.Services.Course;
using SGS.Application.Services.Document;
using SGS.Application.Services.Document.Extraction;
using SGS.Application.Services.Document.Processing;
using SGS.Application.Services.Document.Storage;
using SGS.Application.Services.Grading;
using SGS.Application.Services.User;

namespace SGS.Application;

public static class ApplicationModule
{
    public static void AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddLogging();
        services.AddServices();
        services.AddAutoMapper();
        services.AddDocumentStorageServices(configuration);
        services.AddDocumentServices(configuration);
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

        if (provider.Equals("Azure", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IFileStorageService, BlobStorageService>();
        }
        else
        {
            services.AddSingleton<IFileStorageService, DiskFileStorageService>();
        }
    }

    private static void AddDocumentServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<PdfDocumentTextExtractor>();
        services.AddSingleton<DocxDocumentTextExtractor>();
        services.AddSingleton<IDocumentTextExtractor>(sp => sp.GetRequiredService<PdfDocumentTextExtractor>());
        services.AddSingleton<IDocumentTextExtractor>(sp => sp.GetRequiredService<DocxDocumentTextExtractor>());
        services.AddSingleton<IDocumentTextExtractor, TxtDocumentTextExtractor>();
        services.AddSingleton<IStructuredDocumentTextExtractor>(sp => sp.GetRequiredService<PdfDocumentTextExtractor>());
        services.AddSingleton<IStructuredDocumentTextExtractor>(sp => sp.GetRequiredService<DocxDocumentTextExtractor>());
        services.AddSingleton<IDocumentTextExtractionManager, DocumentTextExtractionManager>();
        services.AddSingleton<ITextTokenEstimator, Utf8TokenEstimator>();
        services.AddSingleton<IDocumentChunker, StructureAwareChunker>();
        services.AddSingleton<IDocumentImageExtractor, DocumentImageExtractor>();
        services.AddSingleton<IImageOcrProvider>(_ => new TesseractImageOcrProvider(
            configuration.GetSection("DocumentOcr").Get<TesseractOcrOptions>() ?? new TesseractOcrOptions()));
        if (configuration.GetValue<bool>("DocumentDiagramRecognition:Enabled"))
        {
            services.AddSingleton<IDiagramRecognizer, OpenCvDiagramRecognizer>();
        }

        services.AddSingleton<IDocumentProcessor, DocumentProcessor>();

        services.AddScoped<IDocumentService, DocumentService>();
    }

    private static void AddAutoMapper(this IServiceCollection services)
    {
        services.AddAutoMapper(typeof(MappingProfile));
    }
}
