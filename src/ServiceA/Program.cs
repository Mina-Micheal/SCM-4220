using System.Reflection;
using CoreWCF;
using CoreWCF.Channels;
using CoreWCF.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text;
using ServiceA.Configuration;
using ServiceA.Services;
using ServiceA.Storage;
using ServiceA.Swagger;
using ServiceA.Soap;

var builder = WebApplication.CreateBuilder(args);

var assignment = AssignmentConfigLoader.Load(builder);

var jwtKey = builder.Configuration["JWT_SIGNING_KEY"];
var jwtIssuer = builder.Configuration["JWT_ISSUER"];
var jwtAudience = builder.Configuration["JWT_AUDIENCE"];
if (string.IsNullOrWhiteSpace(jwtKey) || string.IsNullOrWhiteSpace(jwtIssuer) || string.IsNullOrWhiteSpace(jwtAudience))
    throw new InvalidOperationException("JWT_SIGNING_KEY, JWT_ISSUER, and JWT_AUDIENCE are required environment variables.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            RoleClaimType = ClaimTypes.Role
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddSingleton(assignment);
builder.Services.AddSingleton<InMemoryEnrolmentStore>();
builder.Services.AddSingleton<ICapacityClient, CapacityClient>();
builder.Services.AddSingleton<WebSocketHub>();
builder.Services.AddSingleton<EnrolmentService>();
builder.Services.AddSingleton<EnrolmentSoapService>();
builder.Services.AddServiceModelServices();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo
    {
        Title = "SCM-4220 Service A - Enrolments",
        Version = "v1",
        Description =
            "Training enrolments (Service A). " +
            "Rules loaded from assignment-config.json: seats must be 1..maxSeatsPerEnrolment, " +
            "and a team may have only one active enrolment per course. " +
            "DELETE cancels an enrolment. Seat-pool capacity is enforced with Service B from phase 2."
    });

    options.OperationFilter<EnrolmentExampleOperationFilter>();
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Enter a JWT bearer token."
    });
    options.AddSecurityRequirement(document => new Microsoft.OpenApi.OpenApiSecurityRequirement
    {
        [new Microsoft.OpenApi.OpenApiSecuritySchemeReference("Bearer", document)] = new List<string>()
    });

    var xmlName = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlName);
    if (File.Exists(xmlPath))
        options.IncludeXmlComments(xmlPath);
});

var app = builder.Build();

app.Use(async (context, next) =>
{
    if (!context.Request.Headers.ContainsKey("Authorization") &&
        context.Request.Query.TryGetValue("access_token", out var accessToken))
    {
        context.Request.Headers.Authorization = $"Bearer {accessToken}";
    }
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.UseWebSockets();
var knownResources = assignment.Resources.Select(resource => resource.ResourceId).ToHashSet(StringComparer.Ordinal);
var webSockets = app.Services.GetRequiredService<WebSocketHub>();
app.Map("/ws", context =>
{
    if (context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
    return webSockets.HandleAsync(context, knownResources);
});

// Swagger stays on for the assignment demo, including outside Development.
if (!app.Environment.IsEnvironment("Testing") )
{
app.UseServiceModel(options =>
{
    options.AddService<EnrolmentSoapService>();
    options.AddServiceEndpoint<EnrolmentSoapService, IEnrolmentSoap>(
        new BasicHttpBinding(BasicHttpSecurityMode.None),
        "/soap/enrolments.svc");
});
}

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Service A enrolments");
    options.RoutePrefix = "swagger";
});

app.MapControllers();

app.Logger.LogInformation(
    "Assignment {Number} ({Project}). Max seats per enrolment: {Max}. Courses: {Courses}",
    assignment.AssignmentNumber,
    assignment.Project,
    assignment.MaxSeatsPerEnrolment,
    string.Join(", ", assignment.Resources.Select(resource => $"{resource.ResourceId}={resource.InitialCapacity}")));

app.Run();

public partial class Program { }
