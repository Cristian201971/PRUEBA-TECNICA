namespace DatosApi.Messaging;

/// <summary>Regla de negocio para decidir si un peso es especial.</summary>
public static class PesosEspecialesPolicy
{
    /// <summary>Umbral de peso: se publica solo si el peso es estrictamente mayor.</summary>
    public const decimal Umbral = 100.64m;

    /// <summary>Indica si el peso debe publicarse en la cola pesos_especiales.</summary>
    public static bool DebePublicar(decimal peso) => peso > Umbral;
}
