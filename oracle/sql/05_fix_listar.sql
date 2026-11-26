-- =============================================================================
-- 05_fix_listar.sql
-- Corrección del problema de rendimiento de SP_LISTAR y soporte de paginación.
--
-- Diagnóstico del SELECT original:
--   1) FN_TOTAL_POR_CODIGO(d.CODIGO) se evaluaba una vez por fila (100.000
--      llamadas PL/SQL, con cambio de contexto SQL<->PL/SQL y un COUNT por
--      fila). Era el costo dominante.
--   2) ORDER BY TO_CHAR(FECHARECEPCION, 'YYYYMMDDHH24MISSFF6') aplicaba una
--      función a cada fila, impidiendo usar un índice por fecha y ordenando
--      cadenas en lugar de TIMESTAMP.
--   3) UPPER(TRIM(d.CODIGO)) en el WHERE anulaba el índice UX_DATOS_COD_SEC
--      cuando se filtraba por código.
--
-- Corrección:
--   - TOTAL_CODIGO con COUNT(*) OVER (PARTITION BY CODIGO): un solo recorrido.
--   - ORDER BY FECHARECEPCION DESC, ID DESC: sin conversión y con desempate
--     estable para paginar.
--   - Se preserva el predicado original UPPER(TRIM(d.CODIGO)) = UPPER(TRIM(p_codigo))
--     junto con el índice basado en funciones IX_DATOS_CODIGO_NORM.
--   - SP_LISTAR_PAGINADO calcula TOTAL_CODIGO solo para las filas de la página.
--
-- El script es idempotente: puede ejecutarse varias veces sin error.
-- =============================================================================

CREATE OR REPLACE PACKAGE PKG_DATOS AS

    -- Código de error de aplicación cuando el ID solicitado no existe.
    C_ERR_NO_EXISTE CONSTANT PLS_INTEGER := -20001;

    /**
     * Inserta un dato. El ID se toma de SEQ_DATOS y se devuelve en p_id.
     * Si CODIGO + SECUENCIA ya existen, Oracle lanza ORA-00001.
     */
    PROCEDURE SP_INSERTAR (
        p_codigo          IN  DATOS.CODIGO%TYPE,
        p_secuencia       IN  DATOS.SECUENCIA%TYPE,
        p_fecha_recepcion IN  DATOS.FECHARECEPCION%TYPE,
        p_peso            IN  DATOS.PESO%TYPE,
        p_descripcion     IN  DATOS.DESCRIPCION%TYPE DEFAULT NULL,
        p_id              OUT DATOS.ID%TYPE
    );

    /**
     * Devuelve el dato con el ID indicado.
     * Si no existe, el cursor no trae filas.
     */
    PROCEDURE SP_OBTENER (
        p_id     IN  DATOS.ID%TYPE,
        p_cursor OUT SYS_REFCURSOR
    );

    /**
     * Lista TODOS los datos, del más reciente al más antiguo, junto con la
     * cantidad de registros que tiene cada código (TOTAL_CODIGO).
     * p_codigo es un filtro opcional (NULL = todos).
     */
    PROCEDURE SP_LISTAR (
        p_codigo IN  DATOS.CODIGO%TYPE DEFAULT NULL,
        p_cursor OUT SYS_REFCURSOR
    );

    /**
     * Lista una página de datos, del más reciente al más antiguo, junto con
     * TOTAL_CODIGO (cantidad de registros del mismo código).
     * Devuelve en p_total la cantidad total de registros que cumplen el filtro.
     * p_codigo es un filtro opcional (NULL = todos).
     */
    PROCEDURE SP_LISTAR_PAGINADO (
        p_codigo IN  DATOS.CODIGO%TYPE DEFAULT NULL,
        p_offset IN  NUMBER,
        p_limit  IN  NUMBER,
        p_total  OUT NUMBER,
        p_cursor OUT SYS_REFCURSOR
    );

    /**
     * Actualiza el dato con el ID indicado.
     * Lanza C_ERR_NO_EXISTE (-20001) si el ID no existe.
     */
    PROCEDURE SP_ACTUALIZAR (
        p_id              IN DATOS.ID%TYPE,
        p_codigo          IN DATOS.CODIGO%TYPE,
        p_secuencia       IN DATOS.SECUENCIA%TYPE,
        p_fecha_recepcion IN DATOS.FECHARECEPCION%TYPE,
        p_peso            IN DATOS.PESO%TYPE,
        p_descripcion     IN DATOS.DESCRIPCION%TYPE
    );

    /**
     * Actualiza únicamente la descripción del dato con el ID indicado.
     * Lanza C_ERR_NO_EXISTE (-20001) si el ID no existe.
     */
    PROCEDURE SP_ACTUALIZAR_DESCRIPCION (
        p_id          IN DATOS.ID%TYPE,
        p_descripcion IN DATOS.DESCRIPCION%TYPE
    );

    /**
     * Elimina el dato con el ID indicado.
     * Lanza C_ERR_NO_EXISTE (-20001) si el ID no existe.
     */
    PROCEDURE SP_ELIMINAR (
        p_id IN DATOS.ID%TYPE
    );

    /**
     * Cantidad de registros que tiene un código.
     */
    FUNCTION FN_TOTAL_POR_CODIGO (
        p_codigo IN DATOS.CODIGO%TYPE
    ) RETURN NUMBER;

END PKG_DATOS;
/

CREATE OR REPLACE PACKAGE BODY PKG_DATOS AS

    PROCEDURE SP_INSERTAR (
        p_codigo          IN  DATOS.CODIGO%TYPE,
        p_secuencia       IN  DATOS.SECUENCIA%TYPE,
        p_fecha_recepcion IN  DATOS.FECHARECEPCION%TYPE,
        p_peso            IN  DATOS.PESO%TYPE,
        p_descripcion     IN  DATOS.DESCRIPCION%TYPE DEFAULT NULL,
        p_id              OUT DATOS.ID%TYPE
    ) IS
    BEGIN
        INSERT INTO DATOS (ID, CODIGO, SECUENCIA, FECHARECEPCION, PESO, DESCRIPCION)
        VALUES (SEQ_DATOS.NEXTVAL, p_codigo, p_secuencia, p_fecha_recepcion, p_peso, p_descripcion)
        RETURNING ID INTO p_id;
    END SP_INSERTAR;


    PROCEDURE SP_OBTENER (
        p_id     IN  DATOS.ID%TYPE,
        p_cursor OUT SYS_REFCURSOR
    ) IS
    BEGIN
        OPEN p_cursor FOR
            SELECT ID, CODIGO, SECUENCIA, FECHARECEPCION, PESO, DESCRIPCION
              FROM DATOS
             WHERE ID = p_id;
    END SP_OBTENER;


    -- Versión corregida: sin llamada PL/SQL por fila y sin TO_CHAR en el ORDER BY.
    -- Preserva la semántica original del filtro (sin distinguir mayúsculas ni espacios).
    PROCEDURE SP_LISTAR (
        p_codigo IN  DATOS.CODIGO%TYPE DEFAULT NULL,
        p_cursor OUT SYS_REFCURSOR
    ) IS
    BEGIN
        OPEN p_cursor FOR
            SELECT d.ID,
                   d.CODIGO,
                   d.SECUENCIA,
                   d.FECHARECEPCION,
                   d.PESO,
                   d.DESCRIPCION,
                   COUNT(*) OVER (PARTITION BY d.CODIGO) AS TOTAL_CODIGO
              FROM DATOS d
             WHERE (p_codigo IS NULL OR UPPER(TRIM(d.CODIGO)) = UPPER(TRIM(p_codigo)))
             ORDER BY d.FECHARECEPCION DESC, d.ID DESC;
    END SP_LISTAR;


    -- Paginación: TOTAL_CODIGO se calcula solo para las filas de la página.
    PROCEDURE SP_LISTAR_PAGINADO (
        p_codigo IN  DATOS.CODIGO%TYPE DEFAULT NULL,
        p_offset IN  NUMBER,
        p_limit  IN  NUMBER,
        p_total  OUT NUMBER,
        p_cursor OUT SYS_REFCURSOR
    ) IS
    BEGIN
        SELECT COUNT(*)
          INTO p_total
          FROM DATOS d
         WHERE (p_codigo IS NULL OR UPPER(TRIM(d.CODIGO)) = UPPER(TRIM(p_codigo)));

        OPEN p_cursor FOR
            WITH pagina AS (
                SELECT d.ID,
                       d.CODIGO,
                       d.SECUENCIA,
                       d.FECHARECEPCION,
                       d.PESO,
                       d.DESCRIPCION
                  FROM DATOS d
                 WHERE (p_codigo IS NULL OR UPPER(TRIM(d.CODIGO)) = UPPER(TRIM(p_codigo)))
                 ORDER BY d.FECHARECEPCION DESC, d.ID DESC
                 OFFSET p_offset ROWS FETCH NEXT p_limit ROWS ONLY
            )
            SELECT p.ID,
                   p.CODIGO,
                   p.SECUENCIA,
                   p.FECHARECEPCION,
                   p.PESO,
                   p.DESCRIPCION,
                   (SELECT COUNT(*) FROM DATOS t WHERE t.CODIGO = p.CODIGO) AS TOTAL_CODIGO
              FROM pagina p
             ORDER BY p.FECHARECEPCION DESC, p.ID DESC;
    END SP_LISTAR_PAGINADO;


    PROCEDURE SP_ACTUALIZAR (
        p_id              IN DATOS.ID%TYPE,
        p_codigo          IN DATOS.CODIGO%TYPE,
        p_secuencia       IN DATOS.SECUENCIA%TYPE,
        p_fecha_recepcion IN DATOS.FECHARECEPCION%TYPE,
        p_peso            IN DATOS.PESO%TYPE,
        p_descripcion     IN DATOS.DESCRIPCION%TYPE
    ) IS
    BEGIN
        UPDATE DATOS
           SET CODIGO         = p_codigo,
               SECUENCIA      = p_secuencia,
               FECHARECEPCION = p_fecha_recepcion,
               PESO           = p_peso,
               DESCRIPCION    = p_descripcion
         WHERE ID = p_id;

        IF SQL%ROWCOUNT = 0 THEN
            RAISE_APPLICATION_ERROR(C_ERR_NO_EXISTE, 'No existe un dato con ID ' || p_id);
        END IF;
    END SP_ACTUALIZAR;


    PROCEDURE SP_ACTUALIZAR_DESCRIPCION (
        p_id          IN DATOS.ID%TYPE,
        p_descripcion IN DATOS.DESCRIPCION%TYPE
    ) IS
    BEGIN
        UPDATE DATOS
           SET DESCRIPCION = p_descripcion
         WHERE ID = p_id;

        IF SQL%ROWCOUNT = 0 THEN
            RAISE_APPLICATION_ERROR(C_ERR_NO_EXISTE, 'No existe un dato con ID ' || p_id);
        END IF;
    END SP_ACTUALIZAR_DESCRIPCION;


    PROCEDURE SP_ELIMINAR (
        p_id IN DATOS.ID%TYPE
    ) IS
    BEGIN
        DELETE FROM DATOS
         WHERE ID = p_id;

        IF SQL%ROWCOUNT = 0 THEN
            RAISE_APPLICATION_ERROR(C_ERR_NO_EXISTE, 'No existe un dato con ID ' || p_id);
        END IF;
    END SP_ELIMINAR;


    FUNCTION FN_TOTAL_POR_CODIGO (
        p_codigo IN DATOS.CODIGO%TYPE
    ) RETURN NUMBER IS
        v_total NUMBER;
    BEGIN
        SELECT COUNT(*)
          INTO v_total
          FROM DATOS
         WHERE CODIGO = p_codigo;

        RETURN v_total;
    END FN_TOTAL_POR_CODIGO;

END PKG_DATOS;
/

-- Índice para que la paginación ordenada por fecha no requiera un sort completo.
DECLARE
    v_count NUMBER;
BEGIN
    SELECT COUNT(*)
      INTO v_count
      FROM USER_INDEXES
     WHERE INDEX_NAME = 'IX_DATOS_FECHA_ID';

    IF v_count = 0 THEN
        EXECUTE IMMEDIATE 'CREATE INDEX IX_DATOS_FECHA_ID ON DATOS (FECHARECEPCION DESC, ID DESC)';
    END IF;

    SELECT COUNT(*)
      INTO v_count
      FROM USER_INDEXES
     WHERE INDEX_NAME = 'IX_DATOS_CODIGO_NORM';

    IF v_count = 0 THEN
        EXECUTE IMMEDIATE 'CREATE INDEX IX_DATOS_CODIGO_NORM ON DATOS (UPPER(TRIM(CODIGO)))';
    END IF;
END;
/

-- Estadísticas actualizadas para el nuevo índice y la tabla.
BEGIN
    DBMS_STATS.GATHER_TABLE_STATS(ownname => USER, tabname => 'DATOS', cascade => TRUE);
END;
/
