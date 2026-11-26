using System.Diagnostics;
using DatosApi.Contracts;
using DatosApi.Data;
using DatosApi.Errors;
using DatosApi.Messaging;
using Microsoft.AspNetCore.Mvc;

namespace DatosApi.Controllers;

/// <summary>Operaciones CRUD sobre la tabla DATOS a través del package PKG_DATOS.</summary>
[ApiController]
[Route("api/datos")]
public sealed class DatosController : ControllerBase
{
    private readonly IDatosRepository _repository;
    private readonly IPesosEspecialesPublisher _pesosEspecialesPublisher;

    /// <summary>Crea el controlador con el repositorio y el publicador de pesos especiales.</summary>
    public DatosController(
        IDatosRepository repository,
        IPesosEspecialesPublisher pesosEspecialesPublisher)
    {
        _repository = repository;
        _pesosEspecialesPublisher = pesosEspecialesPublisher;
    }

    /// <summary>Lista los datos de forma paginada, con 20 registros fijos por página.</summary>
    /// <remarks>
    /// Devuelve los mismos campos que SP_LISTAR, incluido TOTAL_CODIGO, junto con
    /// los metadatos de paginación. Si la página solicitada supera el total, la
    /// lista de registros viene vacía y los metadatos siguen siendo correctos.
    /// </remarks>
    /// <param name="page">Número de página, empezando en 1.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <response code="200">Página solicitada con sus metadatos de paginación.</response>
    /// <response code="400">El número de página no es válido.</response>
    /// <response code="500">Error inesperado.</response>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<DatoListadoDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PagedResult<DatoListadoDto>>> Listar(
        [FromQuery] int page = 1,
        CancellationToken cancellationToken = default)
    {
        if (HttpContext?.Request.Query is { } query)
        {
            foreach (var key in query.Keys)
            {
                if (!string.Equals(key, "page", StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError(key, $"El parámetro '{key}' no está permitido.");
                }
            }

            if (query["page"].Count > 1)
            {
                ModelState.AddModelError("page", "El parámetro 'page' no puede repetirse.");
            }
        }

        if (page < 1)
        {
            ModelState.AddModelError(nameof(page), "El número de página debe ser mayor o igual a 1.");
        }

        if (!ModelState.IsValid)
        {
            return ProblemaDeValidacion();
        }

        var offset = (long)(page - 1) * Paginacion.TamanoPagina;
        var (items, total) = await _repository.ListarPaginadoAsync(offset, Paginacion.TamanoPagina, cancellationToken);
        var totalPaginas = Paginacion.CalcularTotalPaginas(total, Paginacion.TamanoPagina);

        return Ok(new PagedResult<DatoListadoDto>(items, page, Paginacion.TamanoPagina, total, totalPaginas));
    }

    /// <summary>Obtiene un dato por su ID.</summary>
    /// <param name="id">ID del dato.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <response code="200">Dato encontrado.</response>
    /// <response code="404">No existe un dato con ese ID.</response>
    /// <response code="500">Error inesperado.</response>
    [HttpGet("{id:long}")]
    [ProducesResponseType(typeof(DatoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<DatoDto>> Obtener(long id, CancellationToken cancellationToken = default)
    {
        var dato = await _repository.ObtenerAsync(id, cancellationToken)
                   ?? throw new NotFoundException($"No existe un dato con ID {id}.");

        return Ok(dato);
    }

    /// <summary>Crea un dato. Si el peso es mayor que 100,64 publica el ID en pesos_especiales.</summary>
    /// <remarks>
    /// La respuesta incluye el ID generado por la secuencia SEQ_DATOS. El mensaje
    /// en RabbitMQ solo se publica si el dato quedó efectivamente guardado.
    /// </remarks>
    /// <param name="request">Datos a crear.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <response code="201">Dato creado. Incluye el ID generado por la secuencia.</response>
    /// <response code="400">Datos de entrada inválidos.</response>
    /// <response code="409">Ya existe un dato con el mismo CODIGO y SECUENCIA.</response>
    /// <response code="415">Tipo de contenido no admitido (se requiere application/json).</response>
    /// <response code="500">Error inesperado.</response>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(DatoDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<DatoDto>> Crear(
        [FromBody] CrearDatoRequest request,
        CancellationToken cancellationToken = default)
    {
        var id = await _repository.CrearAsync(request, cancellationToken);

        if (PesosEspecialesPolicy.DebePublicar(request.Peso!.Value))
        {
            _pesosEspecialesPublisher.Publicar(id);
        }

        var dto = await _repository.ObtenerAsync(id, cancellationToken) ?? new DatoDto
        {
            Id = id,
            Codigo = request.Codigo.Trim(),
            Secuencia = request.Secuencia!.Value,
            FechaRecepcion = request.FechaRecepcion!.Value,
            Peso = request.Peso!.Value,
            Descripcion = NormalizarDescripcion(request.Descripcion)
        };

        return CreatedAtAction(nameof(Obtener), new { id }, dto);
    }

    /// <summary>Actualiza únicamente la descripción de un dato.</summary>
    /// <remarks>
    /// La propiedad <c>descripcion</c> debe estar presente en el cuerpo JSON.
    /// Cualquier intento de enviar un campo distinto de <c>descripcion</c> o un cuerpo
    /// sin esa propiedad se rechaza con 400 y no llega a la base de datos. Enviar
    /// <c>null</c> o una cadena vacía borra la descripción.
    /// </remarks>
    /// <param name="id">ID del dato.</param>
    /// <param name="request">Nueva descripción.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <response code="200">Dato actualizado.</response>
    /// <response code="400">Datos de entrada inválidos, propiedad faltante o campos no permitidos.</response>
    /// <response code="404">No existe un dato con ese ID.</response>
    /// <response code="415">Tipo de contenido no admitido (se requiere application/json).</response>
    /// <response code="500">Error inesperado.</response>
    [HttpPut("{id:long}")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(DatoDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<DatoDto>> Actualizar(
        long id,
        [FromBody] ActualizarDescripcionRequest request,
        CancellationToken cancellationToken = default)
    {
        var actualizado = await _repository.ActualizarDescripcionAsync(
            id,
            NormalizarDescripcion(request.Descripcion),
            cancellationToken);

        if (!actualizado)
        {
            throw new NotFoundException($"No existe un dato con ID {id}.");
        }

        var dato = await _repository.ObtenerAsync(id, cancellationToken)
                   ?? throw new NotFoundException($"No existe un dato con ID {id}.");

        return Ok(dato);
    }

    /// <summary>Elimina un dato por su ID.</summary>
    /// <param name="id">ID del dato.</param>
    /// <param name="cancellationToken">Token de cancelación.</param>
    /// <response code="204">Dato eliminado.</response>
    /// <response code="404">No existe un dato con ese ID.</response>
    /// <response code="500">Error inesperado.</response>
    [HttpDelete("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Eliminar(long id, CancellationToken cancellationToken = default)
    {
        var eliminado = await _repository.EliminarAsync(id, cancellationToken);
        if (!eliminado)
        {
            throw new NotFoundException($"No existe un dato con ID {id}.");
        }

        return NoContent();
    }

    private ObjectResult ProblemaDeValidacion()
    {
        var problem = new ValidationProblemDetails(ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Solicitud inválida",
            Instance = HttpContext?.Request.Path
        };
        problem.Extensions["traceId"] = Activity.Current?.Id ?? HttpContext?.TraceIdentifier;

        return new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { "application/problem+json" }
        };
    }

    private static string? NormalizarDescripcion(string? descripcion)
        => string.IsNullOrWhiteSpace(descripcion) ? null : descripcion;
}
