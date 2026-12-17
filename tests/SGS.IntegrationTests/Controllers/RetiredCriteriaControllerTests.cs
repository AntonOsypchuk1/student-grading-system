using System.Net;
using System.Net.Http.Json;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class RetiredCriteriaControllerTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    [Fact]
    public async Task LegacyCriteriaEndpointsAreNotAvailable()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);

        foreach (var path in new[]
        {
            "/api/criteria/all",
            $"/api/criteria/{Guid.NewGuid()}",
            $"/api/criteria/assignment/{TestDataSeeder.GuidAssignment}"
        })
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        foreach (var path in new[] { "/api/criteria/create", "/api/criteria/create-multiple" })
        {
            using var response = await client.PostAsJsonAsync(path, new { title = "Retired" });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
