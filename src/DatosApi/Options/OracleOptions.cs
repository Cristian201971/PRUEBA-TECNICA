namespace DatosApi.Options;

/// <summary>Configuración de la conexión a Oracle.</summary>
public sealed class OracleOptions
{
    /// <summary>Nombre de la sección de configuración.</summary>
    public const string SectionName = "Oracle";

    /// <summary>Cadena de conexión de ODP.NET.</summary>
    public string ConnectionString { get; set; } = string.Empty;
}
