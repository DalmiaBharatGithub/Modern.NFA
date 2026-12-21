/* =====================================================================================================
   11_Flags_Standardisation.sql
   Module 1.2 – Yes / Active = 1, No / Inactive = 2 (the legacy .aspx application is retired).

   Converted (any value other than 1, including NULL and 0 -> 2):
     NFA_USER_AUTHORISATION.NUA_ACCESS       1 = granted, 2 = denied   (all access types)
     NFA_ROUTING.NR_ACTIVE                   1 = active,  2 = inactive
     NFA_USER_MASTER.NUM_USER_ACTIVE, NUM_SME_INITIATOR, NUM_SME_FLAG, NUM_UNIT_UNIVERSAL_APVR, NUM_UNIVERSAL_APVR
   Not converted (they are statuses, not Yes/No flags): NFA_ACTION_FLAG, NCR_ACTIVE, NA_TEMP_FLAG, NCM_SENT_FLAG,
   NR_BUDGET_FLAG (1 budgeted / 2 non-budgeted / 3 not applied).

   Before converting, every changed row is copied to a backup table NFA_FLAGS_BACKUP_<yyyymmdd>.
   Review section 3 of 09_PreCheck_Schema_Report.sql first: database procedures that test these columns with
   "= 0" / "> 0" must be changed to "= 2" / "= 1". The API already uses "= 1".

   CHECK constraints (value IN (1, 2)) are added only when @AddConstraints = 1. Leave it 0 until the procedures
   listed by the pre-check have been reviewed, otherwise a procedure that still writes 0 would start failing.
   ===================================================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @AddConstraints BIT = 0;

DECLARE @Backup SYSNAME = N'NFA_FLAGS_BACKUP_' + CONVERT(CHAR(8), GETDATE(), 112);
DECLARE @sql NVARCHAR(MAX);

IF OBJECT_ID(N'dbo.' + @Backup, N'U') IS NULL
BEGIN
    SET @sql = N'CREATE TABLE dbo.' + QUOTENAME(@Backup) + N' (BK_TABLE SYSNAME NOT NULL, BK_KEY NVARCHAR(400) NOT NULL, BK_COLUMN SYSNAME NOT NULL, BK_OLD_VALUE INT NULL, BK_DATE DATETIME NOT NULL DEFAULT GETDATE());';
    EXEC sys.sp_executesql @sql;
END

BEGIN TRAN;

/* ---- NFA_USER_AUTHORISATION.NUA_ACCESS ---- */
SET @sql = N'INSERT INTO dbo.' + QUOTENAME(@Backup) + N' (BK_TABLE, BK_KEY, BK_COLUMN, BK_OLD_VALUE)
SELECT ''NFA_USER_AUTHORISATION'', CONCAT(NUA_USER_ID, ''|'', NUA_FORM_ID, ''|'', NUA_ACCESS_TYPE), ''NUA_ACCESS'', NUA_ACCESS
FROM dbo.NFA_USER_AUTHORISATION WHERE NUA_ACCESS IS NULL OR NUA_ACCESS NOT IN (1, 2);';
EXEC sys.sp_executesql @sql;
UPDATE dbo.NFA_USER_AUTHORISATION SET NUA_ACCESS = 2 WHERE NUA_ACCESS IS NULL OR NUA_ACCESS NOT IN (1, 2);
PRINT CONCAT('NUA_ACCESS -> 2: ', @@ROWCOUNT);

/* ---- NFA_ROUTING.NR_ACTIVE ---- */
SET @sql = N'INSERT INTO dbo.' + QUOTENAME(@Backup) + N' (BK_TABLE, BK_KEY, BK_COLUMN, BK_OLD_VALUE)
SELECT ''NFA_ROUTING'', CONCAT(NR_CODE, ''|'', NR_LEVEL, ''|'', NR_APPROVER_ID, ''|'', CONVERT(VARCHAR(23), NR_CR_DATE, 121)), ''NR_ACTIVE'', NR_ACTIVE
FROM dbo.NFA_ROUTING WHERE NR_ACTIVE IS NULL OR NR_ACTIVE NOT IN (1, 2);';
EXEC sys.sp_executesql @sql;
UPDATE dbo.NFA_ROUTING SET NR_ACTIVE = 2 WHERE NR_ACTIVE IS NULL OR NR_ACTIVE NOT IN (1, 2);
PRINT CONCAT('NR_ACTIVE -> 2: ', @@ROWCOUNT);

/* ---- NFA_USER_MASTER Yes/No columns ---- */
DECLARE @col SYSNAME;
DECLARE c CURSOR LOCAL FAST_FORWARD FOR
    SELECT v.c FROM (VALUES ('NUM_USER_ACTIVE'), ('NUM_SME_INITIATOR'), ('NUM_SME_FLAG'), ('NUM_UNIT_UNIVERSAL_APVR'), ('NUM_UNIVERSAL_APVR')) v (c)
    WHERE COL_LENGTH('dbo.NFA_USER_MASTER', v.c) IS NOT NULL;
OPEN c;
FETCH NEXT FROM c INTO @col;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @sql = N'INSERT INTO dbo.' + QUOTENAME(@Backup) + N' (BK_TABLE, BK_KEY, BK_COLUMN, BK_OLD_VALUE)
SELECT ''NFA_USER_MASTER'', CAST(NUM_USER_ID AS NVARCHAR(40)), @c, ' + QUOTENAME(@col) + N' FROM dbo.NFA_USER_MASTER WHERE ' + QUOTENAME(@col) + N' IS NULL OR ' + QUOTENAME(@col) + N' NOT IN (1, 2);
UPDATE dbo.NFA_USER_MASTER SET ' + QUOTENAME(@col) + N' = 2 WHERE ' + QUOTENAME(@col) + N' IS NULL OR ' + QUOTENAME(@col) + N' NOT IN (1, 2);
PRINT CONCAT(@c, '' -> 2: '', @@ROWCOUNT);';
    EXEC sys.sp_executesql @sql, N'@c SYSNAME', @c = @col;
    FETCH NEXT FROM c INTO @col;
END
CLOSE c; DEALLOCATE c;

COMMIT;
PRINT 'Backup of changed values: dbo.' + @Backup;

/* ---- Optional CHECK constraints ---- */
IF @AddConstraints = 1
BEGIN
    IF OBJECT_ID('dbo.CK_NUA_ACCESS_12', 'C') IS NULL
        ALTER TABLE dbo.NFA_USER_AUTHORISATION WITH CHECK ADD CONSTRAINT CK_NUA_ACCESS_12 CHECK (NUA_ACCESS IN (1, 2));
    IF OBJECT_ID('dbo.CK_NR_ACTIVE_12', 'C') IS NULL
        ALTER TABLE dbo.NFA_ROUTING WITH CHECK ADD CONSTRAINT CK_NR_ACTIVE_12 CHECK (NR_ACTIVE IN (1, 2));
    IF OBJECT_ID('dbo.CK_NUM_FLAGS_12', 'C') IS NULL
        ALTER TABLE dbo.NFA_USER_MASTER WITH CHECK ADD CONSTRAINT CK_NUM_FLAGS_12 CHECK (
            NUM_USER_ACTIVE IN (1, 2) AND ISNULL(NUM_SME_INITIATOR, 2) IN (1, 2) AND ISNULL(NUM_SME_FLAG, 2) IN (1, 2)
            AND ISNULL(NUM_UNIT_UNIVERSAL_APVR, 2) IN (1, 2) AND ISNULL(NUM_UNIVERSAL_APVR, 2) IN (1, 2));
    PRINT 'CHECK constraints added.';
END
ELSE PRINT 'CHECK constraints NOT added (@AddConstraints = 0).';
GO
