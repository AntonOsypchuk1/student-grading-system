using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
using SGS.DocumentProcessing.Client;

namespace SGS.Application;

public static class ApplicationModule
{
    public static void AddApplication(this IServiceCollection services, IConfiguration configuration,
        bool registerDocumentProcessingClient = true)
    {
        services.AddLogging();
        services.AddServices();
        services.AddApplicationValidation();
        var evaluationOptions = configuration.GetSection(AtomicEvaluationOptions.SectionName)
            .Get<AtomicEvaluationOptions>() ?? new AtomicEvaluationOptions();
        evaluationOptions.Validate();
        services.AddSingleton(evaluationOptions);
        services.AddScoped<AtomicEvaluationJobService>();
        services.AddScoped<AtomicEvaluationResultService>();
        services.AddScoped<AtomicGradeReviewService>();
        services.AddScoped<LegacyGradingGuard>();
        services.AddScoped<AtomicEvaluationProcessor>();
        if (registerDocumentProcessingClient)
        {
            services.AddDocumentProcessingClient(configuration);
            if (evaluationOptions.Enabled)
            {
                services.AddHostedService<AtomicEvaluationWorker>();
            }
        }
        services.AddScoped<IFileStorageService, RemoteFileStorageService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddLocalization();
    }

    private static void AddServices(this IServiceCollection services)
    {
        services.AddScoped<IAssignmentService, AssignmentService>();
        services.AddScoped<TeacherAssignmentAccess>();
        services.AddScoped<StudentSubmissionService>();
        services.AddScoped<SubmissionAccess>();
        services.AddScoped<AtomicRubricVersionService>();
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
}
