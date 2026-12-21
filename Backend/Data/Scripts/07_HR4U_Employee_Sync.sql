/* =====================================================================================================
   07_HR4U_Employee_Sync.sql
   For the MSSQL copy of HR4U employee master (same structure as MySQL nintex_workflow.employee_master).

   Set the 5 names below (must match appsettings.json -> EmployeeMaster: MirrorTable, Columns.EmployeeCode,
   Columns.Email, SyncDateColumn), then run the whole script once. Safe to run again.

   It adds to YOUR table:
     1. @SyncCol  DATETIME NOT NULL DEFAULT GETDATE()   -> default update date; the API sets it to GETDATE()
                                                           again whenever a synced row actually changes.
     2. indexes on the employee code and e-mail columns (if missing).
     3. trigger TR_<table>_NFA_MAIL (AFTER UPDATE): when the e-mail of an employee changes,
        NFA_USER_MASTER.NUM_USER_MAIL is updated for NUM_USER_CODE = employee code.
   ===================================================================================================== */
SET NOCOUNT ON;

DECLARE @Schema  SYSNAME = N'dbo';
DECLARE @Table   SYSNAME = N'employee_master';   -- MSSQL copy of nintex_workflow.employee_master
DECLARE @CodeCol SYSNAME = N'emp_code';          -- employee code column (= NFA_USER_MASTER.NUM_USER_CODE)
DECLARE @MailCol SYSNAME = N'email';             -- e-mail column
DECLARE @SyncCol SYSNAME = N'NFA_SYNC_ON';       -- default update date column (added if missing)

DECLARE @Full NVARCHAR(300) = QUOTENAME(@Schema) + N'.' + QUOTENAME(@Table);
DECLARE @sql  NVARCHAR(MAX);

IF OBJECT_ID(@Full, N'U') IS NULL
BEGIN RAISERROR(N'Table %s not found.', 16, 1, @Full); RETURN; END
IF COL_LENGTH(@Full, @CodeCol) IS NULL
BEGIN RAISERROR(N'Column %s not found in %s.', 16, 1, @CodeCol, @Full); RETURN; END
IF COL_LENGTH(@Full, @MailCol) IS NULL
BEGIN RAISERROR(N'Column %s not found in %s.', 16, 1, @MailCol, @Full); RETURN; END

/* 1. Default update date */
IF COL_LENGTH(@Full, @SyncCol) IS NULL
BEGIN
    SET @sql = N'ALTER TABLE ' + @Full + N' ADD ' + QUOTENAME(@SyncCol) + N' DATETIME NOT NULL CONSTRAINT '
             + QUOTENAME(N'DF_' + @Table + N'_' + @SyncCol) + N' DEFAULT (GETDATE());';
    EXEC sys.sp_executesql @sql;
    PRINT N'Added column ' + @SyncCol + N' DEFAULT GETDATE()';
END

/* 2. Indexes used by the sync (employee code) and by search / login checks (e-mail) */
IF NOT EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
               WHERE ic.object_id = OBJECT_ID(@Full) AND ic.key_ordinal = 1 AND c.name = @CodeCol)
BEGIN
    SET @sql = N'CREATE INDEX ' + QUOTENAME(N'IX_' + @Table + N'_NFA_CODE') + N' ON ' + @Full + N' (' + QUOTENAME(@CodeCol) + N');';
    EXEC sys.sp_executesql @sql;
END
IF NOT EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
               WHERE ic.object_id = OBJECT_ID(@Full) AND ic.key_ordinal = 1 AND c.name = @MailCol)
   AND COLUMNPROPERTY(OBJECT_ID(@Full), @MailCol, 'Precision') BETWEEN 1 AND 450   -- not (n)varchar(max)
BEGIN
    SET @sql = N'CREATE INDEX ' + QUOTENAME(N'IX_' + @Table + N'_NFA_MAIL') + N' ON ' + @Full + N' (' + QUOTENAME(@MailCol) + N');';
    EXEC sys.sp_executesql @sql;
END

/* 3. Trigger: e-mail changed -> NFA_USER_MASTER.NUM_USER_MAIL */
DECLARE @C NVARCHAR(300) = QUOTENAME(@CodeCol), @M NVARCHAR(300) = QUOTENAME(@MailCol);
SET @sql = N'
CREATE OR ALTER TRIGGER ' + QUOTENAME(@Schema) + N'.' + QUOTENAME(N'TR_' + @Table + N'_NFA_MAIL') + N'
ON ' + @Full + N'
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT UPDATE(' + @M + N') RETURN;

    ;WITH CHG AS
    (
        SELECT TRY_CONVERT(BIGINT, i.' + @C + N') AS EMP_NUM,
               LTRIM(RTRIM(CONVERT(NVARCHAR(200), i.' + @M + N'))) AS NEW_MAIL
        FROM inserted i
        JOIN deleted d ON d.' + @C + N' = i.' + @C + N'
        WHERE ISNULL(LTRIM(RTRIM(CONVERT(NVARCHAR(200), d.' + @M + N'))), N'''')
           <> ISNULL(LTRIM(RTRIM(CONVERT(NVARCHAR(200), i.' + @M + N'))), N'''')
    )
    UPDATE U
       SET U.NUM_USER_MAIL = C.NEW_MAIL,
           U.CH_DATE       = GETDATE(),
           U.CH_USER       = ''HR4U-SYNC''
      FROM dbo.NFA_USER_MASTER U
      JOIN CHG C ON U.NUM_USER_CODE = C.EMP_NUM
     WHERE C.EMP_NUM IS NOT NULL
       AND NULLIF(C.NEW_MAIL, N'''') IS NOT NULL
       AND ISNULL(U.NUM_USER_MAIL, N'''') <> C.NEW_MAIL
       -- never create a duplicate e-mail in NFA_USER_MASTER
       AND NOT EXISTS (SELECT 1 FROM dbo.NFA_USER_MASTER X WHERE X.NUM_USER_MAIL = C.NEW_MAIL AND X.NUM_USER_ID <> U.NUM_USER_ID);
END';
EXEC sys.sp_executesql @sql;
PRINT N'Trigger TR_' + @Table + N'_NFA_MAIL created / updated on ' + @Full;
GO

/* If the earlier (v2) script was run, its objects are no longer used – remove them:
IF OBJECT_ID(N'dbo.TR_NFA_HR4U_EMPLOYEE_MAIL', N'TR') IS NOT NULL DROP TRIGGER dbo.TR_NFA_HR4U_EMPLOYEE_MAIL;
IF OBJECT_ID(N'dbo.NFA_HR4U_EMPLOYEE', N'U') IS NOT NULL DROP TABLE dbo.NFA_HR4U_EMPLOYEE;
*/

/* Optional check after the first sync – NFA users whose e-mail differs from HR4U
   (the trigger fixes these only when HR4U changes the row again). Replace the names if yours differ:
SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_MAIL, E.email
FROM dbo.NFA_USER_MASTER U JOIN dbo.employee_master E ON TRY_CONVERT(BIGINT, E.emp_code) = U.NUM_USER_CODE
WHERE ISNULL(U.NUM_USER_MAIL,'') <> ISNULL(E.email,'');
*/
