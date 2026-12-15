using System.Net.WebSockets;
using System.Text;

var url = args.Length > 0 ? args[0] : "ws://localhost:5000/ws";
var resourceId = args.Length > 1 ? args[1] : "4220-R1";
var accessToken = Environment.GetEnvironmentVariable("WS_ACCESS_TOKEN");

using var socket = new ClientWebSocket();
if (!string.IsNullOrWhiteSpace(accessToken))
    socket.Options.SetRequestHeader("Authorization", $"Bearer {accessToken}");
await socket.ConnectAsync(new Uri(url), CancellationToken.None);
Console.WriteLine($"Connected to {url}");

var subscribe = $"{{\"action\":\"subscribe\",\"resourceId\":\"{resourceId}\"}}";
await socket.SendAsync(Encoding.UTF8.GetBytes(subscribe), WebSocketMessageType.Text, true, CancellationToken.None);

var buffer = new byte[4096];
while (socket.State == WebSocketState.Open)
{
    using var stream = new MemoryStream();
    WebSocketReceiveResult result;
    do
    {
        result = await socket.ReceiveAsync(buffer, CancellationToken.None);
        if (result.MessageType == WebSocketMessageType.Close) break;
        stream.Write(buffer, 0, result.Count);
    } while (!result.EndOfMessage);

    Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
}
