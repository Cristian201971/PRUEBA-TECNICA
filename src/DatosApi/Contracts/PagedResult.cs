namespace DatosApi.Contracts;

/// <summary>Resultado paginado.</summary>
/// <typeparam name="T">Tipo de los elementos de la página.</typeparam>
public sealed class PagedResult<T>
{
    /// <summary>Crea un resultado paginado.</summary>
    public PagedResult(IReadOnlyList<T> items, int pagina, int tamanoPagina, long totalRegistros, int totalPaginas)
    {
        Items = items;
        Pagina = pagina;
        TamanoPagina = tamanoPagina;
        TotalRegistros = totalRegistros;
        TotalPaginas = totalPaginas;
    }

    /// <summary>Registros de la página solicitada.</summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>Página actual (empezando en 1).</summary>
    /// <example>1</example>
    public int Pagina { get; }

    /// <summary>Cantidad de registros por página.</summary>
    /// <example>20</example>
    public int TamanoPagina { get; }

    /// <summary>Total de registros que cumplen el filtro.</summary>
    /// <example>100000</example>
    public long TotalRegistros { get; }

    /// <summary>Total de páginas.</summary>
    /// <example>5000</example>
    public int TotalPaginas { get; }
}
