namespace DatosApi.Errors;

/// <summary>Se lanza cuando el recurso solicitado no existe.</summary>
public sealed class NotFoundException : Exception
{
    /// <summary>Crea la excepción con el mensaje indicado.</summary>
    public NotFoundException(string message) : base(message)
    {
    }
}
