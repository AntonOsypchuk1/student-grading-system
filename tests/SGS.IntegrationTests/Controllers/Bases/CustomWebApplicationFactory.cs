using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SGS.API.Extensions.Configurations;
using SGS.DbContext.Data;
using SGS.DocumentProcessing.Client;
using SGS.IntegrationTests.Storage;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers.Bases;

public class CustomWebApplicationFactory<TStartup>
    : WebApplicationFactory<TStartup> where TStartup : class
{
    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((context, configBuilder) =>
        {
            var testConfig = new Dictionary<string, string?>
            {
                ["SemanticAnalysisService:Url"] = "https://localhost:5000",
                ["JwtSettings:Secret"] = "test-secret-key-for-development-environment-only-12345",
                ["JwtSettings:Issuer"] = "test-issuer",
                ["JwtSettings:Audience"] = "test-audience",
                ["JwtSettings:ExpirationMinutes"] = "60",
                ["JwtSettings:RefreshTokenExpirationDays"] = "7",
            };

            configBuilder.AddInMemoryCollection(testConfig);
        });


        builder.ConfigureServices((context, services) =>
        {
            services.AddAuthServices(context.Configuration);
            services.AddSingleton<IDocumentProcessingClient, InMemoryDocumentProcessingClient>();
            var sp = services.BuildServiceProvider();

            using var scope = sp.CreateScope();
            var scopedServices = scope.ServiceProvider;
            var db = scopedServices.GetRequiredService<AppDbContext>();
            db.Database.EnsureCreated();

            TestDataSeeder.Seed(db);
        }).UseEnvironment("Testing");

        return base.CreateHost(builder);
    }
}
