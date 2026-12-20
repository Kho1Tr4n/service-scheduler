using System.Net;
using System.Text.Json;
using Scheduler.IntegrationTests.Infrastructure;

namespace Scheduler.IntegrationTests.Api;

/// <summary>The OpenAPI document is generated from the endpoints and served in Development only (AC-24).</summary>
[Collection(PostgresCollection.Name)]
public class OpenApiTests(PostgresFixture db)
{
    private const string DocumentPath = "/openapi/v1.json";

    public static TheoryData<string, string, string[]> Operations => new()
    {
        { "/appointments", "post", ["201", "400", "404", "409", "422"] },
        { "/appointments/{id}", "get", ["200", "400", "404"] },
        { "/appointments/{id}/cancel", "post", ["200", "400", "404", "422"] },
        { "/dealerships/{id}/availability", "get", ["200", "400", "404"] },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task AC24_OpenApi_InDevelopment_ListsEveryResponseCode_WithProblemDetailsForErrors(
        string path, string method, string[] codes)
    {
        // Development seeds demo data, so it gets a database of its own.
        await using var api = new ApiFactory(await db.CreateEmptyDatabaseAsync(), "Development");
        var response = await api.CreateClient().GetAsync(DocumentPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var responses = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("responses");
        Assert.Equal(codes.Order(), responses.EnumerateObject().Select(r => r.Name).Order());

        foreach (var code in codes.Where(c => c[0] is '4' or '5'))
        {
            var schema = responses.GetProperty(code).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema");
            Assert.Equal("#/components/schemas/ProblemDetails", schema.GetProperty("$ref").GetString());
        }

        var problem = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("ProblemDetails")
            .GetProperty("properties");
        foreach (var field in new[] { "type", "title", "status", "detail", "instance" })
            Assert.True(problem.TryGetProperty(field, out _), $"ProblemDetails schema has no '{field}'.");
    }

    [Fact]
    public async Task AC24_OpenApi_ProblemDetails_HasCodeExtension_WithEveryErrorTableCode()
    {
        await using var api = new ApiFactory(await db.CreateEmptyDatabaseAsync(), "Development");
        using var document = JsonDocument.Parse(await api.CreateClient().GetStringAsync(DocumentPath));

        var code = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("ProblemDetails")
            .GetProperty("properties").GetProperty("code");

        Assert.Equal("string", code.GetProperty("type").GetString());
        string[] expected = ["start_in_past", "off_grid_start_time", "outside_opening_hours", "vehicle_type_not_supported",
            "service_not_offered", "no_availability", "appointment_in_past"];
        Assert.Equal(expected.Order(), code.GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).Order());
    }

    [Fact]
    public async Task AC24_OpenApi_OutsideDevelopment_IsNotServed()
    {
        await using var api = new ApiFactory(db.ConnectionString, "Testing");

        var response = await api.CreateClient().GetAsync(DocumentPath);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
