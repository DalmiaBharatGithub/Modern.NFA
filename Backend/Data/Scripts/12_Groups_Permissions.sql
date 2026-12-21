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
