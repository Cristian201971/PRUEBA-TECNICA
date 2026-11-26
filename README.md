# API Datos — Prueba técnica Backend .NET

API REST en **.NET 8** sobre **Oracle** (a través del package `PKG_DATOS`, usando **ADO.NET** con `Oracle.ManagedDataAccess.Core`) que publica los pesos especiales en **RabbitMQ**.

## Estructura

```
prueba-tecnica/
├─ src/DatosApi/                 API ASP.NET Core (net8.0)
│  ├─ Controllers/               DatosController
│  ├─ Contracts/                 DTOs, validaciones Oracle/Unicode y paginación
│  ├─ Data/                      Repositorio ADO.NET sobre PKG_DATOS
│  ├─ Messaging/                 Publicador RabbitMQ (thread-safe + confirms) + política
│  ├─ Errors/                    ProblemDetails (RFC 9457) y excepciones de dominio
│  ├─ OpenApi/                   Filtros OpenAPI (esquema estricto y problem+json)
│  └─ Options/                   Configuración Oracle y RabbitMQ
├─ tests/DatosApi.Tests/         Tests xUnit (unitarios, contrato HTTP e integración)
├─ oracle/sql/05_fix_listar.sql  Corrección SQL (SP_LISTAR + paginación + índices)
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

Si el volumen de Oracle **ya existía** antes de aplicar la corrección, ejecútala directamente desde el archivo montado en el contenedor:

```powershell
"SET ECHO OFF FEEDBACK ON SERVEROUTPUT ON`nWHENEVER SQLERROR EXIT FAILURE`n@/opt/prueba/sql/05_fix_listar.sql`nEXIT`n" |
  docker exec -i prueba-oracle sqlplus -s -L prueba/prueba@//localhost/FREEPDB1
```

El script es idempotente: puede ejecutarse varias veces sin error.

## 2. Ejecutar la API

Desde la **raíz del repositorio** (donde está este README):

```bash
dotnet run --project src/DatosApi
```

También puedes usar los scripts incluidos (`.\run.ps1`, `run.cmd`, `./run.sh`) o entrar a `src/DatosApi` y ejecutar `dotnet run`.

> **Importante:** `dotnet run` a secas en la raíz **no** funciona porque en la raíz hay una solución (`PruebaTecnica.sln`) pero no un archivo `.csproj`.

Queda escuchando en **http://localhost:5080** (perfil `http` de `launchSettings.json`).

| Recurso | URL |
|---|---|
| Documento OpenAPI (JSON) | http://localhost:5080/swagger/v1/swagger.json |
| Interfaz Swagger UI | http://localhost:5080/swagger |

La conexión se configura en `src/DatosApi/appsettings.json` y puede sobrescribirse con variables de entorno:

- `Oracle__ConnectionString` — por defecto `User Id=prueba;Password=prueba;Data Source=localhost:1521/FREEPDB1`
- `RabbitMq__HostName`, `RabbitMq__Port`, `RabbitMq__UserName`, `RabbitMq__Password`, `RabbitMq__VirtualHost`, `RabbitMq__QueueName`

## 3. Endpoints y contrato

| Método | Ruta | Consume | Éxito | Errores documentados (`application/problem+json`) |
|---|---|---|---|---|
| `GET` | `/api/datos?page=1` | — | `200` página de 20 registros | `400`, `500` |
| `GET` | `/api/datos/{id}` | — | `200` | `404`, `500` |
| `POST` | `/api/datos` | `application/json` | `201` + `Location` + `id` | `400`, `409`, `415`, `500` |
| `PUT` | `/api/datos/{id}` | `application/json` | `200` | `400`, `404`, `415`, `500` |
| `DELETE` | `/api/datos/{id}` | — | `204` | `404`, `500` |

Todos los errores (incluidos `404` de rutas inexistentes, `405` con encabezado `Allow`, `415` por tipo de contenido no admitido, errores de validación y `500`) se devuelven en formato `ProblemDetails` / `ValidationProblemDetails` (RFC 9457) con `application/problem+json` y `traceId`.

### Validaciones, rangos y normalizaciones

- **`codigo`:** obligatorio, máximo **32 bytes UTF-8** (la columna en Oracle es `VARCHAR2(32 BYTE)` en `AL32UTF8`). Se aplica `Trim()` antes de medir y almacenar, preservando mayúsculas/minúsculas.
- **`secuencia`:** entero de 32 bits (`Int32`), obligatorio. La combinación `(codigo, secuencia)` es única (`409 Conflict` si ya existe).
- **`fechaRecepcion`:** obligatoria. Se almacena como Oracle `TIMESTAMP(6)` sin zona horaria (precisión de microsegundos). La respuesta `201` consulta el registro almacenado para garantizar consistencia exacta con `GET /api/datos/{id}`.
- **`peso`:** obligatorio, hasta 4 decimales, rango `0` a `999999999999999.9999` (`NUMBER(19,4)`). La restricción `peso >= 0` es una regla explícita de dominio.
- **`descripcion`:** opcional, máximo **320 caracteres Unicode** (`Rune`s, compatible con `VARCHAR2(320 CHAR)` en `AL32UTF8`). Cadenas vacías o de solo espacios se normalizan a `null`.
- **Actualización (`PUT /api/datos/{id}`):**
  - `{}` (propiedad `descripcion` ausente) → `400 Bad Request` (`[JsonRequired]`), no llega a Oracle.
  - `{"descripcion": null}`, `{"descripcion": ""}` o `{"descripcion": "   "}` → borran la descripción (`null`).
  - Cualquier propiedad adicional (p. ej. `peso`, `codigo`) → `400 Bad Request` (`JsonUnmappedMemberHandling.Disallow`), no llega a Oracle.
- **Listado (`GET /api/datos`):** solo admite el parámetro opcional `page` (por defecto `1`, entero ≥ `1`, único). Parámetros adicionales (`pageSize`, etc.) o `page` repetido devuelven `400 Bad Request`.

### Ejemplos

```bash
curl "http://localhost:5080/api/datos?page=1"
```

```bash
curl -X POST "http://localhost:5080/api/datos" \
  -H "Content-Type: application/json" \
  -d '{"codigo":"COD-99999","secuencia":1,"fechaRecepcion":"2026-11-26T10:00:00","peso":100.65,"descripcion":"Prueba"}'
```

```bash
curl -X PUT "http://localhost:5080/api/datos/100123" \
  -H "Content-Type: application/json" \
  -d '{"descripcion":"Recepción verificada"}'
```

```bash
curl -X DELETE "http://localhost:5080/api/datos/100123"
```

## 4. Diagnóstico y corrección del rendimiento

El `SELECT` original de `SP_LISTAR` tenía tres problemas:

1. **Llamada PL/SQL por fila.** `FN_TOTAL_POR_CODIGO(d.CODIGO)` se ejecutaba una vez por cada registro (100.000 cambios de contexto SQL↔PL/SQL y 100.000 `COUNT` independientes). Era el costo dominante.
2. **`ORDER BY TO_CHAR(FECHARECEPCION, 'YYYYMMDDHH24MISSFF6')`.** Convertir cada `TIMESTAMP` a cadena obliga a calcular la función fila a fila, impide aprovechar un índice por fecha y ordena cadenas en lugar de valores `TIMESTAMP`.
3. **`UPPER(TRIM(d.CODIGO))` en el `WHERE`.** Sin índice basado en funciones, impedía indexar el filtro normalizado.

**Corrección** (`oracle/sql/05_fix_listar.sql`):

- `TOTAL_CODIGO` se calcula con `COUNT(*) OVER (PARTITION BY d.CODIGO)` en `SP_LISTAR`: un único recorrido, sin llamadas PL/SQL.
- Se ordena directamente por `d.FECHARECEPCION DESC, d.ID DESC` (el `ID` hace la paginación determinista).
- Se preserva la semántica original del filtro `UPPER(TRIM(d.CODIGO)) = UPPER(TRIM(p_codigo))` junto con el índice basado en funciones `IX_DATOS_CODIGO_NORM`.
- `SP_LISTAR_PAGINADO` pagina con `OFFSET ... FETCH NEXT` y calcula `TOTAL_CODIGO` como conteo global del código exacto **solo para las 20 filas de la página**. Se ejecuta dentro de una transacción `Serializable` para que el `COUNT(*)` total y el cursor lean la misma fotografía.
- Se creó el índice `IX_DATOS_FECHA_ID (FECHARECEPCION DESC, ID DESC)`.

**Mediciones observadas en el contenedor Oracle (100.000 filas, tras calentamiento):**

| Operación | Tiempo medido |
|---|---|
| `SP_LISTAR_PAGINADO` página 1 (20 filas, `total=100000`) | ~13 ms |
| `SP_LISTAR_PAGINADO` página 2500 (`offset=49980`, 20 filas) | ~82 ms |
| `SP_LISTAR` completo (100.000 filas) | ~257 ms |

## 5. Mensajería RabbitMQ

- Se publica **solo al crear** un dato cuando `peso > 100.64` (estrictamente) y **después** de confirmar la transacción en Oracle.
- Mensaje JSON `{"id": N}` con `content_type = application/json` y `DeliveryMode = 2` (persistente).
- El publicador serializa el acceso al canal `IModel` con un `lock`, usa `mandatory: true` y habilita **publisher confirms** (`ConfirmSelect` + `WaitForConfirmsOrDie`).
- **Si RabbitMQ no está disponible o no confirma:** la publicación es *best-effort*; se registra el error en el log y la API responde `201` igualmente porque el dato ya quedó guardado en Oracle. No hay cola *outbox* persistente (ver sección 8).

## 6. Tests

Tests unitarios y de contrato HTTP (sin requerir Oracle ni RabbitMQ):

```bash
dotnet test --filter "Category!=Integration"
```

Tests de integración reales contra Oracle y RabbitMQ (requiere `docker compose up -d` saludable):

```bash
dotnet test --filter "Category=Integration"
```

## 7. Docker (extra)

```bash
docker build -t datos-api .
docker run --rm -p 5081:8080 \
  -e Oracle__ConnectionString="User Id=prueba;Password=prueba;Data Source=host.docker.internal:1521/FREEPDB1" \
  -e RabbitMq__HostName=host.docker.internal \
  datos-api
```

## 8. Pendientes y mejoras

- **Outbox transaccional** para garantizar entrega *at-least-once* en RabbitMQ ante caídas del broker.
- **Paginación por keyset** si se requiriera optimizar páginas muy profundas manteniendo un contrato basado en cursor en lugar de número de página.
- Autenticación/autorización y *rate limiting*, fuera del alcance de la prueba.
