using ServiceB;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(5081, listenOptions => listenOptions.Protocols =
        Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols.Http2);
});

builder.Services.AddSingleton<CapacityState>();
builder.Services.AddGrpc();

var app = builder.Build();
app.MapGrpcService<CapacityService>();
app.MapGet("/", () => Results.Ok(new
{
    service = "ServiceB",
    protocol = "gRPC HTTP/2",
    port = 5081
}));

app.Run();
