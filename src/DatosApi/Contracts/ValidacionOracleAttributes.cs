using System.ComponentModel.DataAnnotations;
using System.Text;

namespace DatosApi.Contracts;

/// <summary>
/// Valida que una cadena no supere el máximo de bytes UTF-8 permitido por columnas
/// <c>VARCHAR2(N BYTE)</c> en Oracle con juego de caracteres <c>AL32UTF8</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class MaxUtf8BytesAttribute : ValidationAttribute
{
    /// <summary>Cantidad máxima de bytes UTF-8 permitidos.</summary>
    public int MaxBytes { get; }

    /// <summary>Indica si se debe aplicar <c>Trim()</c> antes de medir los bytes.</summary>
    public bool TrimBeforeMeasure { get; set; }

    /// <summary>Inicializa el atributo con el límite en bytes UTF-8.</summary>
    public MaxUtf8BytesAttribute(int maxBytes)
    {
        MaxBytes = maxBytes;
    }

    /// <inheritdoc />
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is not string text)
        {
            return ValidationResult.Success;
        }

        var evaluated = TrimBeforeMeasure ? text.Trim() : text;
        if (Encoding.UTF8.GetByteCount(evaluated) <= MaxBytes)
        {
            return ValidationResult.Success;
        }

        var memberNames = validationContext.MemberName is { } name ? new[] { name } : null;
        return new ValidationResult(
            ErrorMessage ?? $"El campo no puede superar los {MaxBytes} bytes UTF-8.",
            memberNames);
    }
}

/// <summary>
/// Valida que una cadena no supere el máximo de puntos de código Unicode (<see cref="Rune"/>),
/// compatible con columnas <c>VARCHAR2(N CHAR)</c> en Oracle <c>AL32UTF8</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class MaxRunesAttribute : ValidationAttribute
{
    /// <summary>Cantidad máxima de puntos de código Unicode permitidos.</summary>
    public int MaxRunes { get; }

    /// <summary>Inicializa el atributo con el límite en puntos de código Unicode.</summary>
    public MaxRunesAttribute(int maxRunes)
    {
        MaxRunes = maxRunes;
    }

    /// <inheritdoc />
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is not string text)
        {
            return ValidationResult.Success;
        }

        var count = 0;
        foreach (var _ in text.EnumerateRunes())
        {
            count++;
            if (count > MaxRunes)
            {
                var memberNames = validationContext.MemberName is { } name ? new[] { name } : null;
                return new ValidationResult(
                    ErrorMessage ?? $"El campo no puede superar los {MaxRunes} caracteres.",
                    memberNames);
            }
        }

        return ValidationResult.Success;
    }
}
