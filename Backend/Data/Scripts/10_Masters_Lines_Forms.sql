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
