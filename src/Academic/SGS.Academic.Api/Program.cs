using Microsoft.EntityFrameworkCore;
using SGS.API.Extensions.Configurations;
using SGS.API.Middleware;
using SGS.API.Validation;
using SGS.Application;
using SGS.DbContext;
using SGS.DbContext.Data;
using SGS.SemanticAnalysis;
using SGS.SemanticAnalysis.Client;

// Schema changes are an explicit, one-shot operation, not an API startup side effect.
bool migrate = args is ["--migrate"];
var builder = WebApplication.CreateBuilder(migrate ? Array.Empty<string>() : args);

// builder.WebHost.UseUrls("http://0.0.0.0:5296");

builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();
// Optionally: builder.Logging.AddEventSourceLogger(); // for ETW logging

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
if (migrate)
{
    if (builder.Environment.IsEnvironment("Testing") ||
        string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("DefaultConnection")))
    {
        throw new InvalidOperationException("Configure a PostgreSQL connection before running migrations.");
    }

    await using var migrationApp = builder.Build();
    await using var scope = migrationApp.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    return;
}

bool isTesting = builder.Environment.IsEnvironment("Testing");
if (!isTesting)
{
    builder.Services.AddAuthServices(builder.Configuration);
}

builder.Services.AddApplication(builder.Configuration, registerDocumentProcessingClient: !isTesting);
builder.Services.AddSemanticAnalysisClient(builder.Configuration);
builder.Services.AddApiValidation();
builder.Services.AddControllers();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerWithAuth();

string[] allowedOrigins = new[] { "http://localhost:5173" };
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(b =>
    {
        b.WithOrigins(allowedOrigins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
    });
});


var app = builder.Build();

app.UseCors();
app.UseSwagger();
if (app.Environment.IsDevelopment())
{
    app.UseSwaggerUI(options => { options.SwaggerEndpoint("/swagger/v1/swagger.json", "SGS API v1"); });
}

app.UseMiddleware<ExceptionHandlingMiddleware>();
// app.UseMiddleware<TokenBlacklistMiddleware>();

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health/live", () => Results.Ok());
app.MapGet("/health/ready", async (AppDbContext db, CancellationToken cancellationToken) =>
    await db.Database.CanConnectAsync(cancellationToken) ? Results.Ok() : Results.StatusCode(503));

app.Run();

public abstract partial class Program;
