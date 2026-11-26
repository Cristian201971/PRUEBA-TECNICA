using System.Data;
using System.Data.Common;
using System.Globalization;
using DatosApi.Contracts;
using DatosApi.Errors;
using DatosApi.Options;
using Microsoft.Extensions.Options;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace DatosApi.Data;

/// <summary>Implementación ADO.NET sobre el package PKG_DATOS de Oracle.</summary>
public sealed class OracleDatosRepository : IDatosRepository
{
    private readonly string _connectionString;

    /// <summary>Crea el repositorio con la cadena de conexión configurada.</summary>
    public OracleDatosRepository(IOptions<OracleOptions> options)
    {
        _connectionString = options.Value.ConnectionString;
    }

    /// <inheritdoc />
    public async Task<long> CrearAsync(CrearDatoRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await AbrirConexionAsync(cancellationToken);
            using var transaction = connection.BeginTransaction();
            await using var command = CrearComando(connection, "PKG_DATOS.SP_INSERTAR");
            command.Transaction = transaction;

            var descripcionNormalizada = string.IsNullOrWhiteSpace(request.Descripcion) ? null : request.Descripcion;
            command.Parameters.Add(new OracleParameter("p_codigo", OracleDbType.Varchar2, request.Codigo.Trim(), ParameterDirection.Input));
            command.Parameters.Add(new OracleParameter("p_secuencia", OracleDbType.Int32, request.Secuencia!.Value, ParameterDirection.Input));
            command.Parameters.Add(new OracleParameter("p_fecha_recepcion", OracleDbType.TimeStamp, request.FechaRecepcion!.Value, ParameterDirection.Input));
            command.Parameters.Add(new OracleParameter("p_peso", OracleDbType.Decimal, request.Peso!.Value, ParameterDirection.Input));
            command.Parameters.Add(new OracleParameter("p_descripcion", OracleDbType.Varchar2, (object?)descripcionNormalizada ?? DBNull.Value, ParameterDirection.Input));

            var idParameter = new OracleParameter("p_id", OracleDbType.Decimal, ParameterDirection.Output);
            command.Parameters.Add(idParameter);

            await command.ExecuteNonQueryAsync(cancellationToken);
            transaction.Commit();

            return ConvertirAInt64(idParameter.Value);
        }
        catch (OracleException ex) when (ex.Number == 1)
        {
            throw new ConflictException(
                $"Ya existe un dato con CODIGO '{request.Codigo.Trim()}' y SECUENCIA {request.Secuencia}.");
        }
    }

    /// <inheritdoc />
    public async Task<DatoDto?> ObtenerAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirConexionAsync(cancellationToken);
        await using var command = CrearComando(connection, "PKG_DATOS.SP_OBTENER");

        command.Parameters.Add(new OracleParameter("p_id", OracleDbType.Int64, id, ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("p_cursor", OracleDbType.RefCursor, ParameterDirection.Output));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new DatoDto
        {
            Id = LeerInt64(reader, "ID"),
            Codigo = reader.GetString(reader.GetOrdinal("CODIGO")),
            Secuencia = LeerInt32(reader, "SECUENCIA"),
            FechaRecepcion = reader.GetDateTime(reader.GetOrdinal("FECHARECEPCION")),
            Peso = reader.GetDecimal(reader.GetOrdinal("PESO")),
            Descripcion = LeerStringOpcional(reader, "DESCRIPCION")
        };
    }

    /// <inheritdoc />
    public async Task<(IReadOnlyList<DatoListadoDto> Items, long Total)> ListarPaginadoAsync(
        long offset,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var connection = await AbrirConexionAsync(cancellationToken);
        // Transacción serializable para que COUNT(*) y el cursor lean la misma fotografía.
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        await using var command = CrearComando(connection, "PKG_DATOS.SP_LISTAR_PAGINADO");
        command.Transaction = transaction;

        command.Parameters.Add(new OracleParameter("p_codigo", OracleDbType.Varchar2, DBNull.Value, ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("p_offset", OracleDbType.Int64, offset, ParameterDirection.Input));
        command.Parameters.Add(new OracleParameter("p_limit", OracleDbType.Int32, limit, ParameterDirection.Input));

        var totalParameter = new OracleParameter("p_total", OracleDbType.Decimal, ParameterDirection.Output);
        command.Parameters.Add(totalParameter);
        command.Parameters.Add(new OracleParameter("p_cursor", OracleDbType.RefCursor, ParameterDirection.Output));

        var items = new List<DatoListadoDto>(limit);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new DatoListadoDto
                {
                    Id = LeerInt64(reader, "ID"),
                    Codigo = reader.GetString(reader.GetOrdinal("CODIGO")),
                    Secuencia = LeerInt32(reader, "SECUENCIA"),
                    FechaRecepcion = reader.GetDateTime(reader.GetOrdinal("FECHARECEPCION")),
                    Peso = reader.GetDecimal(reader.GetOrdinal("PESO")),
                    Descripcion = LeerStringOpcional(reader, "DESCRIPCION"),
                    TotalCodigo = LeerInt32(reader, "TOTAL_CODIGO")
                });
            }
        }

        return (items, ConvertirAInt64(totalParameter.Value));
    }

    /// <inheritdoc />
    public async Task<bool> ActualizarDescripcionAsync(long id, string? descripcion, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await AbrirConexionAsync(cancellationToken);
            using var transaction = connection.BeginTransaction();
            await using var command = CrearComando(connection, "PKG_DATOS.SP_ACTUALIZAR_DESCRIPCION");
            command.Transaction = transaction;

            command.Parameters.Add(new OracleParameter("p_id", OracleDbType.Int64, id, ParameterDirection.Input));
            command.Parameters.Add(new OracleParameter("p_descripcion", OracleDbType.Varchar2, (object?)descripcion ?? DBNull.Value, ParameterDirection.Input));

            await command.ExecuteNonQueryAsync(cancellationToken);
            transaction.Commit();
            return true;
        }
        catch (OracleException ex) when (ex.Number == 20001)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<bool> EliminarAsync(long id, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await AbrirConexionAsync(cancellationToken);
            using var transaction = connection.BeginTransaction();
            await using var command = CrearComando(connection, "PKG_DATOS.SP_ELIMINAR");
            command.Transaction = transaction;

            command.Parameters.Add(new OracleParameter("p_id", OracleDbType.Int64, id, ParameterDirection.Input));

            await command.ExecuteNonQueryAsync(cancellationToken);
            transaction.Commit();
            return true;
        }
        catch (OracleException ex) when (ex.Number == 20001)
        {
            return false;
        }
    }

    private async Task<OracleConnection> AbrirConexionAsync(CancellationToken cancellationToken)
    {
        var connection = new OracleConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static OracleCommand CrearComando(OracleConnection connection, string procedure)
    {
        return new OracleCommand(procedure, connection)
        {
            CommandType = CommandType.StoredProcedure,
            BindByName = true
        };
    }

    private static long ConvertirAInt64(object? value)
    {
        return value switch
        {
            null or DBNull => 0L,
            OracleDecimal oracleDecimal => oracleDecimal.ToInt64(),
            decimal decimalValue => (long)decimalValue,
            IConvertible convertible => convertible.ToInt64(CultureInfo.InvariantCulture),
            _ => Convert.ToInt64(value, CultureInfo.InvariantCulture)
        };
    }

    private static string? LeerStringOpcional(DbDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static int LeerInt32(DbDataReader reader, string column)
    {
        return Convert.ToInt32(reader.GetValue(reader.GetOrdinal(column)), CultureInfo.InvariantCulture);
    }

    private static long LeerInt64(DbDataReader reader, string column)
    {
        return Convert.ToInt64(reader.GetValue(reader.GetOrdinal(column)), CultureInfo.InvariantCulture);
    }
}
