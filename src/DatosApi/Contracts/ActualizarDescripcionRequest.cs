using System.ComponentModel.DataAnnotations;

namespace DatosApi.Contracts;

/// <summary>Solo permite modificar la descripción de un dato existente.</summary>
/// <remarks>
/// Cualquier propiedad distinta de <c>descripcion</c> en el cuerpo JSON se rechaza con 400
/// y no llega a la base de datos.
/// </remarks>
public sealed class ActualizarDescripcionRequest
{
    /// <summary>Nueva descripción (máximo 320 caracteres). Enviar null o vacío para borrarla.</summary>
    /// <example>Recepción verificada</example>
    [StringLength(320, ErrorMessage = "La descripción no puede superar los 320 caracteres.")]
    public string? Descripcion { get; init; }
}
