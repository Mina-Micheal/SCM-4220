using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Scm4220.Capacity;
using ServiceA.Services;

namespace ServiceA.Tests;

[Collection(ServiceIntegrationCollection.Name)]
public sealed class RequiredIntegrationTests
{
    private readonly IntegrationFixture _fixture;

    public RequiredIntegrationTests(IntegrationFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task InsufficientCapacity_RejectsCreateAndUpdateWithoutChangingEitherState()
    {
        var client = _fixture.ServiceAFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", IntegrationFixture.CreateToken("admin", 3600));
        await ResetAsync(client);

        await _fixture.ReserveAsync("capacity-drain-create", "4220-R1", 4238);
        var rejectedCreate = await PostAsync(client, "capacity-team", "4220-R1", 3);
        Assert.Equal(HttpStatusCode.Conflict, rejectedCreate.StatusCode);
        Assert.Equal(2, (await _fixture.GetAvailabilityAsync("4220-R1")).RemainingCapacity);
        await _fixture.ReleaseAsync("capacity-drain-create", "4220-R1", 4238);

        var created = await PostAsync(client, "capacity-team", "4220-R1", 2);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var enrolment = await created.Content.ReadFromJsonAsync<EnrolmentBody>();
        Assert.NotNull(enrolment);
        await _fixture.ReserveAsync("capacity-drain-update", "4220-R1", 4237);

        var rejectedUpdate = await client.PutAsJsonAsync($"/api/enrolments/{enrolment.Id}", new
        {
            teamId = enrolment.TeamId,
            courseId = enrolment.CourseId,
            seats = 5
        });
        Assert.Equal(HttpStatusCode.Conflict, rejectedUpdate.StatusCode);

        var after = await client.GetFromJsonAsync<EnrolmentBody>($"/api/enrolments/{enrolment.Id}");
        Assert.NotNull(after);
        Assert.Equal(2, after.Seats);
        Assert.Equal(enrolment.UpdatedAt, after.UpdatedAt);
        Assert.Equal(1, (await _fixture.GetAvailabilityAsync("4220-R1")).RemainingCapacity);
        client.Dispose();
    }

    [Fact]
    public async Task GrpcCapacityContract_ReserveAdjustReleaseRejectsDuplicateAndInvalidRequests()
    {
        await _fixture.ResetCapacityAsync();
        using var channel = GrpcChannel.ForAddress(_fixture.CapacityAddress);
        var grpc = new Capacity.CapacityClient(channel);

        var reserved = await grpc.ReserveAsync(new ReserveRequest
        {
            TransactionId = "grpc-contract-enrolment",
            ResourceId = "4220-R1",
            Seats = 2
        });
        Assert.Equal(4238, reserved.RemainingCapacity);

        var adjustedUp = await grpc.AdjustAsync(new AdjustRequest
        {
            TransactionId = "grpc-contract-enrolment",
            ResourceId = "4220-R1",
            SeatDelta = 3
        });
        Assert.Equal(4235, adjustedUp.RemainingCapacity);

        var adjustedDown = await grpc.AdjustAsync(new AdjustRequest
        {
            TransactionId = "grpc-contract-enrolment",
            ResourceId = "4220-R1",
            SeatDelta = -1
        });
        Assert.Equal(4236, adjustedDown.RemainingCapacity);

        var released = await grpc.ReleaseAsync(new ReleaseRequest
        {
            TransactionId = "grpc-contract-enrolment",
            ResourceId = "4220-R1",
            Seats = 4
        });
        Assert.Equal(4240, released.RemainingCapacity);

        var duplicateRelease = await Assert.ThrowsAsync<RpcException>(() => grpc.ReleaseAsync(new ReleaseRequest
        {
            TransactionId = "grpc-contract-enrolment",
            ResourceId = "4220-R1",
            Seats = 4
        }).ResponseAsync);
        Assert.Equal(StatusCode.FailedPrecondition, duplicateRelease.StatusCode);

        var invalidSeats = await Assert.ThrowsAsync<RpcException>(() => grpc.ReserveAsync(new ReserveRequest
        {
            TransactionId = "grpc-zero-seats",
            ResourceId = "4220-R1",
            Seats = 0
        }).ResponseAsync);
        Assert.Equal(StatusCode.FailedPrecondition, invalidSeats.StatusCode);

        var unknownResource = await Assert.ThrowsAsync<RpcException>(() => grpc.ReserveAsync(new ReserveRequest
        {
            TransactionId = "grpc-unknown-resource",
            ResourceId = "no-such-resource",
            Seats = 1
        }).ResponseAsync);
        Assert.Equal(StatusCode.FailedPrecondition, unknownResource.StatusCode);
        Assert.Equal(4240, (await grpc.GetAvailabilityAsync(new GetAvailabilityRequest { ResourceId = "4220-R1" })).RemainingCapacity);
    }

    [Fact]
    public async Task SoapEndpointReflectsRestCreatedEnrolmentAndReturnsSoap11FaultForUnknownResource()
    {
        var client = _fixture.ServiceAFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", IntegrationFixture.CreateToken("admin", 3600));
        await ResetAsync(client);

        var createdResponse = await PostAsync(client, "soap-team", "4220-R1", 3);
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);

        var (soapHost, soapAddress) = await _fixture.StartSoapHostAsync();
        try
        {
            using var soapClient = new HttpClient();
            var validResponse = await PostSoapAsync(soapClient, soapAddress, "4220-R1");
            Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
            var validXml = XDocument.Parse(await validResponse.Content.ReadAsStringAsync());
            XNamespace soap = "http://schemas.xmlsoap.org/soap/envelope/";
            XNamespace contract = "http://scm4220.training/soap";
            Assert.Equal("4237", validXml.Descendants(contract + "RemainingCapacity").Single().Value);
            Assert.Equal("4220-R1", validXml.Descendants(contract + "ResourceId").Single().Value);
            Assert.NotNull(validXml.Root?.Element(soap + "Body"));

            var invalidResponse = await PostSoapAsync(soapClient, soapAddress, "unknown-resource");
            Assert.Equal(HttpStatusCode.InternalServerError, invalidResponse.StatusCode);
            var faultXml = XDocument.Parse(await invalidResponse.Content.ReadAsStringAsync());
            var fault = faultXml.Descendants(soap + "Fault").Single();
            Assert.Equal("s:Client", fault.Element("faultcode")?.Value);
            Assert.Contains("Unknown resourceId", fault.Element("faultstring")?.Value);
        }
        finally
        {
            await soapHost.StopAsync();
            await soapHost.DisposeAsync();
            client.Dispose();
        }
    }

    [Fact]
    public async Task WebSocketSubscriptionValidatesInputsAndReceivesThreeEventsOnOneConnection()
    {
        var client = _fixture.ServiceAFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", IntegrationFixture.CreateToken("admin", 3600));
        await ResetAsync(client);

        var wsClient = _fixture.ServiceAFactory.Server.CreateWebSocketClient();
        wsClient.ConfigureRequest = request => request.Headers["Authorization"] =
            $"Bearer {IntegrationFixture.CreateToken("user", 3600)}";
        using var socket = await wsClient.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);

        await SendTextAsync(socket, "{\"action\":\"subscribe\",\"resourceId\":\"4220-R1\"}");
        using var ack = await ReceiveJsonAsync(socket);
        Assert.True(ack.RootElement.GetProperty("ack").GetBoolean());
        Assert.Equal("4220-R1", ack.RootElement.GetProperty("resourceId").GetString());

        await SendTextAsync(socket, "not-json");
        using var badJson = await ReceiveJsonAsync(socket);
        Assert.Contains("bad JSON", badJson.RootElement.GetProperty("error").GetString());

        await SendTextAsync(socket, "{\"action\":\"subscribe\",\"resourceId\":\"unknown-resource\"}");
        using var unknown = await ReceiveJsonAsync(socket);
        Assert.Contains("Unknown resourceId", unknown.RootElement.GetProperty("error").GetString());

        var createdResponse = await PostAsync(client, "websocket-team", "4220-R1", 2);
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<EnrolmentBody>();
        Assert.NotNull(created);
        using var createdEvent = await ReceiveJsonAsync(socket);
        AssertEvent(createdEvent.RootElement, created.Id, "Created", 4238);

        var update = await client.PutAsJsonAsync($"/api/enrolments/{created.Id}", new
        {
            teamId = created.TeamId,
            courseId = created.CourseId,
            seats = 4
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updatedEvent = await ReceiveJsonAsync(socket);
        AssertEvent(updatedEvent.RootElement, created.Id, "Updated", 4236);

        var cancel = await client.DeleteAsync($"/api/enrolments/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        using var cancelledEvent = await ReceiveJsonAsync(socket);
        AssertEvent(cancelledEvent.RootElement, created.Id, "Cancelled", 4240);

        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "test complete", CancellationToken.None);
        client.Dispose();
    }

    private static async Task<HttpResponseMessage> ResetAsync(HttpClient client)
    {
        var response = await client.PostAsync("/admin/reset", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string teamId, string courseId, int seats) =>
        client.PostAsJsonAsync("/api/enrolments", new { teamId, courseId, seats });

    private static async Task<HttpResponseMessage> PostSoapAsync(HttpClient client, string address, string resourceId)
    {
        var body = $"""
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
              <s:Body><GetAvailability xmlns="http://scm4220.training/soap"><resourceId>{resourceId}</resourceId></GetAvailability></s:Body>
            </s:Envelope>
            """;
        using var content = new StringContent(body, Encoding.UTF8, "text/xml");
        content.Headers.Add("SOAPAction", "http://scm4220.training/soap/IEnrolmentSoap/GetAvailability");
        return await client.PostAsync($"{address}/soap/enrolments.svc", content);
    }

    private static async Task SendTextAsync(WebSocket socket, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<JsonDocument> ReceiveJsonAsync(WebSocket socket)
    {
        var buffer = new byte[4096];
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return JsonDocument.Parse(stream.ToArray());
    }

    private static void AssertEvent(JsonElement value, Guid transactionId, string eventType, int capacity)
    {
        Assert.Equal(transactionId, value.GetProperty("transactionId").GetGuid());
        Assert.Equal("4220-R1", value.GetProperty("resourceId").GetString());
        Assert.Equal(eventType, value.GetProperty("eventType").GetString());
        Assert.Equal(capacity, value.GetProperty("remainingCapacity").GetInt32());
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
