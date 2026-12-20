using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Scheduler.Application.Scheduling;

namespace Scheduler.Api.Endpoints;

/// <summary>Adds the "code" extension (see <see cref="Problems"/>) to the generated ProblemDetails schema.</summary>
public static class ProblemCodeSchema
{
    public static Task AddAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        if (document.Components?.Schemas?.TryGetValue("ProblemDetails", out var schema) == true
            && schema is OpenApiSchema problem)
        {
            problem.Properties ??= new Dictionary<string, IOpenApiSchema>();
            problem.Properties["code"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Description = "Machine-readable error code (docs/system-design.md, Errors). Absent on 400 and 404.",
                Enum = [.. BookingErrorCodes.All.Select(c => (JsonNode)JsonValue.Create(c)!)],
            };
        }
        return Task.CompletedTask;
    }
}
