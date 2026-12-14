using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using ServiceA.Configuration;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ServiceA.Swagger;

/// <summary>
/// Puts concrete request and response examples into the OpenAPI document
/// so Swagger UI and docs/openapi.json show real course ids from the seed file.
/// </summary>
public sealed class EnrolmentExampleOperationFilter : IOperationFilter
{
    private readonly AssignmentConfig _config;

    public EnrolmentExampleOperationFilter(AssignmentConfig config) => _config = config;

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath ?? "";
        var method = context.ApiDescription.HttpMethod ?? "";
        var courseId = _config.Resources[0].ResourceId;
        var otherCourseId = _config.Resources.Count > 1
            ? _config.Resources[1].ResourceId
            : courseId;
        var max = _config.MaxSeatsPerEnrolment;
        var sampleSeats = Math.Min(2, max);

        if (path == "api/enrolments" && method == "POST")
        {
            SetRequest(operation, $$"""{"teamId":"team-1","courseId":"{{courseId}}","seats":{{sampleSeats}}}""");
            SetResponse(operation, "201", EnrolmentJson("3fa85f64-5717-4562-b3fc-2c963f66afa6", "team-1", courseId, sampleSeats, "Active"));
            SetResponse(operation, "400", ErrorJson($"seats must be between 1 and {max}."));
            SetResponse(operation, "409", ErrorJson($"Team 'team-1' already has an active enrolment for course '{courseId}'."));
        }
        else if (path == "api/enrolments/{id}" && method == "GET")
        {
            SetResponse(operation, "200", EnrolmentJson("3fa85f64-5717-4562-b3fc-2c963f66afa6", "team-1", courseId, sampleSeats, "Active"));
            SetResponse(operation, "404", ErrorJson("Enrolment '3fa85f64-5717-4562-b3fc-2c963f66afa6' was not found."));
        }
        else if (path == "api/enrolments/{id}" && method == "PUT")
        {
            SetRequest(operation, $$"""{"teamId":"team-1","courseId":"{{otherCourseId}}","seats":{{max}}}""");
            SetResponse(operation, "200", EnrolmentJson("3fa85f64-5717-4562-b3fc-2c963f66afa6", "team-1", otherCourseId, max, "Active"));
            SetResponse(operation, "400", ErrorJson($"seats must be between 1 and {max}."));
            SetResponse(operation, "404", ErrorJson("Enrolment '3fa85f64-5717-4562-b3fc-2c963f66afa6' was not found."));
            SetResponse(operation, "409", ErrorJson($"Team 'team-1' already has an active enrolment for course '{courseId}'."));
        }
        else if (path == "api/enrolments/{id}" && method == "DELETE")
        {
            SetResponse(operation, "200", EnrolmentJson("3fa85f64-5717-4562-b3fc-2c963f66afa6", "team-1", courseId, sampleSeats, "Cancelled"));
            SetResponse(operation, "404", ErrorJson("Enrolment '3fa85f64-5717-4562-b3fc-2c963f66afa6' was not found."));
            SetResponse(operation, "409", ErrorJson("Enrolment is already cancelled."));
        }
        else if (path == "admin/reset" && method == "POST")
        {
            var resources = string.Join(",", _config.Resources.Select(resource =>
                $$"""{"resourceId":"{{resource.ResourceId}}","initialCapacity":{{resource.InitialCapacity}}}"""));
            SetResponse(operation, "200", $$"""
                {"reset":true,"assignmentNumber":{{_config.AssignmentNumber}},"project":"{{_config.Project}}","maxSeatsPerEnrolment":{{max}},"resources":[{{resources}}]}
                """);
        }
    }

    private static string EnrolmentJson(string id, string teamId, string courseId, int seats, string status) =>
        $$"""
        {"id":"{{id}}","teamId":"{{teamId}}","courseId":"{{courseId}}","seats":{{seats}},"status":"{{status}}","createdAt":"2026-12-14T12:00:00+00:00","updatedAt":"2026-12-14T12:00:00+00:00"}
        """;

    private static string ErrorJson(string error) =>
        $$"""{"error":"{{error}}"}""";

    private static void SetRequest(OpenApiOperation operation, string json)
    {
        if (operation.RequestBody?.Content is null)
            return;

        if (operation.RequestBody.Content.TryGetValue("application/json", out var media) && media is not null)
            SetExample(media, json);
    }

    private static void SetResponse(OpenApiOperation operation, string statusCode, string json)
    {
        if (operation.Responses is null || !operation.Responses.ContainsKey(statusCode))
            return;

        var response = operation.Responses[statusCode];
        if (response is null || response.Content is null)
            return;

        if (response.Content.TryGetValue("application/json", out var media) && media is not null)
            SetExample(media, json);
    }

    private static void SetExample(IOpenApiMediaType media, string json)
    {
        if (media is OpenApiMediaType concrete)
            concrete.Example = JsonNode.Parse(json);
    }
}
