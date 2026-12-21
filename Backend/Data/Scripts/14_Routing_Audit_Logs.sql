/* =====================================================================================================
   14_Routing_Audit_Logs.sql
   Module 7.4 – make sure every change of NFA_ROUTING is written to NFA_ROUTING_LOGS.
     - NFA_ROUTING_LOGS is reused when it exists; created with the NFA_ROUTING columns when it does not.
     - added (nullable, existing log rows untouched): NR_LINE, NRL_ACTION, NRL_LOG_DATE, NRL_LOG_USER, NRL_BATCH
     - trigger TR_NFA_ROUTING_AUDIT (AFTER INSERT, UPDATE, DELETE):
         INSERT -> the new rows (NRL_ACTION = 'INSERT')
         UPDATE -> the rows as they were BEFORE the change ('UPDATE')
         DELETE -> the removed rows ('DELETE')
       All rows of one statement share NRL_BATCH. NRL_LOG_USER = NFA user set by the API (SESSION_CONTEXT 'nfa_user'),
       otherwise the SQL login.
     - Only columns that exist in both tables (same name) are copied.
   If another trigger already writes NFA_ROUTING_LOGS, nothing is created (no double logging) – the screen reads
   the existing log rows as they are. Run after 13. Safe to run more than once.
   ===================================================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DECLARE @sql NVARCHAR(MAX);

IF OBJECT_ID('dbo.NFA_ROUTING_LOGS', 'U') IS NULL
BEGIN
    -- UNION ALL drops the IDENTITY property, so the log table can hold the same row many times
    SELECT TOP (0) * INTO dbo.NFA_ROUTING_LOGS FROM dbo.NFA_ROUTING UNION ALL SELECT TOP (0) * FROM dbo.NFA_ROUTING;
    PRINT 'NFA_ROUTING_LOGS created.';
END

IF COL_LENGTH('dbo.NFA_ROUTING_LOGS', 'NR_LINE') IS NULL        ALTER TABLE dbo.NFA_ROUTING_LOGS ADD NR_LINE INT NULL;
IF COL_LENGTH('dbo.NFA_ROUTING_LOGS', 'NRL_ACTION') IS NULL     ALTER TABLE dbo.NFA_ROUTING_LOGS ADD NRL_ACTION NVARCHAR(10) NULL;
IF COL_LENGTH('dbo.NFA_ROUTING_LOGS', 'NRL_LOG_DATE') IS NULL   ALTER TABLE dbo.NFA_ROUTING_LOGS ADD NRL_LOG_DATE DATETIME2(3) NULL;
IF COL_LENGTH('dbo.NFA_ROUTING_LOGS', 'NRL_LOG_USER') IS NULL   ALTER TABLE dbo.NFA_ROUTING_LOGS ADD NRL_LOG_USER NVARCHAR(128) NULL;
IF COL_LENGTH('dbo.NFA_ROUTING_LOGS', 'NRL_BATCH') IS NULL      ALTER TABLE dbo.NFA_ROUTING_LOGS ADD NRL_BATCH UNIQUEIDENTIFIER NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_NFA_ROUTING_LOGS_CODE' AND object_id = OBJECT_ID('dbo.NFA_ROUTING_LOGS'))
   AND COL_LENGTH('dbo.NFA_ROUTING_LOGS', 'NR_CODE') IS NOT NULL
    CREATE INDEX IX_NFA_ROUTING_LOGS_CODE ON dbo.NFA_ROUTING_LOGS (NR_CODE, NRL_LOG_DATE);
GO

DECLARE @sql NVARCHAR(MAX), @cols NVARCHAR(MAX), @dcols NVARCHAR(MAX), @icols NVARCHAR(MAX);

IF EXISTS (SELECT 1 FROM sys.triggers tr JOIN sys.sql_modules m ON m.object_id = tr.object_id
           WHERE tr.parent_id = OBJECT_ID('dbo.NFA_ROUTING') AND tr.name <> 'TR_NFA_ROUTING_AUDIT'
             AND m.definition LIKE '%NFA_ROUTING_LOGS%')
BEGIN
    PRINT 'An existing trigger already writes NFA_ROUTING_LOGS – TR_NFA_ROUTING_AUDIT not created.';
    RETURN;
END

-- columns present in both tables (log column writable), meta columns excluded
SELECT
    @cols  = STRING_AGG(CONVERT(NVARCHAR(MAX), QUOTENAME(s.name)), ', ') WITHIN GROUP (ORDER BY s.column_id),
    @dcols = STRING_AGG(CONVERT(NVARCHAR(MAX), 'd.' + QUOTENAME(s.name)), ', ') WITHIN GROUP (ORDER BY s.column_id),
    @icols = STRING_AGG(CONVERT(NVARCHAR(MAX), 'i.' + QUOTENAME(s.name)), ', ') WITHIN GROUP (ORDER BY s.column_id)
FROM sys.columns s
JOIN sys.columns l ON l.object_id = OBJECT_ID('dbo.NFA_ROUTING_LOGS') AND l.name = s.name AND l.is_identity = 0 AND l.is_computed = 0
WHERE s.object_id = OBJECT_ID('dbo.NFA_ROUTING') AND s.name NOT LIKE 'NRL[_]%'
  AND TYPE_NAME(l.system_type_id) NOT IN ('timestamp');

IF @cols IS NULL OR @cols NOT LIKE '%[[]NR_CODE]%' OR @cols NOT LIKE '%[[]NR_LEVEL]%'
BEGIN
    PRINT 'NFA_ROUTING_LOGS does not have the NFA_ROUTING column names (NR_CODE, NR_LEVEL, ...) – trigger not created. Send its structure (09_PreCheck section 1).';
    RETURN;
END

SET @sql = N'
CREATE OR ALTER TRIGGER dbo.TR_NFA_ROUTING_AUDIT ON dbo.NFA_ROUTING
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;
    DECLARE @batch UNIQUEIDENTIFIER = NEWID(), @now DATETIME2(3) = SYSDATETIME(),
            @user NVARCHAR(128) = COALESCE(CONVERT(NVARCHAR(128), SESSION_CONTEXT(N''nfa_user'')), ORIGINAL_LOGIN());

    IF EXISTS (SELECT 1 FROM deleted)
        INSERT INTO dbo.NFA_ROUTING_LOGS (' + @cols + N', NRL_ACTION, NRL_LOG_DATE, NRL_LOG_USER, NRL_BATCH)
        SELECT ' + @dcols + N', IIF(EXISTS (SELECT 1 FROM inserted), ''UPDATE'', ''DELETE''), @now, @user, @batch FROM deleted d;
    ELSE
        INSERT INTO dbo.NFA_ROUTING_LOGS (' + @cols + N', NRL_ACTION, NRL_LOG_DATE, NRL_LOG_USER, NRL_BATCH)
        SELECT ' + @icols + N', ''INSERT'', @now, @user, @batch FROM inserted i;
END';
EXEC sys.sp_executesql @sql;
PRINT 'Trigger TR_NFA_ROUTING_AUDIT created / updated.';
GO
