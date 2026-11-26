using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DatosApi.Contracts;
using DatosApi.Data;
using DatosApi.Errors;
using DatosApi.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DatosApi.Tests;

public sealed class DatosApiContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _baseFactory;

    public DatosApiContractTests(WebApplicationFactory<Program> baseFactory)
    {
        _baseFactory = baseFactory;
    }

    private (HttpClient Client, FakeRepository Repo, FakePublisher Publisher) CrearCliente()
    {
        var repo = new FakeRepository();
        var publisher = new FakePublisher();

        var factory = _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatosRepository>();
                services.RemoveAll<IPesosEspecialesPublisher>();
                services.AddSingleton<IDatosRepository>(repo);
                services.AddSingleton<IPesosEspecialesPublisher>(publisher);
            });
        });

        return (factory.CreateClient(), repo, publisher);
    }

    [Fact]
    public async Task OpenApi_DeclaraTodosLosCodigosYProblemJsonYContratoEstricto()
    {
        var (client, _, _) = CrearCliente();

        var response = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = doc.RootElement.GetProperty("paths");

        var datosPath = paths.GetProperty("/api/datos");
        AssertHasResponses(datosPath.GetProperty("get"), "200", "400", "500");
        AssertHasResponses(datosPath.GetProperty("post"), "201", "400", "409", "415", "500");

        var datoIdPath = paths.GetProperty("/api/datos/{id}");
        AssertHasResponses(datoIdPath.GetProperty("get"), "200", "404", "500");
        AssertHasResponses(datoIdPath.GetProperty("put"), "200", "400", "404", "415", "500");
        AssertHasResponses(datoIdPath.GetProperty("delete"), "204", "404", "500");

        // Verificar que las respuestas de error usan application/problem+json.
        var post415 = datosPath.GetProperty("post").GetProperty("responses").GetProperty("415");
        Assert.True(post415.GetProperty("content").TryGetProperty("application/problem+json", out _));

        // Verificar additionalProperties: false y required en ActualizarDescripcionRequest.
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        var actualizarSchema = schemas.GetProperty("ActualizarDescripcionRequest");
        Assert.False(actualizarSchema.GetProperty("additionalProperties").GetBoolean());
        var required = actualizarSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("descripcion", required);
    }

    [Fact]
    public async Task RutaInexistente_Devuelve404ConProblemDetails()
    {
        var (client, _, _) = CrearCliente();

        var response = await client.GetAsync("/no-existe");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(404, doc.RootElement.GetProperty("status").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task VerboNoPermitido_Devuelve405ConAllowYProblemDetails()
    {
        var (client, _, _) = CrearCliente();

        var response = await client.PatchAsync("/api/datos/1", new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.NotEmpty(response.Content.Headers.Allow);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("POST", "/api/datos")]
    [InlineData("PUT", "/api/datos/1")]
    public async Task ContentTypeNoAdmitido_Devuelve415ConProblemDetails(string metodo, string ruta)
    {
        var (client, repo, _) = CrearCliente();
        using var request = new HttpRequestMessage(new HttpMethod(metodo), ruta)
        {
            Content = new StringContent("texto plano", Encoding.UTF8, "text/plain")
        };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, repo.Llamadas);
    }

    [Fact]
    public async Task RutaInexistenteConAcceptTextPlain_Devuelve404ConProblemDetails()
    {
        var (client, _, _) = CrearCliente();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/no-existe");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task JsonMalFormado_Devuelve400ConProblemDetails()
    {
        var (client, repo, _) = CrearCliente();
        var content = new StringContent("{invalido", Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/api/datos", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, repo.Llamadas);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"descripcion\":\"ok\",\"peso\":10}")]
    public async Task PutSinDescripcionOConCamposExtra_Devuelve400SinTocarRepositorio(string json)
    {
        var (client, repo, _) = CrearCliente();
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await client.PutAsync("/api/datos/1", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, repo.Llamadas);
    }

    [Theory]
    [InlineData("{\"descripcion\":null}")]
    [InlineData("{\"descripcion\":\"\"}")]
    [InlineData("{\"descripcion\":\"   \"}")]
    public async Task PutConNullOVacio_EnviaNullAlRepositorio(string json)
    {
        var (client, repo, _) = CrearCliente();
        repo.DatoPorId = new DatoDto
        {
            Id = 1,
            Codigo = "COD-1",
            Secuencia = 1,
            FechaRecepcion = DateTime.UtcNow,
            Peso = 10m,
            Descripcion = null
        };
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await client.PutAsync("/api/datos/1", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(repo.UltimaDescripcionActualizada);
    }

    [Theory]
    [InlineData("/api/datos?page=0")]
    [InlineData("/api/datos?page=-1")]
    [InlineData("/api/datos?page=abc")]
    [InlineData("/api/datos?page=1&pageSize=999")]
    [InlineData("/api/datos?page=1&page=2")]
    public async Task ListarConParametrosInvalidos_Devuelve400SinTocarRepositorio(string url)
    {
        var (client, repo, _) = CrearCliente();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, repo.Llamadas);
    }

    [Fact]
    public async Task Crear_PublicaSoloSiPesoSuperaUmbralYDevuelveDatoAlmacenado()
    {
        var (client, repo, publisher) = CrearCliente();

        var sinPublicar = new
        {
            codigo = "COD-01",
            secuencia = 1,
            fechaRecepcion = "2026-11-26T10:00:00",
            peso = 100.64m,
            descripcion = "Exacto"
        };
        var resp1 = await client.PostAsJsonAsync("/api/datos", sinPublicar);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        Assert.Empty(publisher.IdsPublicados);

        var conPublicar = new
        {
            codigo = "COD-02",
            secuencia = 1,
            fechaRecepcion = "2026-11-26T10:00:00",
            peso = 100.6401m,
            descripcion = "Especial"
        };
        var resp2 = await client.PostAsJsonAsync("/api/datos", conPublicar);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);
        Assert.Equal(new[] { repo.UltimoIdCreado }, publisher.IdsPublicados);
    }

    [Fact]
    public async Task CrearDuplicado_Devuelve409ConProblemDetails()
    {
        var (client, repo, _) = CrearCliente();
        repo.ExcepcionEnCrear = new ConflictException("Ya existe.");

        var response = await client.PostAsJsonAsync("/api/datos", new
        {
            codigo = "COD-01",
            secuencia = 1,
            fechaRecepcion = "2026-11-26T10:00:00",
            peso = 10m
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task ErrorInesperado_Devuelve500SinDetallesInternos()
    {
        var (client, repo, _) = CrearCliente();
        repo.ExcepcionEnObtener = new InvalidOperationException("detalle interno sensible");

        var response = await client.GetAsync("/api/datos/1");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("detalle interno sensible", body);
    }

    private static void AssertHasResponses(JsonElement operation, params string[] expectedCodes)
    {
        var responses = operation.GetProperty("responses");
        foreach (var code in expectedCodes)
        {
            Assert.True(responses.TryGetProperty(code, out _), $"Falta el código HTTP {code} en OpenAPI.");
        }
    }

    private sealed class FakeRepository : IDatosRepository
    {
        public int Llamadas { get; private set; }
        public long UltimoIdCreado { get; private set; }
        public string? UltimaDescripcionActualizada { get; private set; }
        public DatoDto? DatoPorId { get; set; }
        public Exception? ExcepcionEnCrear { get; set; }
        public Exception? ExcepcionEnObtener { get; set; }

        public Task<long> CrearAsync(CrearDatoRequest request, CancellationToken cancellationToken)
        {
            Llamadas++;
            if (ExcepcionEnCrear is not null)
            {
                throw ExcepcionEnCrear;
            }

            UltimoIdCreado = 500 + Llamadas;
            DatoPorId = new DatoDto
            {
                Id = UltimoIdCreado,
                Codigo = request.Codigo.Trim(),
                Secuencia = request.Secuencia!.Value,
                FechaRecepcion = request.FechaRecepcion!.Value,
                Peso = request.Peso!.Value,
                Descripcion = string.IsNullOrWhiteSpace(request.Descripcion) ? null : request.Descripcion
            };
            return Task.FromResult(UltimoIdCreado);
        }

        public Task<DatoDto?> ObtenerAsync(long id, CancellationToken cancellationToken)
        {
            Llamadas++;
            if (ExcepcionEnObtener is not null)
            {
                throw ExcepcionEnObtener;
            }

            return Task.FromResult(DatoPorId);
        }

        public Task<(IReadOnlyList<DatoListadoDto> Items, long Total)> ListarPaginadoAsync(long offset, int limit, CancellationToken cancellationToken)
        {
            Llamadas++;
            return Task.FromResult<(IReadOnlyList<DatoListadoDto>, long)>((Array.Empty<DatoListadoDto>(), 0));
        }

        public Task<bool> ActualizarDescripcionAsync(long id, string? descripcion, CancellationToken cancellationToken)
        {
            Llamadas++;
            UltimaDescripcionActualizada = descripcion;
            return Task.FromResult(true);
        }

        public Task<bool> EliminarAsync(long id, CancellationToken cancellationToken)
        {
            Llamadas++;
            return Task.FromResult(true);
        }
    }

    private sealed class FakePublisher : IPesosEspecialesPublisher
    {
        public List<long> IdsPublicados { get; } = [];

        public void Publicar(long id) => IdsPublicados.Add(id);
    }
}
