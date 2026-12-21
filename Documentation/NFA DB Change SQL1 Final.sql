SET NOCOUNT ON;

DECLARE @Schema  SYSNAME = N'dbo';
DECLARE @Table   SYSNAME = N'employee_master';   -- MSSQL copy of nintex_workflow.employee_master
DECLARE @CodeCol SYSNAME = N'employee_id';          -- employee code column (= NFA_USER_MASTER.NUM_USER_CODE)
DECLARE @MailCol SYSNAME = N'email_id';             -- e-mail column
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


SET NOCOUNT ON;

IF COL_LENGTH(N'dbo.NFA_USER_MASTER', N'NUM_LINES') IS NULL
    ALTER TABLE dbo.NFA_USER_MASTER ADD NUM_LINES NVARCHAR(200) NULL;

IF COL_LENGTH(N'dbo.NFA_USER_MASTER', N'NUM_RELEASE_STRATEGY_ID') IS NULL
    ALTER TABLE dbo.NFA_USER_MASTER ADD NUM_RELEASE_STRATEGY_ID BIGINT NULL;
GO



/* =====================================================================================================
   09_PreCheck_Schema_Report.sql   (READ-ONLY – changes nothing)
   Run BEFORE scripts 10-14 and keep the output (SSMS: Results to Text / Results to File).
   It shows the parts of the database the application code does not define, so the migration can be checked:
     1. columns of the tables the migration touches
     2. triggers on NFA_ROUTING (routing code generation, existing log writing)
     3. procedures / views / functions / triggers that use the flag columns being standardised (0/1 -> 1/2)
     4. current flag values
     5. NFA_FORMS rows (authorisation screen entries)
     6. duplicate active routing combinations (would block the new unique index)
     7. NFA_ROUTING_LOGS sample
   ===================================================================================================== */
SET NOCOUNT ON;

PRINT '1. Columns';
SELECT t.name AS [table], c.column_id, c.name AS [column], TYPE_NAME(c.user_type_id) AS [type], c.max_length, c.is_nullable, c.is_identity, c.is_computed
FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id
WHERE t.name IN ('NFA_ROUTING','NFA_ROUTING_LOGS','NFA_FORMS','NFA_USER_AUTHORISATION','NFA_DESIGNATION','NFA_USER_TYPE',
                 'NFA_OPERATING_UNITS','NFA_USER_MASTER','NFA_DOCUMENT_SCREEN','NFA_DOCUMENT_TYPE','NFA_BUSINESS','NFA_PR_GROUP')
ORDER BY t.name, c.column_id;

PRINT '2. Triggers on NFA_ROUTING / NFA_ROUTING_LOGS';
SELECT OBJECT_NAME(tr.parent_id) AS [table], tr.name AS [trigger], tr.is_disabled, m.uses_quoted_identifier, m.definition
FROM sys.triggers tr JOIN sys.sql_modules m ON m.object_id = tr.object_id
WHERE tr.parent_id IN (OBJECT_ID('dbo.NFA_ROUTING'), OBJECT_ID('dbo.NFA_ROUTING_LOGS'));

PRINT '3. Database code using the flag columns (check for "= 0", "> 0", "<> 1" on these columns)';
SELECT OBJECT_SCHEMA_NAME(m.object_id) + '.' + OBJECT_NAME(m.object_id) AS [object], o.type_desc, m.uses_quoted_identifier,
       IIF(m.definition LIKE '%NUA_ACCESS%', 'NUA_ACCESS ', '') + IIF(m.definition LIKE '%NR_ACTIVE%', 'NR_ACTIVE ', '') +
       IIF(m.definition LIKE '%NUM_USER_ACTIVE%', 'NUM_USER_ACTIVE ', '') + IIF(m.definition LIKE '%UNIVERSAL_APVR%', 'UNIVERSAL_APVR ', '') +
       IIF(m.definition LIKE '%NUM_SME_%', 'NUM_SME_* ', '') + IIF(m.definition LIKE '%NFA_ROUTING%', 'NFA_ROUTING ', '') AS uses
FROM sys.sql_modules m JOIN sys.objects o ON o.object_id = m.object_id
WHERE m.definition LIKE '%NUA_ACCESS%' OR m.definition LIKE '%NR_ACTIVE%' OR m.definition LIKE '%NUM_USER_ACTIVE%'
   OR m.definition LIKE '%UNIVERSAL_APVR%' OR m.definition LIKE '%NUM_SME_%' OR m.definition LIKE '%NFA_ROUTING%'
ORDER BY 1;

PRINT '4. Current flag values';
SELECT 'NFA_USER_AUTHORISATION.NUA_ACCESS' AS [column], CAST(NUA_ACCESS AS varchar(20)) AS [value], COUNT(*) AS [rows] FROM dbo.NFA_USER_AUTHORISATION GROUP BY NUA_ACCESS
UNION ALL SELECT 'NFA_ROUTING.NR_ACTIVE', CAST(NR_ACTIVE AS varchar(20)), COUNT(*) FROM dbo.NFA_ROUTING GROUP BY NR_ACTIVE
UNION ALL SELECT 'NFA_ROUTING.NR_BUDGET_FLAG', CAST(NR_BUDGET_FLAG AS varchar(20)), COUNT(*) FROM dbo.NFA_ROUTING GROUP BY NR_BUDGET_FLAG
UNION ALL SELECT 'NFA_USER_MASTER.NUM_USER_ACTIVE', CAST(NUM_USER_ACTIVE AS varchar(20)), COUNT(*) FROM dbo.NFA_USER_MASTER GROUP BY NUM_USER_ACTIVE
UNION ALL SELECT 'NFA_USER_MASTER.NUM_SME_INITIATOR', CAST(NUM_SME_INITIATOR AS varchar(20)), COUNT(*) FROM dbo.NFA_USER_MASTER GROUP BY NUM_SME_INITIATOR
UNION ALL SELECT 'NFA_USER_MASTER.NUM_SME_FLAG', CAST(NUM_SME_FLAG AS varchar(20)), COUNT(*) FROM dbo.NFA_USER_MASTER GROUP BY NUM_SME_FLAG
UNION ALL SELECT 'NFA_USER_MASTER.NUM_UNIT_UNIVERSAL_APVR', CAST(NUM_UNIT_UNIVERSAL_APVR AS varchar(20)), COUNT(*) FROM dbo.NFA_USER_MASTER GROUP BY NUM_UNIT_UNIVERSAL_APVR
UNION ALL SELECT 'NFA_USER_MASTER.NUM_UNIVERSAL_APVR', CAST(NUM_UNIVERSAL_APVR AS varchar(20)), COUNT(*) FROM dbo.NFA_USER_MASTER GROUP BY NUM_UNIVERSAL_APVR
UNION ALL SELECT 'NFA_USER_TYPE.NUT_APPROVER_FLAG', CAST(NUT_APPROVER_FLAG AS varchar(20)), COUNT(*) FROM dbo.NFA_USER_TYPE GROUP BY NUT_APPROVER_FLAG
ORDER BY 1, 2;

PRINT '5. NFA_FORMS';
SELECT * FROM dbo.NFA_FORMS ORDER BY NFA_MENU_NAME;

PRINT '6. Duplicate active routing combinations (business, OU, PR group, document type, budget)';
SELECT NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, COUNT(DISTINCT NR_CODE) AS strategies, STRING_AGG(CAST(NR_CODE AS varchar(20)), ',') AS codes
FROM (SELECT DISTINCT NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, NR_CODE FROM dbo.NFA_ROUTING WHERE NR_ACTIVE = 1) x
GROUP BY NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG HAVING COUNT(DISTINCT NR_CODE) > 1;

PRINT '7. NFA_ROUTING_LOGS sample';
IF OBJECT_ID('dbo.NFA_ROUTING_LOGS', 'U') IS NOT NULL
    EXEC ('SELECT TOP (20) * FROM dbo.NFA_ROUTING_LOGS');
ELSE PRINT '   NFA_ROUTING_LOGS does not exist – script 14 will create it.';


/* =====================================================================================================
   10_Masters_Lines_Forms.sql
   Module 1.1 / 2.1 / 2.2 / 2.3 / 4.1
     - NFA_DESIGNATION.ND_ACTIVE            1 = Active, 2 = Inactive (existing rows = Active)
     - NFA_LINE_MASTER                      Line master per Operating Unit, NLM_ACTIVE 1/2
     - NFA_USER_LINES                       a user can have several lines
     - NFA_FORMS.NFA_FORM_ACTIVE            1 = shown on the authorisation screen, 2 = hidden
     - HR (Cement Cons.) / HR (Salary Adv.) hidden from the authorisation screen (rows and grants are kept)
     - Packing Bag and Fuel & Coal as two separate entries
     - Manufacturing (Capex) / (Opex) as two separate entries (form ids mfgCapex / mfgOpex); everyone who has the
       General NFA form today (F1311461518131) gets both, so nobody loses access
     - Master Maintenance form (masters)
   Safe to run more than once. Existing data is kept.
   ===================================================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ---------- Designation active flag ---------- */
IF COL_LENGTH('dbo.NFA_DESIGNATION', 'ND_ACTIVE') IS NULL
    ALTER TABLE dbo.NFA_DESIGNATION ADD ND_ACTIVE INT NOT NULL CONSTRAINT DF_ND_ACTIVE DEFAULT (1)
        CONSTRAINT CK_ND_ACTIVE CHECK (ND_ACTIVE IN (1, 2));
GO

/* ---------- Line master (Line belongs to one OU) ---------- */
IF OBJECT_ID('dbo.NFA_LINE_MASTER', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.NFA_LINE_MASTER
    (
        NLM_CODE    INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_NFA_LINE_MASTER PRIMARY KEY,
        NLM_OU      INT            NOT NULL,
        NLM_DESC    NVARCHAR(150)  NOT NULL,
        NLM_ACTIVE  INT            NOT NULL CONSTRAINT DF_NLM_ACTIVE DEFAULT (1) CONSTRAINT CK_NLM_ACTIVE CHECK (NLM_ACTIVE IN (1, 2)),
        CR_DATE     DATETIME       NOT NULL CONSTRAINT DF_NLM_CR_DATE DEFAULT (GETDATE()),
        CR_USER     NVARCHAR(100)  NULL,
        CH_DATE     DATETIME       NULL,
        CH_USER     NVARCHAR(100)  NULL,
        CONSTRAINT UQ_NFA_LINE_MASTER_OU_DESC UNIQUE (NLM_OU, NLM_DESC)
    );
    -- FK to the OU master when NOU_CODE is a key of NFA_OPERATING_UNITS
    BEGIN TRY
        ALTER TABLE dbo.NFA_LINE_MASTER ADD CONSTRAINT FK_NLM_OU FOREIGN KEY (NLM_OU) REFERENCES dbo.NFA_OPERATING_UNITS (NOU_CODE);
    END TRY
    BEGIN CATCH
        PRINT 'NOTE: FK NFA_LINE_MASTER.NLM_OU -> NFA_OPERATING_UNITS.NOU_CODE not created (' + ERROR_MESSAGE() + '). The API validates the OU.';
    END CATCH
END
GO

/* ---------- User <-> Line (many) ---------- */
IF OBJECT_ID('dbo.NFA_USER_LINES', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.NFA_USER_LINES
    (
        NUL_USER_ID   BIGINT        NOT NULL,
        NUL_LINE_CODE INT           NOT NULL CONSTRAINT FK_NUL_LINE REFERENCES dbo.NFA_LINE_MASTER (NLM_CODE),
        CR_DATE       DATETIME      NOT NULL CONSTRAINT DF_NUL_CR_DATE DEFAULT (GETDATE()),
        CR_USER       NVARCHAR(100) NULL,
        CONSTRAINT PK_NFA_USER_LINES PRIMARY KEY (NUL_USER_ID, NUL_LINE_CODE)
    );
    CREATE INDEX IX_NFA_USER_LINES_LINE ON dbo.NFA_USER_LINES (NUL_LINE_CODE);
END
GO

/* ---------- Authorisation screen entries ---------- */
IF COL_LENGTH('dbo.NFA_FORMS', 'NFA_FORM_ACTIVE') IS NULL
    ALTER TABLE dbo.NFA_FORMS ADD NFA_FORM_ACTIVE INT NOT NULL CONSTRAINT DF_NFA_FORM_ACTIVE DEFAULT (1)
        CONSTRAINT CK_NFA_FORM_ACTIVE CHECK (NFA_FORM_ACTIVE IN (1, 2));
GO

BEGIN TRAN;

-- 2.1 Hide the two HR entries (matched on menu name or description; rows and user grants are kept)
UPDATE dbo.NFA_FORMS SET NFA_FORM_ACTIVE = 2
WHERE NFA_FORM_ACTIVE = 1
  AND (   REPLACE(NFA_MENU_NAME, ' ', '') LIKE '%HR(CementCons%' OR REPLACE(NFA_FORM_DESCRIPTION, ' ', '') LIKE '%HR(CementCons%'
       OR REPLACE(NFA_MENU_NAME, ' ', '') LIKE '%HR(SalaryAdv%'  OR REPLACE(NFA_FORM_DESCRIPTION, ' ', '') LIKE '%HR(SalaryAdv%');
PRINT CONCAT('2.1 HR entries hidden: ', @@ROWCOUNT, ' (0 = names differ – check NFA_FORMS and set NFA_FORM_ACTIVE = 2 manually)');

-- 2.2 Packing Bag and Fuel & Coal as separate entries (the API already checks packingBag and fuelproc separately)
IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'packingBag')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('packingBag', 'Packing Bag', 'Commercial NFA - Packing Bag');
ELSE UPDATE dbo.NFA_FORMS SET NFA_MENU_NAME = 'Packing Bag', NFA_FORM_ACTIVE = 1 WHERE NFA_FORM_NAME = 'packingBag';

IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'fuelproc')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('fuelproc', 'Fuel & Coal', 'Commercial NFA - Fuel & Coal');
ELSE UPDATE dbo.NFA_FORMS SET NFA_MENU_NAME = 'Fuel & Coal', NFA_FORM_ACTIVE = 1 WHERE NFA_FORM_NAME = 'fuelproc';

-- 2.3 Manufacturing (Capex) / (Opex)
IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'mfgCapex')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('mfgCapex', 'Manufacturing (Capex)', 'General NFA - CAPEX');
IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'mfgOpex')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('mfgOpex', 'Manufacturing (Opex)', 'General NFA - OPEX');

-- carry today's General NFA access over to both new entries (only for users that have no row for them yet)
INSERT INTO dbo.NFA_USER_AUTHORISATION (NUA_USER_ID, NUA_FORM_ID, NUA_ACCESS_TYPE, NUA_ACCESS)
SELECT DISTINCT A.NUA_USER_ID, F.FORM_ID, 'NUA_ACCESS', 1
FROM dbo.NFA_USER_AUTHORISATION A
CROSS JOIN (VALUES ('mfgCapex'), ('mfgOpex')) F (FORM_ID)
WHERE A.NUA_FORM_ID = 'F1311461518131' AND A.NUA_ACCESS_TYPE = 'NUA_ACCESS' AND A.NUA_ACCESS = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.NFA_USER_AUTHORISATION X WHERE X.NUA_USER_ID = A.NUA_USER_ID AND X.NUA_FORM_ID = F.FORM_ID AND X.NUA_ACCESS_TYPE = 'NUA_ACCESS');
PRINT CONCAT('2.3 Manufacturing Capex/Opex grants copied from F1311461518131: ', @@ROWCOUNT);

-- the combined General NFA entry is replaced by the two entries above (row and grants kept, only hidden)
UPDATE dbo.NFA_FORMS SET NFA_FORM_ACTIVE = 2 WHERE NFA_FORM_NAME = 'F1311461518131';

-- Master Maintenance (designations, lines) – MDM only (script 12)
IF NOT EXISTS (SELECT 1 FROM dbo.NFA_FORMS WHERE NFA_FORM_NAME = 'masters')
    INSERT INTO dbo.NFA_FORMS (NFA_FORM_NAME, NFA_MENU_NAME, NFA_FORM_DESCRIPTION) VALUES ('masters', 'Administration - Master Maintenance', 'Designation and Line masters');

COMMIT;
GO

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

/* =====================================================================================================
   12_Groups_Permissions.sql
   Module 2.4 / 3 – user groups, group form allocation, individual overrides, MDM-only forms.

   Tables
     NFA_GROUP                    groups (NG_ACTIVE 1/2; NG_SYSTEM 1 = built-in, cannot be deleted)
     NFA_USER_GROUP               user <-> group (a user can be in several groups)
     NFA_GROUP_AUTHORISATION      form access given to a group (NGA_ACCESS 1 = grant)
     NFA_FORM_GROUP_RESTRICTION   forms that only members of a group may open (MDM -> masters, routing, mentuser)

   Effective access to a form (API: UserDirectory.HasAccessAsync), in this order:
     1. the user must be Active (NUM_USER_ACTIVE = 1)
     2. if the form is restricted to a group, the user must be in that (active) group – no other permission overrides this
     3. individual row in NFA_USER_AUTHORISATION: NUA_ACCESS = 2 -> DENIED (overrides every group), = 1 -> granted
     4. otherwise granted when any active group of the user grants the form
     5. otherwise denied
   The administrator user type keeps its full access only for forms that are not group-restricted.

   MDM members on day one = users who today can open User Maintenance or Release Strategy:
   active users with NUA_ACCESS = 1 on 'mentuser' or 'routing', plus active users of the administrator user type.
   Run after 10 and 11. Safe to run more than once.
   ===================================================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DECLARE @AdminUserType INT = 4;   -- must match appsettings.json -> Application:AdminUserType

IF OBJECT_ID('dbo.NFA_GROUP', 'U') IS NULL
    CREATE TABLE dbo.NFA_GROUP
    (
        NG_CODE    INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_NFA_GROUP PRIMARY KEY,
        NG_NAME    NVARCHAR(100) NOT NULL CONSTRAINT UQ_NFA_GROUP_NAME UNIQUE,
        NG_DESC    NVARCHAR(250) NULL,
        NG_ACTIVE  INT NOT NULL CONSTRAINT DF_NG_ACTIVE DEFAULT (1) CONSTRAINT CK_NG_ACTIVE CHECK (NG_ACTIVE IN (1, 2)),
        NG_SYSTEM  INT NOT NULL CONSTRAINT DF_NG_SYSTEM DEFAULT (2) CONSTRAINT CK_NG_SYSTEM CHECK (NG_SYSTEM IN (1, 2)),
        CR_DATE    DATETIME NOT NULL CONSTRAINT DF_NG_CR_DATE DEFAULT (GETDATE()),
        CR_USER    NVARCHAR(100) NULL,
        CH_DATE    DATETIME NULL,
        CH_USER    NVARCHAR(100) NULL
    );

IF OBJECT_ID('dbo.NFA_USER_GROUP', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.NFA_USER_GROUP
    (
        NUG_USER_ID    BIGINT NOT NULL,
        NUG_GROUP_CODE INT    NOT NULL CONSTRAINT FK_NUG_GROUP REFERENCES dbo.NFA_GROUP (NG_CODE),
        CR_DATE        DATETIME NOT NULL CONSTRAINT DF_NUG_CR_DATE DEFAULT (GETDATE()),
        CR_USER        NVARCHAR(100) NULL,
        CONSTRAINT PK_NFA_USER_GROUP PRIMARY KEY (NUG_USER_ID, NUG_GROUP_CODE)
    );
    CREATE INDEX IX_NFA_USER_GROUP_GROUP ON dbo.NFA_USER_GROUP (NUG_GROUP_CODE);
END

IF OBJECT_ID('dbo.NFA_GROUP_AUTHORISATION', 'U') IS NULL
    CREATE TABLE dbo.NFA_GROUP_AUTHORISATION
    (
        NGA_GROUP_CODE INT          NOT NULL CONSTRAINT FK_NGA_GROUP REFERENCES dbo.NFA_GROUP (NG_CODE),
        NGA_FORM_ID    NVARCHAR(100) NOT NULL,
        NGA_ACCESS     INT          NOT NULL CONSTRAINT DF_NGA_ACCESS DEFAULT (1) CONSTRAINT CK_NGA_ACCESS CHECK (NGA_ACCESS IN (1, 2)),
        CR_DATE        DATETIME     NOT NULL CONSTRAINT DF_NGA_CR_DATE DEFAULT (GETDATE()),
        CR_USER        NVARCHAR(100) NULL,
        CONSTRAINT PK_NFA_GROUP_AUTHORISATION PRIMARY KEY (NGA_GROUP_CODE, NGA_FORM_ID)
    );

IF OBJECT_ID('dbo.NFA_FORM_GROUP_RESTRICTION', 'U') IS NULL
    CREATE TABLE dbo.NFA_FORM_GROUP_RESTRICTION
    (
        NFR_FORM_ID    NVARCHAR(100) NOT NULL,
        NFR_GROUP_CODE INT          NOT NULL CONSTRAINT FK_NFR_GROUP REFERENCES dbo.NFA_GROUP (NG_CODE),
        CONSTRAINT PK_NFA_FORM_GROUP_RESTRICTION PRIMARY KEY (NFR_FORM_ID, NFR_GROUP_CODE)
    );

/* Index used by every permission check */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_NUA_USER_FORM' AND object_id = OBJECT_ID('dbo.NFA_USER_AUTHORISATION'))
    CREATE INDEX IX_NUA_USER_FORM ON dbo.NFA_USER_AUTHORISATION (NUA_USER_ID, NUA_FORM_ID) INCLUDE (NUA_ACCESS_TYPE, NUA_ACCESS);

BEGIN TRAN;

IF NOT EXISTS (SELECT 1 FROM dbo.NFA_GROUP WHERE NG_NAME = 'MDM')
    INSERT INTO dbo.NFA_GROUP (NG_NAME, NG_DESC, NG_ACTIVE, NG_SYSTEM, CR_USER)
    VALUES ('MDM', 'Master Data Management – only members can open Master Maintenance, Release Strategy and User Maintenance', 1, 1, 'MIGRATION');

DECLARE @Mdm INT = (SELECT NG_CODE FROM dbo.NFA_GROUP WHERE NG_NAME = 'MDM');

-- 2.4 MDM-only forms
INSERT INTO dbo.NFA_FORM_GROUP_RESTRICTION (NFR_FORM_ID, NFR_GROUP_CODE)
SELECT f.F, @Mdm FROM (VALUES ('masters'), ('routing'), ('mentuser')) f (F)
WHERE NOT EXISTS (SELECT 1 FROM dbo.NFA_FORM_GROUP_RESTRICTION r WHERE r.NFR_FORM_ID = f.F AND r.NFR_GROUP_CODE = @Mdm);

-- MDM members get these three forms through the group (an individual denial still wins)
INSERT INTO dbo.NFA_GROUP_AUTHORISATION (NGA_GROUP_CODE, NGA_FORM_ID, NGA_ACCESS, CR_USER)
SELECT @Mdm, f.F, 1, 'MIGRATION' FROM (VALUES ('masters'), ('routing'), ('mentuser')) f (F)
WHERE NOT EXISTS (SELECT 1 FROM dbo.NFA_GROUP_AUTHORISATION g WHERE g.NGA_GROUP_CODE = @Mdm AND g.NGA_FORM_ID = f.F);

-- MDM members on day one
INSERT INTO dbo.NFA_USER_GROUP (NUG_USER_ID, NUG_GROUP_CODE, CR_USER)
SELECT DISTINCT U.NUM_USER_ID, @Mdm, 'MIGRATION'
FROM dbo.NFA_USER_MASTER U
WHERE U.NUM_USER_ACTIVE = 1
  AND (   U.NUM_USER_TYPE = @AdminUserType
       OR EXISTS (SELECT 1 FROM dbo.NFA_USER_AUTHORISATION A
                  WHERE A.NUA_USER_ID = U.NUM_USER_ID AND A.NUA_FORM_ID IN ('mentuser', 'routing') AND A.NUA_ACCESS = 1))
  AND NOT EXISTS (SELECT 1 FROM dbo.NFA_USER_GROUP G WHERE G.NUG_USER_ID = U.NUM_USER_ID AND G.NUG_GROUP_CODE = @Mdm);
PRINT CONCAT('MDM members added: ', @@ROWCOUNT);

COMMIT;

SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, U.NUM_USER_MAIL
FROM dbo.NFA_USER_GROUP G JOIN dbo.NFA_USER_MASTER U ON U.NUM_USER_ID = G.NUG_USER_ID
WHERE G.NUG_GROUP_CODE = @Mdm ORDER BY U.NUM_USER_NAME;
GO

/* =====================================================================================================
   13_Routing_Line.sql
   Module 6 – Line on NFA_ROUTING and duplicate protection.
     - NR_LINE INT NULL -> NFA_LINE_MASTER.NLM_CODE   (NULL = strategy not tied to a line; all existing rows)
     - blank line (NULL) is one value: a unique index treats NULLs as equal, and the API compares ISNULL(NR_LINE, 0)
     - filtered UNIQUE index on the six-field combination + level for active rows, so the same combination can
       never be saved twice (two strategies for one combination would also share level 1):
         business, OU, PR group, document type, line, budget flag, level   WHERE NR_ACTIVE = 1
   The index is created only when
     - no duplicate active combination exists (they are listed – deactivate the extra strategy, then run again), and
     - every procedure / trigger that changes NFA_ROUTING was created with QUOTED_IDENTIFIER ON (SQL Server requires
       it for filtered indexes; otherwise such code would start failing). The API's own checks work either way.
   Run after 10 (and 11). Safe to run more than once.
   ===================================================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH('dbo.NFA_ROUTING', 'NR_LINE') IS NULL
    ALTER TABLE dbo.NFA_ROUTING ADD NR_LINE INT NULL;
GO
IF OBJECT_ID('dbo.FK_NR_LINE', 'F') IS NULL
    ALTER TABLE dbo.NFA_ROUTING WITH CHECK ADD CONSTRAINT FK_NR_LINE FOREIGN KEY (NR_LINE) REFERENCES dbo.NFA_LINE_MASTER (NLM_CODE);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_NFA_ROUTING_CODE' AND object_id = OBJECT_ID('dbo.NFA_ROUTING'))
    CREATE INDEX IX_NFA_ROUTING_CODE ON dbo.NFA_ROUTING (NR_CODE, NR_ACTIVE) INCLUDE (NR_LEVEL, NR_APPROVER_ID, NR_AMOUNT);
GO

DECLARE @dup INT, @badModules INT;

SELECT @dup = COUNT(*) FROM (
    SELECT NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, ISNULL(NR_LINE, 0) LINE_KEY, NR_BUDGET_FLAG, NR_LEVEL
    FROM dbo.NFA_ROUTING WHERE NR_ACTIVE = 1
    GROUP BY NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, ISNULL(NR_LINE, 0), NR_BUDGET_FLAG, NR_LEVEL HAVING COUNT(*) > 1) d;

SELECT @badModules = COUNT(*)
FROM sys.sql_modules m JOIN sys.objects o ON o.object_id = m.object_id
WHERE m.uses_quoted_identifier = 0 AND m.definition LIKE '%NFA_ROUTING%'
  AND (m.definition LIKE '%UPDATE%NFA_ROUTING%' OR m.definition LIKE '%INSERT%NFA_ROUTING%' OR m.definition LIKE '%DELETE%NFA_ROUTING%');

IF @dup > 0
BEGIN
    PRINT CONCAT('Unique index NOT created: ', @dup, ' duplicate active combination/level(s):');
    SELECT R.NR_CODE, R.NR_BUSINESS, R.NR_OU, R.NR_PRG, R.NR_DOC_TYPE, R.NR_LINE, R.NR_BUDGET_FLAG, R.NR_LEVEL, R.NR_APPROVER_ID
    FROM dbo.NFA_ROUTING R
    JOIN (SELECT NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, ISNULL(NR_LINE, 0) LINE_KEY, NR_BUDGET_FLAG, NR_LEVEL FROM dbo.NFA_ROUTING WHERE NR_ACTIVE = 1
          GROUP BY NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, ISNULL(NR_LINE, 0), NR_BUDGET_FLAG, NR_LEVEL HAVING COUNT(*) > 1) D
      ON D.NR_BUSINESS = R.NR_BUSINESS AND D.NR_OU = R.NR_OU AND D.NR_PRG = R.NR_PRG AND D.NR_DOC_TYPE = R.NR_DOC_TYPE
     AND D.LINE_KEY = ISNULL(R.NR_LINE, 0) AND D.NR_BUDGET_FLAG = R.NR_BUDGET_FLAG AND D.NR_LEVEL = R.NR_LEVEL
    WHERE R.NR_ACTIVE = 1 ORDER BY R.NR_BUSINESS, R.NR_OU, R.NR_PRG, R.NR_DOC_TYPE, R.NR_LEVEL, R.NR_CODE;
END
ELSE IF @badModules > 0
BEGIN
    PRINT 'Unique index NOT created: these modules change NFA_ROUTING and were created with QUOTED_IDENTIFIER OFF.';
    PRINT 'Re-create them with SET QUOTED_IDENTIFIER ON (no code change needed), then run this script again:';
    SELECT OBJECT_SCHEMA_NAME(m.object_id) + '.' + OBJECT_NAME(m.object_id) AS [module], o.type_desc
    FROM sys.sql_modules m JOIN sys.objects o ON o.object_id = m.object_id
    WHERE m.uses_quoted_identifier = 0 AND m.definition LIKE '%NFA_ROUTING%'
      AND (m.definition LIKE '%UPDATE%NFA_ROUTING%' OR m.definition LIKE '%INSERT%NFA_ROUTING%' OR m.definition LIKE '%DELETE%NFA_ROUTING%');
END
ELSE IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_NFA_ROUTING_COMBINATION' AND object_id = OBJECT_ID('dbo.NFA_ROUTING'))
BEGIN
    CREATE UNIQUE INDEX UX_NFA_ROUTING_COMBINATION
        ON dbo.NFA_ROUTING (NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_LINE, NR_BUDGET_FLAG, NR_LEVEL)
        WHERE NR_ACTIVE = 1;
    PRINT 'Unique index UX_NFA_ROUTING_COMBINATION created.';
END
GO

/* IMPORTANT – document submission
   The release strategy for a new NFA is attached by the database procedure ADD_RELEASE_STRATEGY (and the API preview).
   The API preview prefers a strategy for one of the initiator's lines and falls back to the strategy without a line.
   ADD_RELEASE_STRATEGY must apply the same rule before line-specific strategies are created for a combination that also
   has a strategy without a line; send its definition (09_PreCheck section 3) if it should be changed. */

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

/* ============================================================================
   15_Master_Active_Flags.sql
   Adds an Active/Inactive flag (1 = Active, 2 = Inactive) to the master tables
   that did not have one, so the new Master Table maintenance screens can
   enable / disable rows. Existing rows default to Active (1).
   Idempotent: safe to run more than once.
   Convention matches the app (NFA_DESIGNATION.ND_ACTIVE etc.): 1 = Active, 2 = Inactive.
   ============================================================================ */
SET NOCOUNT ON;
GO

IF COL_LENGTH('dbo.NFA_BUSINESS', 'NB_ACTIVE') IS NULL
BEGIN
    ALTER TABLE dbo.NFA_BUSINESS ADD NB_ACTIVE int NOT NULL CONSTRAINT DF_NFA_BUSINESS_ACTIVE DEFAULT (1);
    PRINT 'NFA_BUSINESS.NB_ACTIVE added.';
END
GO

IF COL_LENGTH('dbo.NFA_FUNCTIONS', 'NF_ACTIVE') IS NULL
BEGIN
    ALTER TABLE dbo.NFA_FUNCTIONS ADD NF_ACTIVE int NOT NULL CONSTRAINT DF_NFA_FUNCTIONS_ACTIVE DEFAULT (1);
    PRINT 'NFA_FUNCTIONS.NF_ACTIVE added.';
END
GO

IF COL_LENGTH('dbo.NFA_LINES', 'NL_ACTIVE') IS NULL
BEGIN
    ALTER TABLE dbo.NFA_LINES ADD NL_ACTIVE int NOT NULL CONSTRAINT DF_NFA_LINES_ACTIVE DEFAULT (1);
    PRINT 'NFA_LINES.NL_ACTIVE added.';
END
GO

IF COL_LENGTH('dbo.NFA_REGION', 'NR_ACTIVE') IS NULL
BEGIN
    ALTER TABLE dbo.NFA_REGION ADD NR_ACTIVE int NOT NULL CONSTRAINT DF_NFA_REGION_ACTIVE DEFAULT (1);
    PRINT 'NFA_REGION.NR_ACTIVE added.';
END
GO

/* Normalise any legacy 0 = Inactive to the app convention 2 = Inactive on the tables
   that already had an active flag, so the toggle behaves consistently. (No-op if none.) */
UPDATE dbo.NFA_DESIGNATION      SET ND_ACTIVE      = 2 WHERE ND_ACTIVE      = 0;
UPDATE dbo.NFA_DOCTYP_MST       SET NDM_ACTIVE     = 2 WHERE NDM_ACTIVE     = 0;
UPDATE dbo.NFA_OPERATING_UNITS  SET NOU_ACTIVE     = 2 WHERE NOU_ACTIVE     = 0;
UPDATE dbo.NFA_PR_GROUP         SET NPG_ACTIVE     = 2 WHERE NPG_ACTIVE     = 0;
UPDATE dbo.NFA_FORMS            SET NFA_FORM_ACTIVE= 2 WHERE NFA_FORM_ACTIVE= 0;
GO

PRINT '15_Master_Active_Flags.sql completed.';
GO

/* ============================================================================
   16_Menu_Forms_Model.sql
   New menu model: NFA_MENU_GROUP = MAIN menus, NFA_FORMS = SUB menus linked by
   NFA_FORMS.NFA_MAIN_MENU_ID = NFA_MENU_GROUP.NMG_CODE. NFA_FORMS.NFA_URL holds
   the SPA endpoint (e.g. '/dashboard'). Seeds the data to match the new UI.
   Idempotent: upserts by NMG_DESC (main) and NFA_FORM_NAME (sub).
   Review on DEV before PROD. 1 = Active.
   ============================================================================ */
SET NOCOUNT ON;
GO

/* ---- 1. New columns on NFA_FORMS ---------------------------------------- */
IF COL_LENGTH('dbo.NFA_FORMS','NFA_MAIN_MENU_ID') IS NULL
    ALTER TABLE dbo.NFA_FORMS ADD NFA_MAIN_MENU_ID bigint NULL;     -- FK -> NFA_MENU_GROUP.NMG_CODE
GO
IF COL_LENGTH('dbo.NFA_FORMS','NFA_URL') IS NULL
    ALTER TABLE dbo.NFA_FORMS ADD NFA_URL varchar(100) NULL;        -- SPA route, e.g. '/dashboard'
GO
IF COL_LENGTH('dbo.NFA_FORMS','NFA_FORM_ICON') IS NULL
    ALTER TABLE dbo.NFA_FORMS ADD NFA_FORM_ICON varchar(100) NULL;  -- Font Awesome class
GO
IF COL_LENGTH('dbo.NFA_FORMS','NFA_POSITION') IS NULL
    ALTER TABLE dbo.NFA_FORMS ADD NFA_POSITION int NULL;            -- order within the main menu
GO

/* Optional FK (only if NMG_CODE is the PK / unique). Safe to skip if it errors. */
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_NFA_FORMS_MAIN_MENU')
   AND EXISTS (SELECT 1 FROM sys.indexes i WHERE i.object_id = OBJECT_ID('dbo.NFA_MENU_GROUP') AND i.is_primary_key = 1)
BEGIN
    BEGIN TRY
        ALTER TABLE dbo.NFA_FORMS WITH NOCHECK
            ADD CONSTRAINT FK_NFA_FORMS_MAIN_MENU FOREIGN KEY (NFA_MAIN_MENU_ID) REFERENCES dbo.NFA_MENU_GROUP (NMG_CODE);
    END TRY BEGIN CATCH PRINT 'FK not added: ' + ERROR_MESSAGE(); END CATCH
END
GO

/* ---- 2. MAIN menus (NFA_MENU_GROUP). NMG_POSITION = 0 marks a main menu. --- */
DECLARE @main TABLE (Label varchar(200), Icon varchar(200), Url varchar(100), Ord int);
INSERT INTO @main (Label, Icon, Url, Ord) VALUES
 ('Dashboard',          'fa-solid fa-gauge-high',          '/dashboard', 1),
 ('General NFA',        'fa-solid fa-file-pen',            '#',          2),
 ('Commercial NFA',     'fa-solid fa-briefcase',           '#',          3),
 ('Approvals',          'fa-solid fa-list-check',          '#',          4),
 ('Administration',     'fa-solid fa-screwdriver-wrench',  '#',          5),
 ('Master Maintenance', 'fa-solid fa-database',            '#',          6),
 ('Reports',            'fa-solid fa-chart-column',        '#',          7);

MERGE dbo.NFA_MENU_GROUP AS tgt
USING @main AS src ON tgt.NMG_DESC = src.Label
WHEN MATCHED THEN UPDATE SET NMG_ICON = src.Icon, NMG_URL = src.Url, NMG_POSITION = 0
WHEN NOT MATCHED THEN INSERT (NMG_DESC, NMG_POSITION, NMG_ICON, NMG_URL) VALUES (src.Label, 0, src.Icon, src.Url);
GO

/* ---- 3. SUB menus (NFA_FORMS). NFA_FORM_NAME = permission id used by the app. --- */
DECLARE @sub TABLE (FormName varchar(50), MenuName varchar(50), Main varchar(200), Url varchar(100), Icon varchar(100), Ord int);
INSERT INTO @sub (FormName, MenuName, Main, Url, Icon, Ord) VALUES
 -- General NFA
 ('mfgCapex',             'CAPEX NFA',            'General NFA',        '/nfa/compose',                   'fa-regular fa-file-lines',       1),
 ('mfgOpex',              'OPEX NFA',             'General NFA',        '/nfa/opex',                      'fa-solid fa-file-invoice',       2),
 -- Commercial NFA
 ('packingBag',           'Packing Bag',          'Commercial NFA',    '/commercial/packing-bag',        'fa-solid fa-bag-shopping',       1),
 ('fuelproc',             'Fuel & Coal',          'Commercial NFA',    '/commercial/fuel-procurement',   'fa-solid fa-gas-pump',           2),
 ('commercialService',    'Commercial Service',   'Commercial NFA',    '/commercial/service',            'fa-solid fa-screwdriver-wrench', 3),
 ('CommercialRawMaterial','Raw Material',         'Commercial NFA',    '/commercial/raw-material',        'fa-solid fa-cubes',             4),
 -- Approvals
 ('nfaApproval',          'NFA Approval',         'Approvals',         '/approvals',                     'fa-solid fa-square-check',       1),
 ('mpReview',             'Peer Review',          'Approvals',         '/peer-review',                   'fa-solid fa-handshake-angle',    2),
 -- Administration
 ('mentuser',             'User Maintenance',     'Administration',    '/admin/users',                   'fa-solid fa-users-gear',         1),
 ('routing',              'Release Strategy',     'Administration',    '/admin/release-strategy',        'fa-solid fa-route',              2),
 -- Reports
 ('logs',                 'NFA Logs',             'Reports',           '/reports/logs',                  'fa-solid fa-clock-rotate-left',  1),
 -- Master Maintenance (14 screens — all gated by the 'masters' permission at the app level)
 ('master-business',        'Business',            'Master Maintenance','/admin/master/business',        'fa-solid fa-building',           1),
 ('master-operating-units', 'Operating Units',     'Master Maintenance','/admin/master/operating-units', 'fa-solid fa-sitemap',            2),
 ('master-pr-group',        'PR Group',            'Master Maintenance','/admin/master/pr-group',        'fa-solid fa-layer-group',        3),
 ('master-functions',       'Functions',           'Master Maintenance','/admin/master/functions',       'fa-solid fa-diagram-project',    4),
 ('master-lines',           'Lines',               'Master Maintenance','/admin/master/lines',           'fa-solid fa-industry',           5),
 ('master-region',          'Region',              'Master Maintenance','/admin/master/region',          'fa-solid fa-map-location-dot',   6),
 ('master-designation',     'Designation',         'Master Maintenance','/admin/master/designation',     'fa-solid fa-id-badge',           7),
 ('master-user-type',       'User Type',           'Master Maintenance','/admin/master/user-type',       'fa-solid fa-user-tag',           8),
 ('master-doctyp',          'Document Type (DOA)', 'Master Maintenance','/admin/master/doctyp',          'fa-solid fa-file-signature',     9),
 ('master-document-type',   'NFA Document Type',   'Master Maintenance','/admin/master/document-type',   'fa-solid fa-file-lines',         10),
 ('master-forms',           'Forms',               'Master Maintenance','/admin/master/forms',           'fa-solid fa-window-maximize',    11),
 ('master-menu-group',      'Menu Group',          'Master Maintenance','/admin/master/menu-group',      'fa-solid fa-bars',               12),
 ('master-mail-templates',  'Mail Templates',      'Master Maintenance','/admin/master/mail-templates',  'fa-solid fa-envelope-open-text', 13);

MERGE dbo.NFA_FORMS AS tgt
USING @sub AS src ON tgt.NFA_FORM_NAME = src.FormName
WHEN MATCHED THEN UPDATE SET
    NFA_MENU_NAME     = src.MenuName,
    NFA_URL           = src.Url,
    NFA_FORM_ICON     = src.Icon,
    NFA_POSITION      = src.Ord,
    NFA_FORM_ACTIVE   = 1,
    NFA_MAIN_MENU_ID  = (SELECT NMG_CODE FROM dbo.NFA_MENU_GROUP WHERE NMG_DESC = src.Main)
WHEN NOT MATCHED THEN INSERT (NFA_FORM_NAME, NFA_MENU_NAME, NFA_URL, NFA_FORM_ICON, NFA_POSITION, NFA_FORM_ACTIVE, NFA_MAIN_MENU_ID)
    VALUES (src.FormName, src.MenuName, src.Url, src.Icon, src.Ord, 1,
            (SELECT NMG_CODE FROM dbo.NFA_MENU_GROUP WHERE NMG_DESC = src.Main));
GO

PRINT '16_Menu_Forms_Model.sql completed.';
GO

/* ============================================================================
   17_Mail_Templates.sql
   Seeds NFA_MAIL_TEMPLATES rows for the realtime mailing stages. Mailing
   Strategy (NFA_MAILING_STRATEGY) is retired as a master screen; these template
   rows drive the realtime mails instead.
   Idempotent: inserts by NMT_ACTION only when absent. Tokens in {curly braces}
   are substituted by NotificationService at send time.
   ============================================================================ */
SET NOCOUNT ON;
GO

DECLARE @tpl TABLE (Action varchar(100), Body nvarchar(max), ToList nvarchar(max), CcList nvarchar(max));
INSERT INTO @tpl (Action, Body, ToList, CcList) VALUES
 ('CREATING OF NEW RELEASE STRATEGY',
  N'<p>Dear {Recipient},</p><p>A new release strategy <b>{StrategyId}</b> has been created for '
  + N'Business <b>{Business}</b> / OU <b>{OU}</b>{LinePart}.</p>'
  + N'<p>Approvers: {ApproverList}</p><p>Created by {CreatedBy} on {CreatedOn}.</p>',
  N'{CreatorsAndApprovers}', N''),
 ('CHANGE IN RELEASE STRATEGY',
  N'<p>Dear {Recipient},</p><p>Release strategy <b>{StrategyId}</b> (Business <b>{Business}</b> / OU <b>{OU}</b>{LinePart}) '
  + N'has been changed.</p><p>{ChangeSummary}</p><p>Updated approvers: {ApproverList}</p>'
  + N'<p>Changed by {ChangedBy} on {ChangedOn}.</p>',
  N'{CreatorsAndApprovers}', N''),
 ('SEPARATION OF APPROVER',
  N'<p>Dear {Recipient},</p><p>Approver <b>{ApproverName}</b> ({ApproverMail}) is scheduled to separate on '
  + N'<b>{LastWorkingDate}</b> and still has <b>{PendingCount}</b> document(s) pending in NFA_FOR_APPROVAL.</p>'
  + N'<p>Please reassign or action these documents before the separation date.</p><p>{PendingList}</p>',
  N'{SeparationNotifyTo}', N'');

MERGE dbo.NFA_MAIL_TEMPLATES AS tgt
USING @tpl AS src ON UPPER(tgt.NMT_ACTION) = UPPER(src.Action)
WHEN MATCHED THEN UPDATE SET
    NMT_MAIL_BODY      = src.Body,
    NMT_RECEIPENT_TO   = src.ToList,
    NMT_RECEIPENT_CC   = src.CcList
WHEN NOT MATCHED THEN INSERT (NMT_ACTION, NMT_MAIL_BODY, NMT_RECEIPENT_TO, NMT_RECEIPENT_CC, CR_LOGIN, CR_DATE)
    VALUES (src.Action, src.Body, src.ToList, src.CcList, 'SYSTEM', GETDATE());
GO

PRINT '17_Mail_Templates.sql completed.';
GO
