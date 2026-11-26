namespace DatosApi.Contracts;

/// <summary>Cálculos de paginación.</summary>
public static class Paginacion
{
    /// <summary>Cantidad fija de registros por página.</summary>
    public const int TamanoPagina = 20;

    /// <summary>Calcula el total de páginas para un total de registros y un tamaño de página.</summary>
    public static int CalcularTotalPaginas(long totalRegistros, int tamanoPagina)
    {
        if (totalRegistros <= 0 || tamanoPagina <= 0)
        {
            return 0;
        }

        return (int)Math.Ceiling(totalRegistros / (double)tamanoPagina);
    }
}
