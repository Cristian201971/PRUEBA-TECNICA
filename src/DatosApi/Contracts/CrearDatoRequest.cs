using System.ComponentModel.DataAnnotations;

namespace DatosApi.Contracts;

/// <summary>Datos necesarios para crear un registro en DATOS.</summary>
public sealed class CrearDatoRequest : IValidatableObject
{
    /// <summary>Código del dato. Obligatorio, máximo 32 bytes UTF-8 (sin espacios exteriores).</summary>
    /// <example>COD-00001</example>
    [Required(ErrorMessage = "El código es obligatorio.")]
    [MaxUtf8Bytes(32, TrimBeforeMeasure = true, ErrorMessage = "El código no puede superar los 32 bytes UTF-8.")]
    public string Codigo { get; init; } = string.Empty;

    /// <summary>Número de secuencia dentro del código (entero de 32 bits). Obligatorio.</summary>
    /// <example>1</example>
    [Required(ErrorMessage = "La secuencia es obligatoria.")]
    public int? Secuencia { get; init; }

    /// <summary>Fecha y hora de recepción (almacenada como TIMESTAMP(6) sin zona horaria). Obligatoria.</summary>
    /// <example>2026-10-15T12:34:56</example>
    [Required(ErrorMessage = "La fecha de recepción es obligatoria.")]
    public DateTime? FechaRecepcion { get; init; }

    /// <summary>Peso mayor o igual a 0, con hasta 4 decimales (NUMBER(19,4)). Obligatorio.</summary>
    /// <example>100.65</example>
    [Required(ErrorMessage = "El peso es obligatorio.")]
    public decimal? Peso { get; init; }

    /// <summary>Descripción opcional, máximo 320 caracteres Unicode.</summary>
    /// <example>Recepción en bodega central</example>
    [MaxRunes(320, ErrorMessage = "La descripción no puede superar los 320 caracteres.")]
    public string? Descripcion { get; init; }

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Codigo))
        {
            yield return new ValidationResult("El código no puede estar vacío.", new[] { nameof(Codigo) });
        }

        if (Peso is { } peso)
        {
            if (peso < 0)
            {
                yield return new ValidationResult("El peso no puede ser negativo.", new[] { nameof(Peso) });
            }

            if (decimal.Round(peso, 4) != peso)
            {
                yield return new ValidationResult("El peso admite como máximo 4 decimales.", new[] { nameof(Peso) });
            }

            if (peso > 999_999_999_999_999.9999m)
            {
                yield return new ValidationResult(
                    "El peso excede el máximo permitido por la columna NUMBER(19,4).",
                    new[] { nameof(Peso) });
            }
        }
    }
}
