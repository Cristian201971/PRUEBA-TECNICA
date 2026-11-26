using DatosApi.Contracts;

namespace DatosApi.Data;

/// <summary>Acceso a datos de la tabla DATOS a través del package PKG_DATOS.</summary>
public interface IDatosRepository
{
    /// <summary>Crea un dato y devuelve el ID generado por la secuencia.</summary>
    Task<long> CrearAsync(CrearDatoRequest request, CancellationToken cancellationToken);

    /// <summary>Obtiene un dato por su ID, o null si no existe.</summary>
    Task<DatoDto?> ObtenerAsync(long id, CancellationToken cancellationToken);

    /// <summary>Obtiene una página de datos y el total de registros.</summary>
    Task<(IReadOnlyList<DatoListadoDto> Items, long Total)> ListarPaginadoAsync(
        long offset,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>Actualiza solo la descripción. Devuelve false si el ID no existe.</summary>
    Task<bool> ActualizarDescripcionAsync(long id, string? descripcion, CancellationToken cancellationToken);

    /// <summary>Elimina un dato. Devuelve false si el ID no existe.</summary>
    Task<bool> EliminarAsync(long id, CancellationToken cancellationToken);
}
