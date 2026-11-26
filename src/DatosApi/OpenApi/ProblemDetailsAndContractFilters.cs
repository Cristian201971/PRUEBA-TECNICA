using System.Reflection;
using System.Text.Json.Serialization;
using DatosApi.Contracts;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace DatosApi.OpenApi;

/// <summary>
/// Refleja en el esquema OpenAPI las reglas de deserialización estricta:
/// rechazo de propiedades adicionales y propiedades marcadas con <see cref="JsonRequiredAttribute"/>.
/// </summary>
public sealed class StrictContractSchemaFilter : ISchemaFilter
{
    private static readonly HashSet<Type> StrictRequestTypes =
    [
        typeof(CrearDatoRequest),
        typeof(ActualizarDescripcionRequest)
    ];

    /// <inheritdoc />
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (StrictRequestTypes.Contains(context.Type))
        {
            schema.AdditionalPropertiesAllowed = false;
        }

        if (schema.Properties is null)
        {
            return;
        }

        foreach (var property in context.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetCustomAttribute<JsonRequiredAttribute>() is null)
            {
                continue;
            }

            var jsonName = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                           ?? char.ToLowerInvariant(property.Name[0]) + property.Name[1..];

            if (schema.Properties.ContainsKey(jsonName))
            {
                schema.Required ??= new HashSet<string>();
                schema.Required.Add(jsonName);
            }
        }
    }
}

/// <summary>
/// Asegura que las respuestas de error (4xx/5xx) en OpenAPI declaren el tipo
/// de contenido <c>application/problem+json</c>.
/// </summary>
public sealed class ProblemDetailsOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var (statusCode, response) in operation.Responses)
        {
            if (!int.TryParse(statusCode, out var code) || code < 400 || response.Content.Count == 0)
            {
                continue;
            }

            if (response.Content.TryGetValue("application/problem+json", out var problemMediaType))
            {
                response.Content.Clear();
                response.Content["application/problem+json"] = problemMediaType;
                continue;
            }

            var firstMediaType = response.Content.Values.First();
            response.Content.Clear();
            response.Content["application/problem+json"] = firstMediaType;
        }
    }
}
