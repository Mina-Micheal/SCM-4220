extern alias ServiceBRef;

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using CoreWCF;
using CoreWCF.Channels;
using CoreWCF.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServiceA.Services;
using ServiceA.Soap;
using CapacityState = ServiceBRef::ServiceB.CapacityState;
using CapacityService = ServiceBRef::ServiceB.CapacityService;
using Scm4220.Capacity;
using Grpc.Core;
using Grpc.Net.Client;

namespace ServiceA.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ServiceIntegrationCollection : ICollectionFixture<IntegrationFixture>
{
    public const string Name = "Service A and B integration";
}

public sealed class IntegrationFixture : IAsyncLifetime
{
    public const string SigningKey = "SCM4220-LOCAL-TEST-KEY-AT-LEAST-32-CHARS";
    private WebApplication? _capacityHost;
    private WebApplicationFactory<Program>? _serviceAFactory;
    private GrpcChannel? _capacityChannel;
    private Capacity.CapacityClient? _capacityClient;

    public string CapacityAddress { get; private set; } = "";
    public HttpClient ServiceAClient { get; private set; } = null!;
    public WebApplicationFactory<Program> ServiceAFactory => _serviceAFactory!;

    public async Task InitializeAsync()
    {
        var state = new CapacityState(new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["4220-R1"] = 4240,
            ["4220-R2"] = 4245,
            ["4220-R3"] = 4250
        });

        var capacityBuilder = WebApplication.CreateBuilder();
        capacityBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        capacityBuilder.WebHost.ConfigureKestrel(options =>
            options.ConfigureEndpointDefaults(endpoint => endpoint.Protocols = HttpProtocols.Http2));
        capacityBuilder.Services.AddSingleton(state);
        capacityBuilder.Services.AddGrpc();
        _capacityHost = capacityBuilder.Build();
        _capacityHost.MapGrpcService<CapacityService>();
        await _capacityHost.StartAsync();
        var addresses = _capacityHost.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses;
        CapacityAddress = addresses.Single();
        _capacityChannel = GrpcChannel.ForAddress(CapacityAddress);
        _capacityClient = new Capacity.CapacityClient(_capacityChannel);

        Environment.SetEnvironmentVariable("JWT_SIGNING_KEY", SigningKey);
        Environment.SetEnvironmentVariable("JWT_ISSUER", "scm-4220-local");
        Environment.SetEnvironmentVariable("JWT_AUDIENCE", "scm-4220-api");

        _serviceAFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["SERVICE_B_GRPC_ADDRESS"] = CapacityAddress,
                    ["JWT_SIGNING_KEY"] = SigningKey,
                    ["JWT_ISSUER"] = "scm-4220-local",
                    ["JWT_AUDIENCE"] = "scm-4220-api"
                }));
        });
        ServiceAClient = _serviceAFactory.CreateClient();
        ServiceAClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken("admin", 3600));
    }

    public Task<AvailabilityReply> GetAvailabilityAsync(string resourceId) =>
        _capacityClient!.GetAvailabilityAsync(new GetAvailabilityRequest { ResourceId = resourceId }).ResponseAsync;

    public Task<CapacityReply> ReserveAsync(string transactionId, string resourceId, int seats) =>
        _capacityClient!.ReserveAsync(new ReserveRequest { TransactionId = transactionId, ResourceId = resourceId, Seats = seats }).ResponseAsync;

    public Task<CapacityReply> ReleaseAsync(string transactionId, string resourceId, int seats) =>
        _capacityClient!.ReleaseAsync(new ReleaseRequest { TransactionId = transactionId, ResourceId = resourceId, Seats = seats }).ResponseAsync;

    public Task<CapacityReply> ResetCapacityAsync() => _capacityClient!.ResetAsync(new ResetRequest()).ResponseAsync;

    public HttpClient CreateClientWithRole(string role)
    {
        var client = _serviceAFactory!.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken(role, 3600));
        return client;
    }

    public async Task<(WebApplication Host, string Address)> StartSoapHostAsync()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SERVICE_B_GRPC_ADDRESS"] = CapacityAddress
        }).Build();
        var capacityClient = new CapacityClient(configuration);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<ICapacityClient>(capacityClient);
        builder.Services.AddSingleton<EnrolmentSoapService>();
        builder.Services.AddServiceModelServices();
        var host = builder.Build();
        host.UseServiceModel(options =>
        {
            options.AddService<EnrolmentSoapService>();
            options.AddServiceEndpoint<EnrolmentSoapService, IEnrolmentSoap>(
                new BasicHttpBinding(BasicHttpSecurityMode.None), "/soap/enrolments.svc");
        });
        await host.StartAsync();
        var address = host.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        return (host, address);
    }

    public static string CreateToken(string role, int lifetimeSeconds)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var claims = new Dictionary<string, object>
        {
            ["sub"] = "integration-test",
            ["role"] = role,
            ["http://schemas.microsoft.com/ws/2008/06/identity/claims/role"] = role,
            ["iss"] = "scm-4220-local",
            ["aud"] = "scm-4220-api",
            ["exp"] = now + lifetimeSeconds,
            ["iat"] = now
        };
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(claims));
        var unsigned = $"{header}.{payload}";
        using var hmac = new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(SigningKey));
        return $"{unsigned}.{Base64Url(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(unsigned)))}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public async Task DisposeAsync()
    {
        ServiceAClient?.Dispose();
        _serviceAFactory?.Dispose();
        if (_capacityChannel is not null) await _capacityChannel.ShutdownAsync();
        if (_capacityHost is not null)
        {
            await _capacityHost.StopAsync();
            await _capacityHost.DisposeAsync();
        }
    }
}
