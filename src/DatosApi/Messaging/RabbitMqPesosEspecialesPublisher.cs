using System.Text.Json;
using DatosApi.Options;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace DatosApi.Messaging;

/// <summary>
/// Publicador best-effort sobre RabbitMQ con acceso serializado al canal,
/// <c>mandatory</c> y publisher confirms. Si el broker no está disponible o no
/// confirma la recepción, registra el error y no propaga la excepción: el dato
/// ya quedó guardado en Oracle.
/// </summary>
public sealed class RabbitMqPesosEspecialesPublisher : IPesosEspecialesPublisher, IDisposable
{
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(5);

    private readonly RabbitMqOptions _options;
    private readonly ILogger<RabbitMqPesosEspecialesPublisher> _logger;
    private readonly object _sync = new();
    private IConnection? _connection;
    private IModel? _channel;
    private bool _mensajeDevuelto;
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
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                var channel = ObtenerOCrearCanalSinLock();
                _mensajeDevuelto = false;

                var body = JsonSerializer.SerializeToUtf8Bytes(new { id });
                var properties = channel.CreateBasicProperties();
                properties.ContentType = "application/json";
                properties.Persistent = true;
                properties.DeliveryMode = 2;

                channel.BasicPublish(
                    exchange: string.Empty,
                    routingKey: _options.QueueName,
                    mandatory: true,
                    basicProperties: properties,
                    body: body);

                channel.WaitForConfirmsOrDie(ConfirmTimeout);

                if (_mensajeDevuelto)
                {
                    _logger.LogError(
                        "El mensaje del dato {Id} fue devuelto por RabbitMQ (sin ruta para la cola {Cola}). El dato quedó guardado en Oracle.",
                        id,
                        _options.QueueName);
                    return;
                }

                _logger.LogInformation(
                    "Dato {Id} publicado y confirmado en la cola {Cola}.",
                    id,
                    _options.QueueName);
            }
        }
        catch (Exception ex)
        {
            ReiniciarCanal();
            _logger.LogError(
                ex,
                "No se pudo publicar o confirmar el dato {Id} en la cola {Cola}. El dato quedó guardado en Oracle.",
                id,
                _options.QueueName);
        }
    }

    private IModel ObtenerOCrearCanalSinLock()
    {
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
        _channel.ConfirmSelect();
        _channel.BasicReturn += (_, args) =>
        {
            _mensajeDevuelto = true;
            _logger.LogWarning(
                "RabbitMQ devolvió un mensaje sin ruta (ReplyCode={ReplyCode}, ReplyText={ReplyText}, RoutingKey={RoutingKey}).",
                args.ReplyCode,
                args.ReplyText,
                args.RoutingKey);
        };
        _channel.QueueDeclare(
            queue: _options.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null);

        return _channel;
    }

    private void ReiniciarCanal()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _channel?.Dispose();
            }
            catch
            {
                // Se descarta el canal defectuoso para reabrirlo en la siguiente publicación.
            }
            finally
            {
                _channel = null;
            }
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
