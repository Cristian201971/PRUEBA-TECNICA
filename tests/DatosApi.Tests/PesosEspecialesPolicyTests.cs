using System.Globalization;
using DatosApi.Messaging;

namespace DatosApi.Tests;

public class PesosEspecialesPolicyTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("100.63")]
    [InlineData("100.64")]
    [InlineData("100.6400")]
    public void NoPublica_CuandoElPesoNoSuperaElUmbral(string peso)
    {
        var valor = decimal.Parse(peso, CultureInfo.InvariantCulture);

        Assert.False(PesosEspecialesPolicy.DebePublicar(valor));
    }

    [Theory]
    [InlineData("100.6401")]
    [InlineData("100.65")]
    [InlineData("200")]
    public void Publica_CuandoElPesoSuperaElUmbral(string peso)
    {
        var valor = decimal.Parse(peso, CultureInfo.InvariantCulture);

        Assert.True(PesosEspecialesPolicy.DebePublicar(valor));
    }
}
