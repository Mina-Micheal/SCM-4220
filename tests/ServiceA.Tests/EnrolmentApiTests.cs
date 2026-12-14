using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ServiceA.Tests;

/// <summary>
/// Phase 1 HTTP tests. The seat limit and course ids come from assignment-config.json.
/// With the committed file, the seat-limit test accepts 5 seats and rejects 6.
/// </summary>
public class EnrolmentApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly HttpClient _client;

    public EnrolmentApiTests(WebApplicationFactory<Program> factory)
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
        Environment.SetEnvironmentVariable("JWT_SIGNING_KEY", "SCM4220-LOCAL-TEST-KEY-AT-LEAST-32-CHARS");
        Environment.SetEnvironmentVariable("JWT_ISSUER", "scm-4220-local");
        Environment.SetEnvironmentVariable("JWT_AUDIENCE", "scm-4220-api");
        _client = factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateAdminToken());
    }

    private static string CreateAdminToken()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var claims = new Dictionary<string, object>
        {
            ["sub"] = "test-admin",
            ["role"] = "admin",
            ["http://schemas.microsoft.com/ws/2008/06/identity/claims/role"] = "admin",
            ["iss"] = "scm-4220-local",
            ["aud"] = "scm-4220-api",
            ["exp"] = now + 3600,
            ["iat"] = now
        };
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(claims));
        var unsigned = $"{header}.{payload}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("SCM4220-LOCAL-TEST-KEY-AT-LEAST-32-CHARS"));
        var signature = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        return $"{unsigned}.{signature}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');


    [Fact]
    public async Task Create_Returns201_AndGetReturnsTheSameEnrolment()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;

        var created = await PostAsync("team-1", courseId, 2);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var body = await ReadEnrolment(created);
        Assert.Equal("team-1", body.TeamId);
        Assert.Equal(courseId, body.CourseId);
        Assert.Equal(2, body.Seats);
        Assert.Equal("Active", body.Status);
        Assert.NotEqual(Guid.Empty, body.Id);
        Assert.Equal(body.CreatedAt, body.UpdatedAt);
        Assert.NotNull(created.Headers.Location);
        Assert.EndsWith($"/api/enrolments/{body.Id}", created.Headers.Location!.AbsolutePath);

        var fetched = await _client.GetAsync($"/api/enrolments/{body.Id}");
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        var again = await ReadEnrolment(fetched);
        Assert.Equal(body.Id, again.Id);
        Assert.Equal(body.Seats, again.Seats);
        Assert.Equal("Active", again.Status);
    }

    [Fact]
    public async Task Get_UnknownId_Returns404()
    {
        await ResetAsync();
        var response = await _client.GetAsync($"/api/enrolments/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_MalformedId_Returns404()
    {
        await ResetAsync();
        var response = await _client.GetAsync("/api/enrolments/not-a-guid");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_RejectsMissingTeam_UnknownCourse_AndNonPositiveSeats()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;

        var missingTeam = await PostAsync("  ", courseId, 1);
        Assert.Equal(HttpStatusCode.BadRequest, missingTeam.StatusCode);
        Assert.Contains("teamId", (await ReadError(missingTeam)).Error);

        var unknownCourse = await PostAsync("team-1", "4220-NO-SUCH", 1);
        Assert.Equal(HttpStatusCode.BadRequest, unknownCourse.StatusCode);
        Assert.Contains("Unknown courseId", (await ReadError(unknownCourse)).Error);

        var zero = await PostAsync("team-1", courseId, 0);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Contains("seats", (await ReadError(zero)).Error);

        var negative = await PostAsync("team-1", courseId, -1);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

        var brokenJson = new StringContent("{", Encoding.UTF8, "application/json");
        var invalid = await _client.PostAsync("/api/enrolments", brokenJson);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // None of the rejected creates were stored: a valid create still succeeds.
        var created = await PostAsync("team-1", courseId, 1);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task SeatLimit_FollowsAssignmentConfig()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;
        var max = seed.MaxSeatsPerEnrolment;

        var atLimit = await PostAsync("team-limit", courseId, max);
        Assert.Equal(HttpStatusCode.Created, atLimit.StatusCode);
        Assert.Equal(max, (await ReadEnrolment(atLimit)).Seats);

        var overLimit = await PostAsync("team-over", courseId, max + 1);
        Assert.Equal(HttpStatusCode.BadRequest, overLimit.StatusCode);
        Assert.Contains(max.ToString(), (await ReadError(overLimit)).Error);

        // The rejected create must not take the only active slot for that team.
        var afterReject = await PostAsync("team-over", courseId, 1);
        Assert.Equal(HttpStatusCode.Created, afterReject.StatusCode);
    }

    [Fact]
    public async Task Create_SecondActiveEnrolmentForSameTeamAndCourse_Returns409()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;

        var first = await PostAsync("team-1", courseId, 1);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await PostAsync("team-1", courseId, 1);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("active enrolment", (await ReadError(second)).Error);
    }

    [Fact]
    public async Task Create_AllowsSameTeamOnAnotherCourse_AndAnotherTeamOnSameCourse()
    {
        var seed = await ResetAsync();
        Assert.True(seed.Resources.Count >= 2, "assignment-config.json needs at least two courses for this test.");

        var firstCourse = seed.Resources[0].ResourceId;
        var secondCourse = seed.Resources[1].ResourceId;

        Assert.Equal(HttpStatusCode.Created, (await PostAsync("team-1", firstCourse, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("team-1", secondCourse, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync("team-2", firstCourse, 1)).StatusCode);
    }

    [Fact]
    public async Task Delete_CancelsEnrolment_AndAllowsANewActiveEnrolment()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;

        var created = await ReadEnrolment(await PostAsync("team-1", courseId, 2));
        var deleted = await _client.DeleteAsync($"/api/enrolments/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);

        var cancelled = await ReadEnrolment(deleted);
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.Equal(created.Id, cancelled.Id);
        Assert.True(cancelled.UpdatedAt >= cancelled.CreatedAt);

        var fetched = await ReadEnrolment(await _client.GetAsync($"/api/enrolments/{created.Id}"));
        Assert.Equal("Cancelled", fetched.Status);

        var again = await PostAsync("team-1", courseId, 3);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.NotEqual(created.Id, (await ReadEnrolment(again)).Id);
    }

    [Fact]
    public async Task Delete_Unknown_Returns404()
    {
        await ResetAsync();
        var response = await _client.DeleteAsync($"/api/enrolments/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_SecondTime_Returns409_AndLeavesCancelled()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;
        var created = await ReadEnrolment(await PostAsync("team-1", courseId, 1));

        var first = await _client.DeleteAsync($"/api/enrolments/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var cancelled = await ReadEnrolment(first);

        var second = await _client.DeleteAsync($"/api/enrolments/{created.Id}");
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var fetched = await ReadEnrolment(await _client.GetAsync($"/api/enrolments/{created.Id}"));
        Assert.Equal("Cancelled", fetched.Status);
        Assert.Equal(cancelled.UpdatedAt, fetched.UpdatedAt);
    }

    [Fact]
    public async Task Update_ChangesSeats_WithoutConflictingWithItself()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;
        var created = await ReadEnrolment(await PostAsync("team-1", courseId, 1));

        var updated = await PutAsync(created.Id, "team-1", courseId, seed.MaxSeatsPerEnrolment);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var body = await ReadEnrolment(updated);
        Assert.Equal(seed.MaxSeatsPerEnrolment, body.Seats);
        Assert.Equal(created.Id, body.Id);
        Assert.Equal(created.CreatedAt, body.CreatedAt);
        Assert.Equal("Active", body.Status);
        Assert.True(body.UpdatedAt >= created.UpdatedAt);
    }

    [Fact]
    public async Task Update_DuplicateActiveEnrolment_Returns409_AndLeavesStateUnchanged()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;
        await PostAsync("team-1", courseId, 1);
        var other = await ReadEnrolment(await PostAsync("team-2", courseId, 2));

        var conflict = await PutAsync(other.Id, "team-1", courseId, 2);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        var fetched = await ReadEnrolment(await _client.GetAsync($"/api/enrolments/{other.Id}"));
        Assert.Equal("team-2", fetched.TeamId);
        Assert.Equal(courseId, fetched.CourseId);
        Assert.Equal(2, fetched.Seats);
        Assert.Equal(other.UpdatedAt, fetched.UpdatedAt);
    }

    [Fact]
    public async Task Update_SeatLimitViolation_Returns400_AndLeavesStateUnchanged()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;
        var created = await ReadEnrolment(await PostAsync("team-1", courseId, 2));

        var rejected = await PutAsync(created.Id, "team-1", courseId, seed.MaxSeatsPerEnrolment + 1);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        var zero = await PutAsync(created.Id, "team-1", courseId, 0);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);

        var fetched = await ReadEnrolment(await _client.GetAsync($"/api/enrolments/{created.Id}"));
        Assert.Equal(2, fetched.Seats);
        Assert.Equal("team-1", fetched.TeamId);
        Assert.Equal(created.UpdatedAt, fetched.UpdatedAt);
    }

    [Fact]
    public async Task Update_Unknown_Returns404()
    {
        var seed = await ResetAsync();
        var response = await PutAsync(Guid.NewGuid(), "team-1", seed.Resources[0].ResourceId, 1);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_Cancelled_Returns409()
    {
        var seed = await ResetAsync();
        var courseId = seed.Resources[0].ResourceId;
        var created = await ReadEnrolment(await PostAsync("team-1", courseId, 1));
        Assert.Equal(HttpStatusCode.OK, (await _client.DeleteAsync($"/api/enrolments/{created.Id}")).StatusCode);

        var updated = await PutAsync(created.Id, "team-1", courseId, 1);
        Assert.Equal(HttpStatusCode.Conflict, updated.StatusCode);

        var fetched = await ReadEnrolment(await _client.GetAsync($"/api/enrolments/{created.Id}"));
        Assert.Equal("Cancelled", fetched.Status);
        Assert.Equal(1, fetched.Seats);
    }

    [Fact]
    public async Task Reset_ClearsEnrolments_AndEchoesAssignmentConfig()
    {
        var seed = await ResetAsync();
        var file = ReadConfigFile();

        Assert.Equal(4220, file.AssignmentNumber);
        Assert.Equal(5, file.MaxSeatsPerEnrolment);
        Assert.Equal([4240, 4245, 4250], file.Resources.Select(resource => resource.InitialCapacity).ToArray());
        Assert.Equal(["4220-R1", "4220-R2", "4220-R3"], file.Resources.Select(resource => resource.ResourceId).ToArray());

        Assert.Equal(file.AssignmentNumber, seed.AssignmentNumber);
        Assert.Equal(file.Project, seed.Project);
        Assert.Equal(file.MaxSeatsPerEnrolment, seed.MaxSeatsPerEnrolment);
        Assert.Equal(
            file.Resources.Select(resource => $"{resource.ResourceId}:{resource.InitialCapacity}"),
            seed.Resources.Select(resource => $"{resource.ResourceId}:{resource.InitialCapacity}"));

        var courseId = seed.Resources[0].ResourceId;
        var created = await ReadEnrolment(await PostAsync("team-1", courseId, 1));
        await ResetAsync();

        var after = await _client.GetAsync($"/api/enrolments/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Fact]
    public async Task OpenApi_IncludesRequestAndResponseExamples_AndIsExported()
    {
        var seed = await ResetAsync();
        var response = await _client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("/api/enrolments", json);
        Assert.Contains(seed.Resources[0].ResourceId, json);
        Assert.Contains("team-1", json);
        Assert.Contains("\"example\"", json);
        Assert.Contains("Cancelled", json);

        var root = FindRepoRoot();
        var docs = Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        using var document = JsonDocument.Parse(json);
        var pretty = JsonSerializer.Serialize(document, JsonOptions);
        await File.WriteAllTextAsync(Path.Combine(docs, "openapi.json"), pretty + Environment.NewLine);
    }

    [Fact]
    public async Task Jwt_MissingInvalidExpiredWrongAudienceAndUserRoleReturn401Or403()
    {
        _client.DefaultRequestHeaders.Authorization = null;
        var missing = await _client.GetAsync("/api/enrolments/00000000-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        _client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "garbage");
        var invalid = await _client.GetAsync("/api/enrolments/00000000-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

        _client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken("user", "scm-4220-api", -3600));
        var expired = await _client.GetAsync("/api/enrolments/00000000-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);

        _client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken("user", "wrong-audience", 3600));
        var wrongAudience = await _client.GetAsync("/api/enrolments/00000000-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongAudience.StatusCode);

        _client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken("user", "scm-4220-api", 3600));
        var forbidden = await _client.PutAsJsonAsync("/api/enrolments/00000000-0000-0000-0000-000000000001", new { teamId = "team", courseId = "4220-R1", seats = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        _client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateAdminToken());
    }

    private static string CreateToken(string role, string audience, int lifetimeSeconds)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var claims = new Dictionary<string, object>
        {
            ["sub"] = "test",
            ["role"] = role,
            ["http://schemas.microsoft.com/ws/2008/06/identity/claims/role"] = role,
            ["iss"] = "scm-4220-local",
            ["aud"] = audience,
            ["exp"] = now + lifetimeSeconds,
            ["iat"] = now
        };
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(claims));
        var unsigned = $"{header}.{payload}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("SCM4220-LOCAL-TEST-KEY-AT-LEAST-32-CHARS"));
        return $"{unsigned}.{Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)))}";
    }

    private async Task<SeedDto> ResetAsync()
    {
        var response = await _client.PostAsync("/admin/reset", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var seed = await response.Content.ReadFromJsonAsync<SeedDto>();
        Assert.NotNull(seed);
        Assert.NotEmpty(seed.Resources);
        return seed;
    }

    private Task<HttpResponseMessage> PostAsync(string teamId, string courseId, int seats) =>
        _client.PostAsJsonAsync("/api/enrolments", new { teamId, courseId, seats });

    private Task<HttpResponseMessage> PutAsync(Guid id, string teamId, string courseId, int seats) =>
        _client.PutAsJsonAsync($"/api/enrolments/{id}", new { teamId, courseId, seats });

    private static async Task<EnrolmentDto> ReadEnrolment(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<EnrolmentDto>();
        Assert.NotNull(body);
        return body;
    }

    private static async Task<ErrorDto> ReadError(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<ErrorDto>();
        Assert.NotNull(body);
        return body;
    }

    private static SeedDto ReadConfigFile()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "ServiceA", "assignment-config.json");
        var json = File.ReadAllText(path);
        var seed = JsonSerializer.Deserialize<SeedDto>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
        Assert.NotNull(seed);
        return seed;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SCM-4220.sln")))
                return dir.FullName;

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not find the repository root (SCM-4220.slnx).");
    }

    private sealed class EnrolmentDto
    {
        public Guid Id { get; set; }
        public string TeamId { get; set; } = "";
        public string CourseId { get; set; } = "";
        public int Seats { get; set; }
        public string Status { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    private sealed class ErrorDto
    {
        public string Error { get; set; } = "";
    }

    private sealed class SeedDto
    {
        public int AssignmentNumber { get; set; }
        public string Project { get; set; } = "";
        public int MaxSeatsPerEnrolment { get; set; }
        public List<ResourceDto> Resources { get; set; } = [];
    }

    private sealed class ResourceDto
    {
        public string ResourceId { get; set; } = "";
        public int InitialCapacity { get; set; }
    }
}
