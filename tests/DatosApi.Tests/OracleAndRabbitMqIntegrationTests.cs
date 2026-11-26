using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DatosApi.Contracts;
using DatosApi.Messaging;
using DatosApi.Options;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Oracle.ManagedDataAccess.Client;
using RabbitMQ.Client;

namespace DatosApi.Tests;

[Trait("Category", "Integration")]
public sealed class OracleAndRabbitMqIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string OracleConn = "User Id=prueba;Password=prueba;Data Source=localhost:1521/FREEPDB1";
    private const string QueueName = "pesos_especiales";

    private readonly WebApplicationFactory<Program> _factory;

    public OracleAndRabbitMqIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CrudCompleto_Conflictos_Unicode_Y_Consistencia()
    {
        var client = _factory.CreateClient();
        var codigo = $"IT-{Guid.NewGuid():N}"[..20];
        var descripcion = string.Concat(Enumerable.Repeat("📦", 320));
        long? creadoId = null;

        try
        {
            // 1. Crear con 320 emojis y peso <= 100.64 (no publica).
            var crearResp = await client.PostAsJsonAsync("/api/datos", new
            {
                codigo,
                secuencia = 1,
                fechaRecepcion = "2026-11-26T15:16:17.123456",
                peso = 100.64m,
                descripcion
            });

            Assert.Equal(HttpStatusCode.Created, crearResp.StatusCode);
            var creado = await crearResp.Content.ReadFromJsonAsync<DatoDto>();
            Assert.NotNull(creado);
            Assert.True(creado!.Id > 0);
            creadoId = creado.Id;
            Assert.NotNull(crearResp.Headers.Location);

            // 2. Obtener y verificar consistencia exacta.
            var obtener = await client.GetFromJsonAsync<DatoDto>($"/api/datos/{creado.Id}");
            Assert.NotNull(obtener);
            Assert.Equal(creado.Codigo, obtener!.Codigo);
            Assert.Equal(creado.FechaRecepcion, obtener.FechaRecepcion);
            Assert.Equal(creado.Peso, obtener.Peso);
            Assert.Equal(descripcion, obtener.Descripcion);

            // 3. Conflicto por CODIGO + SECUENCIA duplicado -> 409.
            var dupResp = await client.PostAsJsonAsync("/api/datos", new
            {
                codigo,
                secuencia = 1,
                fechaRecepcion = "2026-11-26T15:16:17",
                peso = 50m
            });
            Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

            // 4. Actualizar solo descripción y luego borrarla con null.
            var putResp = await client.PutAsJsonAsync($"/api/datos/{creado.Id}", new { descripcion = "Actualizada" });
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
            var actualizado = await putResp.Content.ReadFromJsonAsync<DatoDto>();
            Assert.Equal("Actualizada", actualizado!.Descripcion);

            var borrarDescResp = await client.PutAsJsonAsync($"/api/datos/{creado.Id}", new { descripcion = (string?)null });
            Assert.Equal(HttpStatusCode.OK, borrarDescResp.StatusCode);
            var sinDesc = await borrarDescResp.Content.ReadFromJsonAsync<DatoDto>();
            Assert.Null(sinDesc!.Descripcion);

            // 5. Eliminar -> 204, luego GET -> 404.
            var delResp = await client.DeleteAsync($"/api/datos/{creado.Id}");
            Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
            creadoId = null;

            var getTrasEliminar = await client.GetAsync($"/api/datos/{creado.Id}");
            Assert.Equal(HttpStatusCode.NotFound, getTrasEliminar.StatusCode);
        }
        finally
        {
            if (creadoId is > 0)
            {
                await client.DeleteAsync($"/api/datos/{creadoId.Value}");
            }
        }
    }

    [Fact]
    public async Task ListadoPaginado_Devuelve20ElementosYMetadatosCorrectos()
    {
        var client = _factory.CreateClient();

        var page1 = await client.GetFromJsonAsync<PagedResult<DatoListadoDto>>("/api/datos?page=1");
        Assert.NotNull(page1);
        Assert.Equal(1, page1!.Pagina);
        Assert.Equal(20, page1.TamanoPagina);
        Assert.Equal(20, page1.Items.Count);
        Assert.True(page1.TotalRegistros >= 100000);

        var fueraDeRango = await client.GetFromJsonAsync<PagedResult<DatoListadoDto>>($"/api/datos?page={page1.TotalPaginas + 10}");
        Assert.NotNull(fueraDeRango);
        Assert.Empty(fueraDeRango!.Items);
        Assert.Equal(page1.TotalRegistros, fueraDeRango.TotalRegistros);
    }

    [Fact]
    public async Task SqlPackage_PreservaFiltroCaseInsensitiveYConteoExactoPorCodigo()
    {
        var prefijo = $"F{Guid.NewGuid():N}"[..10];
        var codMin = prefijo.ToLowerInvariant();
        var codMay = prefijo.ToUpperInvariant();
        var ids = new List<long>();

        await using var conn = new OracleConnection(OracleConn);
        await conn.OpenAsync();

        try
        {
            ids.Add(await InsertarDirectoAsync(conn, codMin, 1));
            ids.Add(await InsertarDirectoAsync(conn, codMin, 2));
            ids.Add(await InsertarDirectoAsync(conn, codMay, 1));

            await using var cmd = new OracleCommand("PKG_DATOS.SP_LISTAR_PAGINADO", conn)
            {
                CommandType = CommandType.StoredProcedure,
                BindByName = true
            };
            cmd.Parameters.Add("p_codigo", OracleDbType.Varchar2, $"  {codMin}  ", ParameterDirection.Input);
            cmd.Parameters.Add("p_offset", OracleDbType.Int64, 0, ParameterDirection.Input);
            cmd.Parameters.Add("p_limit", OracleDbType.Int32, 20, ParameterDirection.Input);
            var totalParam = new OracleParameter("p_total", OracleDbType.Decimal, ParameterDirection.Output);
            cmd.Parameters.Add(totalParam);
            cmd.Parameters.Add("p_cursor", OracleDbType.RefCursor, ParameterDirection.Output);

            var resultados = new Dictionary<string, int>();
            await using (var reader = await cmd.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    var cod = reader.GetString(reader.GetOrdinal("CODIGO"));
                    var totalCod = Convert.ToInt32(reader.GetValue(reader.GetOrdinal("TOTAL_CODIGO")));
                    resultados[cod] = totalCod;
                }
            }

            Assert.Equal(2, resultados[codMin]);
            Assert.Equal(1, resultados[codMay]);
        }
        finally
        {
            foreach (var id in ids)
            {
                await using var del = new OracleCommand("PKG_DATOS.SP_ELIMINAR", conn)
                {
                    CommandType = CommandType.StoredProcedure,
                    BindByName = true
                };
                del.Parameters.Add("p_id", OracleDbType.Int64, id, ParameterDirection.Input);
                await del.ExecuteNonQueryAsync();
            }
        }
    }

    [Fact]
    public async Task RabbitMq_PublicaConConfirmacionYPropiedadesYResisteConcurrencia()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new RabbitMqOptions
        {
            HostName = "localhost",
            Port = 5672,
            UserName = "prueba",
            Password = "prueba",
            VirtualHost = "/",
            QueueName = QueueName
        });

        using var publisher = new RabbitMqPesosEspecialesPublisher(
            options,
            NullLogger<RabbitMqPesosEspecialesPublisher>.Instance);

        var idsPrueba = Enumerable.Range(990001, 10).Select(x => (long)x).ToHashSet();

        // Publicación concurrente sobre el mismo singleton.
        await Task.WhenAll(idsPrueba.Select(id => Task.Run(() => publisher.Publicar(id))));

        var factory = new ConnectionFactory
        {
            HostName = "localhost",
            Port = 5672,
            UserName = "prueba",
            Password = "prueba",
            VirtualHost = "/"
        };

        using var conn = factory.CreateConnection();
        using var channel = conn.CreateModel();

        var recibidos = new HashSet<long>();
        var aReencolar = new List<(ulong Tag, byte[] Body, IBasicProperties Props)>();

        while (recibidos.Count < idsPrueba.Count)
        {
            var result = channel.BasicGet(QueueName, autoAck: false);
            if (result is null)
            {
                break;
            }

            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(result.Body.ToArray()));
            if (doc.RootElement.TryGetProperty("id", out var idProp) && idsPrueba.Contains(idProp.GetInt64()))
            {
                Assert.Equal("application/json", result.BasicProperties.ContentType);
                Assert.Equal(2, result.BasicProperties.DeliveryMode);
                recibidos.Add(idProp.GetInt64());
                channel.BasicAck(result.DeliveryTag, multiple: false);
            }
            else
            {
                aReencolar.Add((result.DeliveryTag, result.Body.ToArray(), result.BasicProperties));
            }
        }

        foreach (var item in aReencolar)
        {
            channel.BasicNack(item.Tag, multiple: false, requeue: true);
        }

        Assert.Equal(idsPrueba, recibidos);
    }

    private static async Task<long> InsertarDirectoAsync(OracleConnection conn, string codigo, int secuencia)
    {
        await using var cmd = new OracleCommand("PKG_DATOS.SP_INSERTAR", conn)
        {
            CommandType = CommandType.StoredProcedure,
            BindByName = true
        };
        cmd.Parameters.Add("p_codigo", OracleDbType.Varchar2, codigo, ParameterDirection.Input);
        cmd.Parameters.Add("p_secuencia", OracleDbType.Int32, secuencia, ParameterDirection.Input);
        cmd.Parameters.Add("p_fecha_recepcion", OracleDbType.TimeStamp, DateTime.UtcNow, ParameterDirection.Input);
        cmd.Parameters.Add("p_peso", OracleDbType.Decimal, 10m, ParameterDirection.Input);
        cmd.Parameters.Add("p_descripcion", OracleDbType.Varchar2, DBNull.Value, ParameterDirection.Input);
        var idParam = new OracleParameter("p_id", OracleDbType.Decimal, ParameterDirection.Output);
        cmd.Parameters.Add(idParam);
        await cmd.ExecuteNonQueryAsync();
        return Convert.ToInt64(idParam.Value.ToString());
    }
}
