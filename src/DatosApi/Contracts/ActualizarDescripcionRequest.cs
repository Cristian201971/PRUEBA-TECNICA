using System.Text.Json.Serialization;

namespace DatosApi.Contracts;

/// <summary>Solo permite modificar la descripción de un dato existente.</summary>
/// <remarks>
/// La propiedad <c>descripcion</c> debe estar presente en el cuerpo JSON; enviar
/// <c>{}</c> o cualquier propiedad distinta de <c>descripcion</c> se rechaza con 400
/// y no llega a la base de datos. Enviar <c>null</c> o cadena vacía borra la descripción.
/// </remarks>
public sealed class ActualizarDescripcionRequest
{
    /// <summary>Nueva descripción (máximo 320 caracteres Unicode). Enviar null o vacío para borrarla.</summary>
    /// <example>Recepción verificada</example>
    [JsonRequired]
    [MaxRunes(320, ErrorMessage = "La descripción no puede superar los 320 caracteres.")]
    public string? Descripcion { get; init; }
}
