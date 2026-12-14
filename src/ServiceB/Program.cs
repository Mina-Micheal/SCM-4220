// Phase 1 placeholder. Phase 2 replaces this host with the gRPC seat-capacity service.
// Service A does not call Service B yet.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    service = "ServiceB",
    phase = 1,
    message = "gRPC seat capacity is implemented in phase 2."
}));

app.Run();
