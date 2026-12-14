using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace ServiceA.Services;

public sealed class WebSocketHub
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, WebSocket>> _subscribers = new(StringComparer.Ordinal);

    public async Task HandleAsync(HttpContext context, HashSet<string> knownResources)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var id = Guid.NewGuid();
        string? resourceId = null;

        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var buffer = new byte[4096];
                using var stream = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None);
                        return;
                    }
                    stream.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                var json = Encoding.UTF8.GetString(stream.ToArray());
                try
                {
                    using var document = JsonDocument.Parse(json);
                    var root = document.RootElement;
                    if (!root.TryGetProperty("action", out var action) || action.GetString() != "subscribe")
                    {
                        await SendAsync(socket, new { error = "action must be subscribe." });
                        continue;
                    }
                    if (!root.TryGetProperty("resourceId", out var resourceElement) ||
                        string.IsNullOrWhiteSpace(resourceElement.GetString()))
                    {
                        await SendAsync(socket, new { error = "resourceId is required." });
                        continue;
                    }

                    var requested = resourceElement.GetString()!;
                    if (!knownResources.Contains(requested))
                    {
                        await SendAsync(socket, new { error = $"Unknown resourceId '{requested}'." });
                        continue;
                    }

                    if (resourceId is not null)
                    {
                        _subscribers[resourceId].TryRemove(id, out _);
                    }

                    resourceId = requested;
                    var set = _subscribers.GetOrAdd(resourceId, _ => new ConcurrentDictionary<Guid, WebSocket>());
                    set[id] = socket;
                    await SendAsync(socket, new { ack = true, resourceId });
                }
                catch (JsonException)
                {
                    await SendAsync(socket, new { error = "bad JSON." });
                }
            }
        }
        finally
        {
            if (resourceId is not null && _subscribers.TryGetValue(resourceId, out var set))
                set.TryRemove(id, out _);
        }
    }

    public async Task NotifyAsync(string resourceId, Guid transactionId, string eventType, int remainingCapacity)
    {
        if (!_subscribers.TryGetValue(resourceId, out var set)) return;

        var payload = new
        {
            transactionId,
            resourceId,
            eventType,
            remainingCapacity
        };

        foreach (var socket in set.Values.ToArray())
        {
            if (socket.State == WebSocketState.Open)
            {
                await SendAsync(socket, payload);
            }
            else
            {
                set.TryRemove(set.FirstOrDefault(pair => pair.Value == socket).Key, out _);
            }
        }
    }

    private static async Task SendAsync(WebSocket socket, object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
    }
}
