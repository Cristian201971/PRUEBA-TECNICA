namespace DatosApi.Errors;

/// <summary>Se lanza cuando una operación entra en conflicto con el estado actual.</summary>
public sealed class ConflictException : Exception
{
    /// <summary>Crea la excepción con el mensaje indicado.</summary>
    public ConflictException(string message) : base(message)
    {
    }
}
