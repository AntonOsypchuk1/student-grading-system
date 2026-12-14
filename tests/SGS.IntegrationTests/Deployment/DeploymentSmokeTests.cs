using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SGS.Application.DTOs;
using Xunit.Abstractions;

namespace SGS.IntegrationTests.Deployment;

// Real HTTPS requests to the deployed application, not WebApplicationFactory or fake storage.
public sealed class DeploymentSmokeTests(ITestOutputHelper output)
{
    private static readonly Uri Gateway = new("https://localhost:8443");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [DeploymentSmokeFact]
    public async Task AcademicSubmissionSurvivesContainerRecreation()
    {
        var deployment = DisposableDeployment.FromEnvironment();
        using var ca = X509Certificate2.CreateFromPem(File.ReadAllText(deployment.CertificatePath));
        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            SslOptions =
            {
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { ca },
                    RevocationMode = X509RevocationMode.NoCheck
                }
            }
        };
        // Trust only the generated local CA. Default hostname validation remains active.
        using var client = new HttpClient(handler) { BaseAddress = Gateway, Timeout = TimeSpan.FromSeconds(30) };
        await WaitForGatewayAsync(client);

        var teacher = await RegisterAndLoginAsync(client, "Teacher");
        var student = await RegisterAndLoginAsync(client, "Student");
        // Regression: /me must succeed even before a student is assigned to a group.
        var unassigned = await GetJsonAsync<UserDto>(client, "/api/users/me", student.Token);
        Assert.Equal(student.User.Id, unassigned.Id);
        Assert.Null(unassigned.GroupId);

        var course = await PostJsonAsync<CourseDto>(client, "/api/courses/create", new
        {
            Title = "CI synthetic course", Description = "Disposable deployment smoke test course"
        }, teacher.Token, HttpStatusCode.Created);
        var group = await PostJsonAsync<GroupDto>(client, "/api/groups", new
        {
            Name = "CI synthetic group", Description = "Disposable deployment smoke test group"
        }, teacher.Token, HttpStatusCode.Created);
        Assert.NotEqual(Guid.Empty, course.Id);
        Assert.NotEqual(Guid.Empty, group.Id);
        await SendAsync(client, HttpMethod.Post, $"/api/courses/{course.Id}/groups/{group.Id}",
            HttpStatusCode.OK, teacher.Token);
        await SendAsync(client, HttpMethod.Post, $"/api/groups/{group.Id}/student/{student.User.Id}",
            HttpStatusCode.OK, teacher.Token);
        var assigned = await GetJsonAsync<UserDto>(client, "/api/users/me", student.Token);
        Assert.Equal(group.Id, assigned.GroupId);
        var assignment = await PostJsonAsync<AssignmentDto>(client, "/api/assignments/create", new
        {
            GroupId = group.Id, CourseId = course.Id, Title = "CI synthetic assignment",
            Description = "Upload a generated smoke test PDF", MaxAttempts = 1,
            DueDate = DateTime.UtcNow.AddDays(7)
        }, teacher.Token, HttpStatusCode.Created);
        Assert.NotEqual(Guid.Empty, assignment.Id);

        byte[] pdf = CreatePdf();
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(student.User.Id.ToString()), "UserId");
        form.Add(new StringContent(assignment.Id.ToString()), "AssignmentId");
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "File", "ci-synthetic.pdf");
        byte[] uploaded = await SendAsync(client, HttpMethod.Post, "/api/documents/upload",
            HttpStatusCode.Created, student.Token, form);
        var document = Deserialize<DocumentDto>(uploaded);
        Assert.NotEqual(Guid.Empty, document.Id);
        Assert.Matches("^dp-v1:[0-9a-f]{64}$", document.FilePath);

        string path = $"/api/documents/{document.Id}";
        async Task VerifyDocumentAsync()
        {
            var metadata = await GetJsonAsync<DocumentDto>(client, path, student.Token);
            Assert.Equal(document.Id, metadata.Id);
            Assert.Equal(document.FilePath, metadata.FilePath);
            byte[] downloaded = await SendAsync(client, HttpMethod.Get, path + "/download",
                HttpStatusCode.OK, student.Token);
            Assert.Equal(SHA256.HashData(pdf), SHA256.HashData(downloaded));
            Assert.Equal(pdf, downloaded);
        }

        await VerifyDocumentAsync();
        output.WriteLine("Verified authenticated REST upload/download through real gRPC storage.");
        // Recreate the entire stack but preserve both named volumes.
        await deployment.ComposeAsync("down");
        await deployment.ComposeAsync("up", "--no-build", "-d");
        await WaitForGatewayAsync(client);
        await VerifyDocumentAsync();
        var persistedUser = await GetJsonAsync<UserDto>(client, "/api/users/me", student.Token);
        Assert.Equal(group.Id, persistedUser.GroupId);
        output.WriteLine("Verified database and document persistence across recreation.");

        await SendAsync(client, HttpMethod.Delete, path, HttpStatusCode.OK, student.Token);
        await SendAsync(client, HttpMethod.Get, path + "/download", HttpStatusCode.NotFound, student.Token);
        output.WriteLine("Verified deletion. No model requests performed.");
    }

    private static async Task<AuthResponseDto> RegisterAndLoginAsync(HttpClient client, string role)
    {
        string suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
        string login = $"ci{role.ToLowerInvariant()}{suffix}";
        string email = $"{login}@example.com";
        string password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        await PostJsonAsync<UserDto>(client, "/api/auth/register", new
        {
            Login = login, Email = email, Password = password, FullName = $"CI {role}", Role = role
        }, null, HttpStatusCode.Created);
        var auth = await PostJsonAsync<AuthResponseDto>(client, "/api/auth/login",
            new { Email = email, Password = password }, null, HttpStatusCode.OK);
        Assert.False(string.IsNullOrWhiteSpace(auth.Token), "Login did not return a token.");
        Assert.NotNull(auth.User);
        Assert.NotEqual(Guid.Empty, auth.User.Id);
        var current = await GetJsonAsync<UserDto>(client, "/api/users/me", auth.Token);
        Assert.Equal(auth.User.Id, current.Id);
        Assert.Equal(email, current.Email);
        return auth;
    }

    private static async Task WaitForGatewayAsync(HttpClient client)
    {
        var timer = Stopwatch.StartNew();
        string last = "not started";
        while (timer.Elapsed < TimeSpan.FromSeconds(150))
        {
            try
            {
                using var page = await client.GetAsync("/");
                if (page.StatusCode == HttpStatusCode.OK &&
                    (await page.Content.ReadAsStringAsync()).Contains("/assets/", StringComparison.Ordinal))
                {
                    using var api = await client.GetAsync("/api/users/me");
                    if (api.StatusCode == HttpStatusCode.Unauthorized)
                    {
                        return;
                    }
                    last = $"Unauthenticated REST route returned {(int)api.StatusCode}";
                }
                else
                {
                    last = $"Gateway did not serve the built SPA (HTTP {(int)page.StatusCode})";
                }
            }
            catch (HttpRequestException ex)
            {
                last = ex.HttpRequestError.ToString();
            }
            catch (TaskCanceledException)
            {
                last = "Request timed out";
            }
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        Assert.Fail($"Gateway readiness timed out: {last}");
    }

    private static async Task<byte[]> SendAsync(HttpClient client, HttpMethod method, string path,
        HttpStatusCode expected, string? token = null, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        using var response = await client.SendAsync(request);
        // Never include credentials, tokens or response bodies in test output.
        Assert.True(response.StatusCode == expected,
            $"{method} {path}: expected HTTP {(int)expected}, got {(int)response.StatusCode}");
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static T Deserialize<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(bytes, JsonOptions) ?? throw new InvalidDataException("Empty JSON response.");

    private static async Task<T> GetJsonAsync<T>(HttpClient client, string path, string token) where T : class =>
        Deserialize<T>(await SendAsync(client, HttpMethod.Get, path, HttpStatusCode.OK, token));

    private static async Task<T> PostJsonAsync<T>(HttpClient client, string path, object value,
        string? token, HttpStatusCode expected) where T : class =>
        Deserialize<T>(await SendAsync(client, HttpMethod.Post, path, expected, token, JsonContent.Create(value)));

    private static byte[] CreatePdf()
    {
        // ASCII-only valid single-page PDF, no student data and no additional package dependency.
        const string stream = "BT /F1 12 Tf 50 750 Td (SGS CI synthetic submission) Tj ET\n";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {stream.Length} >>\nstream\n{stream}endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append("xref\n0 6\n0000000000 65535 f \n");
        foreach (int offset in offsets)
        {
            pdf.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }
        pdf.Append($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private sealed record DisposableDeployment(string Root, string ProjectName)
    {
        public string CertificatePath => Path.Combine(Root, "deployment", "local", "ca.crt");

        public static DisposableDeployment FromEnvironment()
        {
            string? root = Environment.GetEnvironmentVariable("SGS_SMOKE_REPOSITORY_ROOT");
            string? project = Environment.GetEnvironmentVariable("COMPOSE_PROJECT_NAME");
            if (Environment.GetEnvironmentVariable("SGS_RUN_DEPLOYMENT_SMOKE") != "1" ||
                string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(project) ||
                !Regex.IsMatch(project, "^sgs-ci-[a-z0-9-]+$"))
            {
                throw new InvalidOperationException("Use only an explicitly opted-in disposable sgs-ci-* Compose project.");
            }
            root = Path.GetFullPath(root);
            if (!File.Exists(Path.Combine(root, "compose.yaml")) ||
                !File.Exists(Path.Combine(root, "deployment", "local", "compose.env")))
            {
                throw new InvalidOperationException("Disposable deployment configuration not found.");
            }
            return new DisposableDeployment(root, project);
        }

        public async Task ComposeAsync(params string[] arguments)
        {
            var start = new ProcessStartInfo("docker") { WorkingDirectory = Root, UseShellExecute = false };
            foreach (string argument in new[] { "compose", "--project-name", ProjectName, "--project-directory", Root,
                         "--env-file", Path.Combine(Root, "deployment", "local", "compose.env"),
                         "-f", Path.Combine(Root, "compose.yaml") }.Concat(arguments))
            {
                start.ArgumentList.Add(argument);
            }
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Docker Compose.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
                throw;
            }
            Assert.True(process.ExitCode == 0, $"Docker Compose {arguments[0]} exited with code {process.ExitCode}.");
        }
    }
}
