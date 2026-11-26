namespace DatosApi.Contracts;

/// <summary>Dato almacenado en la tabla DATOS.</summary>
public sealed class DatoDto
{
    /// <summary>Identificador generado por la secuencia SEQ_DATOS.</summary>
    /// <example>100123</example>
    public long Id { get; init; }

    /// <summary>Código del dato (máximo 32 caracteres).</summary>
    /// <example>COD-00001</example>
    public string Codigo { get; init; } = string.Empty;

    /// <summary>Número de secuencia dentro del código.</summary>
    /// <example>1</example>
    public int Secuencia { get; init; }

    /// <summary>Fecha y hora de recepción.</summary>
    /// <example>2026-10-15T12:34:56.123456</example>
    public DateTime FechaRecepcion { get; init; }

    /// <summary>Peso con hasta 4 decimales.</summary>
    /// <example>100.65</example>
    public decimal Peso { get; init; }

    /// <summary>Descripción opcional (máximo 320 caracteres).</summary>
    /// <example>Recepción en bodega central</example>
    public string? Descripcion { get; init; }
}
