using System.Text.Json;
using DatosApi.Options;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace DatosApi.Messaging;

/// <summary>
/// Publicador best-effort sobre RabbitMQ. Si el broker no está disponible, registra
/// el error y no propaga la excepción: el dato ya quedó guardado en Oracle.
/// </summary>
public sealed class RabbitMqPesosEspecialesPublisher : IPesosEspecialesPublisher, IDisposable
{
    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqPesosEspecialesPublisher> _logger;
    private readonly object _sync = new();
    private IConnection? _connection;
    private IModel? _channel;
    private bool _disposed;

    /// <summary>Crea el publicador con la configuración de RabbitMQ.</summary>
    public RabbitMqPesosEspecialesPublisher(
        IOptions<RabbitMqOptions> options,
        ILogger<RabbitMqPesosEspecialesPublisher> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Publicar(long id)
    {
        try
        {
            var channel = ObtenerCanal();

            var body = JsonSerializer.SerializeToUtf8Bytes(new { id });
            var properties = channel.CreateBasicProperties();
            properties.ContentType = "application/json";
            properties.Persistent = true;
            properties.DeliveryMode = 2;

            channel.BasicPublish(
                exchange: string.Empty,
                routingKey: _options.QueueName,
                basicProperties: properties,
                body: body);

            _logger.LogInformation("Dato {Id} publicado en la cola {Cola}.", id, _options.QueueName);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "No se pudo publicar el dato {Id} en la cola {Cola}. El dato quedó guardado en Oracle.",
                id,
                _options.QueueName);
        }
    }

    private IModel ObtenerCanal()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_channel is { IsOpen: true })
            {
                return _channel;
            }

            if (_connection is not { IsOpen: true })
            {
                _channel?.Dispose();
                _connection?.Dispose();
                _connection = CrearConexion();
            }

            _channel = _connection.CreateModel();
            _channel.QueueDeclare(
                queue: _options.QueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null);

            return _channel;
        }
    }

    private IConnection CrearConexion()
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.HostName,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            VirtualHost = _options.VirtualHost,
            AutomaticRecoveryEnabled = true
        };

        return factory.CreateConnection();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _channel?.Dispose();
            _connection?.Dispose();
        }
    }
}
