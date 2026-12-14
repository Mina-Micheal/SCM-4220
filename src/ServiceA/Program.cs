using System.Reflection;
using CoreWCF;
using CoreWCF.Channels;
using CoreWCF.Configuration;
using ServiceA.Configuration;
using ServiceA.Services;
using ServiceA.Storage;
using ServiceA.Swagger;
using ServiceA.Soap;

var builder = WebApplication.CreateBuilder(args);

var assignment = AssignmentConfigLoader.Load(builder);

builder.Services.AddSingleton(assignment);
builder.Services.AddSingleton<InMemoryEnrolmentStore>();
builder.Services.AddSingleton<CapacityClient>();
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

    var xmlName = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlName);
    if (File.Exists(xmlPath))
        options.IncludeXmlComments(xmlPath);
});

var app = builder.Build();

app.UseWebSockets();
var knownResources = assignment.Resources.Select(resource => resource.ResourceId).ToHashSet(StringComparer.Ordinal);
var webSockets = app.Services.GetRequiredService<WebSocketHub>();
app.Map("/ws", context => webSockets.HandleAsync(context, knownResources));

// Swagger stays on for the assignment demo, including outside Development.
app.UseServiceModel(options =>
{
    options.AddService<EnrolmentSoapService>();
    options.AddServiceEndpoint<EnrolmentSoapService, IEnrolmentSoap>(
        new BasicHttpBinding(BasicHttpSecurityMode.None),
        "/soap/enrolments.svc");
});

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
