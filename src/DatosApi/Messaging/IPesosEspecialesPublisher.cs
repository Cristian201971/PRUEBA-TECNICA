namespace DatosApi.Messaging;

/// <summary>Publica el ID de un dato en la cola de pesos especiales.</summary>
public interface IPesosEspecialesPublisher
{
    /// <summary>Publica el ID en la cola durable. No lanza si RabbitMQ no está disponible.</summary>
    void Publicar(long id);
}
