using System.Net;
using System.Net.Http.Json;
using Grpc.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Scm4220.Capacity;
using ServiceA.Services;

namespace ServiceA.Tests;

[Collection(ServiceIntegrationCollection.Name)]
public sealed class GrpcFailureTests
{
    private readonly IntegrationFixture _fixture;

    public GrpcFailureTests(IntegrationFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task UnavailableReserve_Returns503AndDoesNotCreateEnrolment()
    {
        var fake = new FailingCapacityClient { FailOperation = CapacityOperation.Reserve };
        using var factory = CreateFactory(fake);
        using var client = CreateAdminClient(factory);

        var response = await PostAsync(client, "unavailable-post", 2);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        fake.FailOperation = CapacityOperation.None;
        var retry = await PostAsync(client, "unavailable-post", 2);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
    }

    [Fact]
    public async Task UnavailableAdjust_Returns503AndLeavesEnrolmentAndCapacityUnchanged()
    {
        var fake = new FailingCapacityClient();
        using var factory = CreateFactory(fake);
        using var client = CreateAdminClient(factory);

        var create = await PostAsync(client, "unavailable-put", 2);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var original = await create.Content.ReadFromJsonAsync<EnrolmentBody>();
        Assert.NotNull(original);

        fake.FailOperation = CapacityOperation.Adjust;
        var update = await client.PutAsJsonAsync($"/api/enrolments/{original.Id}", new
        {
            teamId = "changed-team",
            courseId = "4220-R1",
            seats = 4
        });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, update.StatusCode);

        fake.FailOperation = CapacityOperation.None;
        var after = await client.GetFromJsonAsync<EnrolmentBody>($"/api/enrolments/{original.Id}");
        Assert.NotNull(after);
        Assert.Equal(original.TeamId, after.TeamId);
        Assert.Equal(original.Seats, after.Seats);
        Assert.Equal(original.UpdatedAt, after.UpdatedAt);
    }

    [Fact]
    public async Task UnavailableRelease_Returns503AndLeavesEnrolmentActive()
    {
        var fake = new FailingCapacityClient();
        using var factory = CreateFactory(fake);
        using var client = CreateAdminClient(factory);

        var create = await PostAsync(client, "unavailable-delete", 2);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var original = await create.Content.ReadFromJsonAsync<EnrolmentBody>();
        Assert.NotNull(original);

        fake.FailOperation = CapacityOperation.Release;
        var delete = await client.DeleteAsync($"/api/enrolments/{original.Id}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, delete.StatusCode);

        fake.FailOperation = CapacityOperation.None;
        var after = await client.GetFromJsonAsync<EnrolmentBody>($"/api/enrolments/{original.Id}");
        Assert.NotNull(after);
        Assert.Equal("Active", after.Status);
        Assert.Equal(original.UpdatedAt, after.UpdatedAt);
    }

    private WebApplicationFactory<Program> CreateFactory(FailingCapacityClient fake) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["SERVICE_B_GRPC_ADDRESS"] = _fixture.CapacityAddress,
                    ["JWT_SIGNING_KEY"] = IntegrationFixture.SigningKey,
                    ["JWT_ISSUER"] = "scm-4220-local",
                    ["JWT_AUDIENCE"] = "scm-4220-api"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICapacityClient>();
                services.AddSingleton<ICapacityClient>(fake);
            });
        });

    private static HttpClient CreateAdminClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", IntegrationFixture.CreateToken("admin", 3600));
        return client;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string teamId, int seats) =>
        client.PostAsJsonAsync("/api/enrolments", new { teamId, courseId = "4220-R1", seats });

    private enum CapacityOperation { None, Reserve, Adjust, Release }

    private sealed class FailingCapacityClient : ICapacityClient
    {
        public CapacityOperation FailOperation { get; set; }

        public Task<AvailabilityReply> GetAsync(string resourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AvailabilityReply { Success = true, ResourceId = resourceId, RemainingCapacity = 4240, Message = "fake" });

        public Task<CapacityReply> ReserveAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default) =>
            ReplyOrFail(CapacityOperation.Reserve, resourceId, 4240 - seats);

        public Task<CapacityReply> AdjustAsync(string transactionId, string resourceId, int seatDelta, CancellationToken cancellationToken = default) =>
            ReplyOrFail(CapacityOperation.Adjust, resourceId, 4240 - seatDelta);

        public Task<CapacityReply> ReleaseAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default) =>
            ReplyOrFail(CapacityOperation.Release, resourceId, 4240);

        public Task<CapacityReply> ResetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CapacityReply { Success = true, RemainingCapacity = 4240, Message = "Reset" });

        private Task<CapacityReply> ReplyOrFail(CapacityOperation operation, string resourceId, int remainingCapacity)
        {
            if (FailOperation == operation)
                return Task.FromException<CapacityReply>(new RpcException(new Status(StatusCode.Unavailable, "injected unavailable")));

            return Task.FromResult(new CapacityReply
            {
                Success = true,
                ResourceId = resourceId,
                RemainingCapacity = remainingCapacity,
                Message = operation.ToString()
            });
        }
    }

    private sealed class EnrolmentBody
    {
        public Guid Id { get; set; }
        public string TeamId { get; set; } = "";
        public string CourseId { get; set; } = "";
        public int Seats { get; set; }
        public string Status { get; set; } = "";
        public DateTimeOffset UpdatedAt { get; set; }
    }
}
