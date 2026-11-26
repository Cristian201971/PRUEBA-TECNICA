using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Serialization;
using DatosApi.Data;
using DatosApi.Errors;
using DatosApi.Messaging;
using DatosApi.OpenApi;
using DatosApi.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Rechaza propiedades desconocidas: la actualización solo acepta "descripcion".
        options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    // Los errores de validación automáticos también se devuelven como RFC 9457.
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Solicitud inválida",
            Instance = context.HttpContext.Request.Path
        };
        problem.Extensions["traceId"] =
            Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

        return new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { "application/problem+json" }
        };
    };
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "API Datos",
        Version = "v1",
        Description = "API REST sobre Oracle (package PKG_DATOS) que publica pesos especiales en RabbitMQ."
    });

    options.SchemaFilter<StrictContractSchemaFilter>();
    options.OperationFilter<ProblemDetailsOperationFilter>();

    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);
    }
});

builder.Services.Configure<OracleOptions>(builder.Configuration.GetSection(OracleOptions.SectionName));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));

builder.Services.AddSingleton<IDatosRepository, OracleDatosRepository>();
builder.Services.AddSingleton<IPesosEspecialesPublisher, RabbitMqPesosEspecialesPublisher>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages(async statusCodeContext =>
{
    var httpContext = statusCodeContext.HttpContext;
    var status = httpContext.Response.StatusCode;
    if (status < 400 || httpContext.Response.HasStarted)
    {
        return;
    }

    var problem = new ProblemDetails
    {
        Status = status,
        Title = ReasonPhrases.GetReasonPhrase(status),
        Instance = httpContext.Request.Path
    };
    problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

    var problemDetailsService = httpContext.RequestServices.GetService<IProblemDetailsService>();
    if (problemDetailsService is not null &&
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem
        }))
    {
        return;
    }

    await httpContext.Response.WriteAsJsonAsync(
        problem,
        options: null,
        contentType: "application/problem+json");
});

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "API Datos v1");
    options.RoutePrefix = "swagger";
});

app.MapControllers();

app.Run();

/// <summary>Punto de entrada expuesto para pruebas de integración.</summary>
public partial class Program
{
}
