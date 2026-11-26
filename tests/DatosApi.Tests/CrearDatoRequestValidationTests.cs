using System.ComponentModel.DataAnnotations;
using DatosApi.Contracts;

namespace DatosApi.Tests;

public class CrearDatoRequestValidationTests
{
    private static IReadOnlyList<ValidationResult> Validar(CrearDatoRequest request)
    {
        var resultados = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), resultados, validateAllProperties: true);
        return resultados;
    }

    private static CrearDatoRequest RequestValido() => new()
    {
        Codigo = "COD-00001",
        Secuencia = 1,
        FechaRecepcion = new DateTime(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc),
        Peso = 100.65m,
        Descripcion = "Recepción en bodega"
    };

    [Fact]
    public void RequestValido_NoTieneErrores()
    {
        Assert.Empty(Validar(RequestValido()));
    }

    [Fact]
    public void CodigoEnBlanco_EsInvalido()
    {
        var invalido = new CrearDatoRequest
        {
            Codigo = "   ",
            Secuencia = 1,
            FechaRecepcion = DateTime.UtcNow,
            Peso = 1m
        };

        Assert.Contains(Validar(invalido), r => r.MemberNames.Contains(nameof(CrearDatoRequest.Codigo)));
    }

    [Fact]
    public void CodigoMayorA32_EsInvalido()
    {
        var request = new CrearDatoRequest
        {
            Codigo = new string('A', 33),
            Secuencia = 1,
            FechaRecepcion = DateTime.UtcNow,
            Peso = 1m
        };

        Assert.Contains(Validar(request), r => r.MemberNames.Contains(nameof(CrearDatoRequest.Codigo)));
    }

    [Fact]
    public void PesoConMasDeCuatroDecimales_EsInvalido()
    {
        var request = new CrearDatoRequest
        {
            Codigo = "COD-00001",
            Secuencia = 1,
            FechaRecepcion = DateTime.UtcNow,
            Peso = 1.23456m
        };

        Assert.Contains(Validar(request), r => r.MemberNames.Contains(nameof(CrearDatoRequest.Peso)));
    }

    [Fact]
    public void PesoNegativo_EsInvalido()
    {
        var request = new CrearDatoRequest
        {
            Codigo = "COD-00001",
            Secuencia = 1,
            FechaRecepcion = DateTime.UtcNow,
            Peso = -1m
        };

        Assert.Contains(Validar(request), r => r.MemberNames.Contains(nameof(CrearDatoRequest.Peso)));
    }

    [Fact]
    public void DescripcionMayorA320_EsInvalida()
    {
        var request = new CrearDatoRequest
        {
            Codigo = "COD-00001",
            Secuencia = 1,
            FechaRecepcion = DateTime.UtcNow,
            Peso = 1m,
            Descripcion = new string('a', 321)
        };

        Assert.Contains(Validar(request), r => r.MemberNames.Contains(nameof(CrearDatoRequest.Descripcion)));
    }

    [Fact]
    public void CamposObligatoriosFaltantes_SonInvalidos()
    {
        var request = new CrearDatoRequest { Codigo = "COD-00001" };
        var errores = Validar(request);

        Assert.Contains(errores, r => r.MemberNames.Contains(nameof(CrearDatoRequest.Secuencia)));
        Assert.Contains(errores, r => r.MemberNames.Contains(nameof(CrearDatoRequest.FechaRecepcion)));
        Assert.Contains(errores, r => r.MemberNames.Contains(nameof(CrearDatoRequest.Peso)));
    }
}
