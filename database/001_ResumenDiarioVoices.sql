/*
    Script   : 001_ResumenDiarioVoices.sql   (copia en SCRIPTS-VOICES_API: 50.RESUMEN_DIARIO_VOICES.sql)
    Objetos  : Tabla dbo.ResumenDiarioVoices
               Procedimientos dbo.USP_RESUMEN_DIARIO_GUARDAR_VOICES y dbo.USP_RESUMEN_DIARIO_CONSULTAR_VOICES
    Proposito: Resumen por dia y tipo (Llamadas / SMS) de lo que hay en Voices, lo que guardo el webhook y lo que falta.
               Lo calcula la API (cada madrugada el dia anterior, al arrancar los ultimos 90 dias, al terminar una
               recuperacion y con el boton "Recalcular") para que la pantalla de Recuperar lea cualquier mes rapido.
               FaltantesEsEstimado = 1 mientras no se haya revisado un reporte de ese dia (el numero es un estimado).
    Version  : 15/12/2026.
    Fechas   : En HORA DE MEXICO. Se puede correr varias veces (no borra nada).
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.ResumenDiarioVoices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ResumenDiarioVoices
    (
        Fecha               DATE          NOT NULL,
        Tipo                VARCHAR(10)   NOT NULL CONSTRAINT CK_ResumenDiarioVoices_Tipo CHECK (Tipo IN ('Llamadas', 'SMS')),
        EnVoices            INT           NOT NULL CONSTRAINT CK_ResumenDiarioVoices_EnVoices CHECK (EnVoices >= 0),
        Guardados           INT           NOT NULL CONSTRAINT CK_ResumenDiarioVoices_Guardados CHECK (Guardados >= 0),
        Faltantes           INT           NOT NULL CONSTRAINT CK_ResumenDiarioVoices_Faltantes CHECK (Faltantes >= 0),
        FaltantesEsEstimado BIT           NOT NULL CONSTRAINT DF_ResumenDiarioVoices_Estimado DEFAULT (1),
        FechaCalculo        DATETIME2(0)  NOT NULL,
        CalculadoPor        NVARCHAR(50)  NOT NULL
    );
    -- Un renglon por dia y tipo
    CREATE UNIQUE CLUSTERED INDEX UX_ResumenDiarioVoices_Fecha_Tipo ON dbo.ResumenDiarioVoices (Fecha, Tipo);
    PRINT N'Tabla dbo.ResumenDiarioVoices creada.';
END
ELSE
    PRINT N'dbo.ResumenDiarioVoices ya existia (no se toca).';
GO

/* Guarda (o actualiza) el resumen de un dia y tipo */
CREATE OR ALTER PROCEDURE dbo.USP_RESUMEN_DIARIO_GUARDAR_VOICES
    @Fecha               DATE,
    @Tipo                VARCHAR(10),
    @EnVoices            INT,
    @Guardados           INT,
    @Faltantes           INT,
    @FaltantesEsEstimado BIT,
    @CalculadoPor        NVARCHAR(50)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Ahora DATETIME2(0) = CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Central Standard Time (Mexico)' AS DATETIME2(0));

    IF @Fecha IS NULL OR @Tipo NOT IN ('Llamadas', 'SMS')
        THROW 50001, N'Fecha o tipo invalido.', 1;
    IF @Fecha >= CAST(@Ahora AS DATE)
        THROW 50002, N'Solo se resumen dias que ya terminaron (hoy lo sigue guardando el webhook).', 1;
    IF @EnVoices < 0 OR @Guardados < 0 OR @Faltantes < 0
        THROW 50003, N'Los totales no pueden ser negativos.', 1;

    BEGIN TRAN;
        UPDATE dbo.ResumenDiarioVoices WITH (UPDLOCK, SERIALIZABLE)
           SET EnVoices = @EnVoices, Guardados = @Guardados, Faltantes = @Faltantes,
               FaltantesEsEstimado = @FaltantesEsEstimado, FechaCalculo = @Ahora, CalculadoPor = LEFT(@CalculadoPor, 50)
         WHERE Fecha = @Fecha AND Tipo = @Tipo;

        IF @@ROWCOUNT = 0
            INSERT INTO dbo.ResumenDiarioVoices (Fecha, Tipo, EnVoices, Guardados, Faltantes, FaltantesEsEstimado, FechaCalculo, CalculadoPor)
            VALUES (@Fecha, @Tipo, @EnVoices, @Guardados, @Faltantes, @FaltantesEsEstimado, @Ahora, LEFT(@CalculadoPor, 50));
    COMMIT;
END
GO

/* Resumen de un rango de dias (un mes de la pantalla o los ultimos 90 dias del proceso). @Tipo NULL = los dos. */
CREATE OR ALTER PROCEDURE dbo.USP_RESUMEN_DIARIO_CONSULTAR_VOICES
    @Desde DATE,
    @Hasta DATE,
    @Tipo  VARCHAR(10) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    IF @Desde IS NULL OR @Hasta IS NULL OR @Hasta < @Desde OR DATEDIFF(DAY, @Desde, @Hasta) > 120
        THROW 50001, N'Rango de fechas invalido (maximo 120 dias).', 1;
    IF @Tipo IS NOT NULL AND @Tipo NOT IN ('Llamadas', 'SMS')
        THROW 50002, N'Tipo invalido.', 1;

    SELECT Fecha, Tipo, EnVoices, Guardados, Faltantes, FaltantesEsEstimado, FechaCalculo, CalculadoPor
      FROM dbo.ResumenDiarioVoices
     WHERE Fecha >= @Desde AND Fecha <= @Hasta
       AND (@Tipo IS NULL OR Tipo = @Tipo)
     ORDER BY Fecha, Tipo;
END
GO

IF DATABASE_PRINCIPAL_ID(N'ROL_VOICES_APP') IS NOT NULL
BEGIN
    GRANT EXECUTE ON dbo.USP_RESUMEN_DIARIO_GUARDAR_VOICES TO ROL_VOICES_APP;
    GRANT EXECUTE ON dbo.USP_RESUMEN_DIARIO_CONSULTAR_VOICES TO ROL_VOICES_APP;
END
GO
