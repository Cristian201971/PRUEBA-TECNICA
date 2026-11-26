# API Datos — Prueba técnica Backend .NET

API REST en **.NET 8** sobre **Oracle** (a través del package `PKG_DATOS`, usando **ADO.NET** con `Oracle.ManagedDataAccess.Core`) que publica los pesos especiales en **RabbitMQ**.

## Estructura

```
prueba-tecnica/
├─ src/DatosApi/                 API ASP.NET Core (net8.0)
│  ├─ Controllers/               DatosController
│  ├─ Contracts/                 DTOs, validaciones y paginación
│  ├─ Data/                      Repositorio ADO.NET sobre PKG_DATOS
│  ├─ Messaging/                 Publicador RabbitMQ + regla de umbral
│  ├─ Errors/                    ProblemDetails y excepciones de dominio
│  └─ Options/                   Configuración Oracle y RabbitMQ
├─ tests/DatosApi.Tests/         Tests xUnit (19)
├─ oracle/sql/05_fix_listar.sql  Corrección SQL (SP_LISTAR + paginación)
├─ Dockerfile                    Imagen de la API (extra opcional)
└─ README.md
```

## Requisitos

- Docker con al menos 4 GB de RAM.
- .NET 8 SDK.

## 1. Levantar el entorno

```bash
docker compose up -d
docker compose ps          # esperar a que ambos servicios estén "healthy"
powershell -ExecutionPolicy Bypass -File .\scripts\verificar.ps1
```

La corrección SQL (`oracle/sql/05_fix_listar.sql`) se aplica automáticamente en el **primer arranque** porque `oracle/init/01_crear_objetos.sh` la ejecuta después de `04_seed.sql`.

Si el volumen de Oracle **ya existía** antes de aplicar la corrección, ejecútala manualmente:

```powershell
$sql = Get-Content -Raw .\oracle\sql\05_fix_listar.sql
"SET ECHO OFF FEEDBACK ON SERVEROUTPUT ON`nWHENEVER SQLERROR EXIT FAILURE`n$sql`nEXIT`n" |
  docker exec -i prueba-oracle sh -c 'tr -d ''\015'' | sqlplus -s -L prueba/prueba@//localhost/FREEPDB1'
```

El script es idempotente: puede ejecutarse varias veces sin error.

## 2. Ejecutar la API

Desde la **raíz del repositorio** (donde está este README):

```bash
dotnet run --project src/DatosApi
```

También puedes usar los scripts incluidos, que hacen lo mismo:

```powershell
.\run.ps1
```

```bat
run.cmd
```

```bash
./run.sh
```

O entrar a la carpeta del proyecto y ejecutar `dotnet run`:

```bash
cd src/DatosApi
dotnet run
```

> **Importante:** `dotnet run` a secas en la raíz **no** funciona porque en la raíz hay una solución (`PruebaTecnica.sln`) pero no un archivo `.csproj`. Hay que indicar `--project src/DatosApi` o entrar a `src/DatosApi`.

Queda escuchando en **http://localhost:5080** (perfil `http` de `launchSettings.json`).

| Recurso | URL |
|---|---|
| Documento OpenAPI (JSON) | http://localhost:5080/swagger/v1/swagger.json |
| Interfaz Swagger UI | http://localhost:5080/swagger |

La conexión se configura en `src/DatosApi/appsettings.json` y puede sobrescribirse con variables de entorno:

- `Oracle__ConnectionString` — por defecto `User Id=prueba;Password=prueba;Data Source=localhost:1521/FREEPDB1`
- `RabbitMq__HostName`, `RabbitMq__Port`, `RabbitMq__UserName`, `RabbitMq__Password`, `RabbitMq__VirtualHost`, `RabbitMq__QueueName`

## 3. Endpoints

| Método | Ruta | Éxito | Errores documentados |
|---|---|---|---|
| `GET` | `/api/datos?page=1` | `200` página de 20 registros | `400`, `500` |
| `GET` | `/api/datos/{id}` | `200` | `404`, `500` |
| `POST` | `/api/datos` | `201` + `Location` + `id` | `400`, `409`, `500` |
| `PUT` | `/api/datos/{id}` | `200` | `400`, `404`, `500` |
| `DELETE` | `/api/datos/{id}` | `204` | `404`, `500` |

Los errores se devuelven como `ProblemDetails` (RFC 9457); los de validación como `ValidationProblemDetails`.

### Ejemplos

Listado paginado (20 fijos por página):

```bash
curl "http://localhost:5080/api/datos?page=1"
```

```json
{
  "items": [
    {
      "id": 100123,
      "codigo": "COD-05000",
      "secuencia": 20,
      "fechaRecepcion": "2026-10-31T23:59:59.123456",
      "peso": 150.25,
      "descripcion": "Pedido urgente para Concepción (lote 100000)",
      "totalCodigo": 20
    }
  ],
  "pagina": 1,
  "tamanoPagina": 20,
  "totalRegistros": 100000,
  "totalPaginas": 5000
}
```

Crear un dato (si `peso > 100.64` se publica el ID en `pesos_especiales`):

```bash
curl -X POST "http://localhost:5080/api/datos" \
  -H "Content-Type: application/json" \
  -d '{"codigo":"COD-99999","secuencia":1,"fechaRecepcion":"2026-11-26T10:00:00","peso":100.65,"descripcion":"Prueba"}'
```

Actualizar solo la descripción (cualquier otro campo devuelve `400` y no llega a la BD):

```bash
curl -X PUT "http://localhost:5080/api/datos/100123" \
  -H "Content-Type: application/json" \
  -d '{"descripcion":"Recepción verificada"}'
```

Eliminar:

```bash
curl -X DELETE "http://localhost:5080/api/datos/100123"
```

## 4. Diagnóstico y corrección del rendimiento

El `SELECT` original de `SP_LISTAR` tenía tres problemas:

1. **Llamada PL/SQL por fila.** `FN_TOTAL_POR_CODIGO(d.CODIGO)` se ejecutaba una vez por cada registro. Con 100.000 filas eran 100.000 cambios de contexto SQL↔PL/SQL y 100.000 `COUNT` independientes. Este era el costo dominante.
2. **`ORDER BY TO_CHAR(FECHARECEPCION, 'YYYYMMDDHH24MISSFF6')`.** Convertir cada `TIMESTAMP` a cadena obliga a calcular la función fila a fila, impide aprovechar un índice por fecha y ordena cadenas (más CPU y memoria) en lugar de valores `TIMESTAMP`.
3. **`UPPER(TRIM(d.CODIGO))` en el `WHERE`.** Envolver la columna en funciones inutiliza el índice `UX_DATOS_COD_SEC` cuando se filtra por código.

**Corrección** (`oracle/sql/05_fix_listar.sql`):

- `TOTAL_CODIGO` se calcula con `COUNT(*) OVER (PARTITION BY d.CODIGO)`: un único recorrido, sin llamadas PL/SQL.
- Se ordena directamente por `d.FECHARECEPCION DESC, d.ID DESC`. El `ID` como desempate hace la paginación determinista.
- El predicado usa `d.CODIGO = UPPER(TRIM(p_codigo))`, dejando la columna libre para usar el índice.
- Se añadió `SP_LISTAR_PAGINADO`, que pagina con `OFFSET ... FETCH NEXT` y calcula `TOTAL_CODIGO` **solo para las 20 filas de la página** mediante una subconsulta sobre el índice de `CODIGO`.
- Se creó el índice `IX_DATOS_FECHA_ID (FECHARECEPCION DESC, ID DESC)` para evitar el sort completo al paginar.

Verificación rápida del `SP_LISTAR` corregido recorriendo las 100.000 filas: **~250 ms** en el contenedor entregado.

## 5. Decisiones de diseño

- **Listado paginado:** el endpoint recibe **solo `page`** (según el enunciado) y devuelve 20 registros fijos. `totalRegistros` y `totalPaginas` se calculan en el procedimiento y en la API. Si se pide una página posterior a la última, se devuelve `200` con `items: []` y metadatos correctos.
- **Actualización restringida:** `PUT /api/datos/{id}` acepta únicamente `descripcion`. Se configura `JsonUnmappedMemberHandling.Disallow`, por lo que enviar `codigo`, `peso`, etc. produce `400` antes de tocar la base. La actualización usa `SP_ACTUALIZAR_DESCRIPCION`, atómica y limitada a esa columna. `null` o cadena vacía borran la descripción.
- **Duplicados:** si `CODIGO + SECUENCIA` ya existe, Oracle lanza `ORA-00001` y la API responde `409 Conflict`.
- **No encontrado:** el package lanza `-20001`; el repositorio lo traduce y la API responde `404`.
- **RabbitMQ no disponible:** la publicación es *best-effort* y ocurre **después** de guardar. Si el broker no responde, se registra el error en el log y la API responde `201` igualmente, porque el dato ya está persistido en Oracle. Se publica solo en creaciones (no en actualizaciones) y solo si `peso > 100.64` (estrictamente). El mensaje es persistente, `content_type application/json` y cuerpo `{"id": N}`.
- **Formato de errores:** `ProblemDetails`/`ValidationProblemDetails` para todos los errores, incluidos los `500`.
- **Secuencias:** los saltos de `SEQ_DATOS` son normales y no se corrigen.
- **Zona horaria:** `FECHARECEPCION` se guarda tal cual llega (Oracle `TIMESTAMP` sin zona horaria).

## 6. Tests

```bash
dotnet test
```

Incluye tests de la regla de umbral (`100.64` exacto **no** publica, `100.6401` sí), validaciones del DTO de creación y cálculo de páginas.

## 7. Docker (extra)

```bash
docker build -t datos-api .
docker run --rm -p 5081:8080 \
  -e Oracle__ConnectionString="User Id=prueba;Password=prueba;Data Source=host.docker.internal:1521/FREEPDB1" \
  -e RabbitMq__HostName=host.docker.internal \
  datos-api
```

Desde un contenedor, Oracle y RabbitMQ del host se alcanzan con `host.docker.internal` (Docker Desktop).

## 8. Pendientes y mejoras

- **Outbox** para garantizar la publicación en RabbitMQ ante caídas (hoy es best-effort).
- **Tests de integración** contra Oracle/RabbitMQ reales (los actuales son unitarios).
- **Paginación por keyset** para páginas muy profundas: `OFFSET` grande recorre filas descartadas.
- Autenticación/autorización y *rate limiting*, fuera del alcance de la prueba.
