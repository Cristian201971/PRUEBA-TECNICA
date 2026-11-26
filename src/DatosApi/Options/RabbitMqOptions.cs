namespace DatosApi.Options;

/// <summary>Configuración de la conexión a RabbitMQ.</summary>
public sealed class RabbitMqOptions
{
    /// <summary>Nombre de la sección de configuración.</summary>
    public const string SectionName = "RabbitMq";

    /// <summary>Host de RabbitMQ.</summary>
    public string HostName { get; set; } = "localhost";

    /// <summary>Puerto AMQP.</summary>
    public int Port { get; set; } = 5672;

    /// <summary>Usuario de RabbitMQ.</summary>
    public string UserName { get; set; } = "guest";

    /// <summary>Clave de RabbitMQ.</summary>
    public string Password { get; set; } = "guest";

    /// <summary>Virtual host.</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>Nombre de la cola durable de pesos especiales.</summary>
    public string QueueName { get; set; } = "pesos_especiales";
}
