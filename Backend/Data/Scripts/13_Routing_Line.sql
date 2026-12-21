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
