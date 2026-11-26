using DatosApi.Contracts;

namespace DatosApi.Tests;

public class PaginacionTests
{
    [Theory]
    [InlineData(100000L, 20, 5000)]
    [InlineData(21L, 20, 2)]
    [InlineData(20L, 20, 1)]
    [InlineData(1L, 20, 1)]
    [InlineData(0L, 20, 0)]
    public void CalculaElTotalDePaginas(long totalRegistros, int tamanoPagina, int esperado)
    {
        Assert.Equal(esperado, Paginacion.CalcularTotalPaginas(totalRegistros, tamanoPagina));
    }
}
