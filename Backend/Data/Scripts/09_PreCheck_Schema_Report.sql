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
