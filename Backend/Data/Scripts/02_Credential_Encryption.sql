/* =====================================================================================
   NFA.Api – 02 Encrypted saved credentials (NFA_USER_CRED)

   Requirement: user name and password are stored ENCRYPTED in the database and are
   decrypted only inside SQL Server. The API never reads a stored user name/password:
   it calls dbo.NFA_SP_USER_CRED_VALIDATE, which decrypts and compares inside the
   database and returns only the matching NUM_USER_ID (or NULL).

   Encryption hierarchy:
     Database Master Key (password chosen by the DBA)
       └─ Certificate NFA_CRED_CERT
            └─ Symmetric key NFA_CRED_KEY (AES_256)
                 └─ ENCRYPTBYKEY(..., authenticator = NUC_USER_ID)  -- a ciphertext cannot be copied to another user row

   Columns added to the legacy table (legacy NUC_USER_ID / NUC_PASSWORD are kept until cut-over):
     NUC_USER_NAME_HASH  BINARY(32)      SHA2_256 of lower-case user name (lookup only)
     NUC_USER_NAME_ENC   VARBINARY(512)  encrypted user name
     NUC_PASSWORD_ENC    VARBINARY(512)  encrypted password
     NUC_FAILED_COUNT / NUC_LOCKED_UNTIL  brute-force protection (5 failures → 15 min lock)

   >>> BEFORE RUNNING: replace the master-key password placeholder below (do NOT commit it).
   >>> AFTER RUNNING: back up the master key and the certificate (section 6) and store the
       backup files + passwords in the corporate vault. Without them the data cannot be restored.
   ===================================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* 1. Database master key ------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.symmetric_keys WHERE name = '##MS_DatabaseMasterKey##')
    CREATE MASTER KEY ENCRYPTION BY PASSWORD = '<<DBA_SET_STRONG_MASTER_KEY_PASSWORD>>';
GO

/* 2. Certificate + AES-256 symmetric key --------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.certificates WHERE name = 'NFA_CRED_CERT')
    CREATE CERTIFICATE NFA_CRED_CERT WITH SUBJECT = 'NFA saved credential protection', EXPIRY_DATE = '2099-12-31';
GO
IF NOT EXISTS (SELECT 1 FROM sys.symmetric_keys WHERE name = 'NFA_CRED_KEY')
    CREATE SYMMETRIC KEY NFA_CRED_KEY WITH ALGORITHM = AES_256 ENCRYPTION BY CERTIFICATE NFA_CRED_CERT;
GO

/* 3. Table changes ------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.NFA_USER_CRED', N'U') IS NULL
BEGIN
    -- Fresh installation (the legacy table did not exist).
    CREATE TABLE dbo.NFA_USER_CRED
    (
        NUC_USER_ID BIGINT NOT NULL CONSTRAINT PK_NFA_USER_CRED PRIMARY KEY,
        NUC_PASSWORD VARCHAR(100) NULL
    );
END
GO
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_USER_NAME_HASH') IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_USER_NAME_HASH BINARY(32) NULL;
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_USER_NAME_ENC')  IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_USER_NAME_ENC VARBINARY(512) NULL;
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_PASSWORD_ENC')   IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_PASSWORD_ENC VARBINARY(512) NULL;
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_FAILED_COUNT')   IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_FAILED_COUNT INT NOT NULL CONSTRAINT DF_NUC_FAILED DEFAULT (0);
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_LOCKED_UNTIL')   IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_LOCKED_UNTIL DATETIME2(0) NULL;
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_CH_LOGIN')       IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_CH_LOGIN VARCHAR(100) NULL;
IF COL_LENGTH('dbo.NFA_USER_CRED', 'NUC_CH_DATE')        IS NULL ALTER TABLE dbo.NFA_USER_CRED ADD NUC_CH_DATE DATETIME2(0) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_NFA_USER_CRED_NAME_HASH' AND object_id = OBJECT_ID('dbo.NFA_USER_CRED'))
    CREATE INDEX IX_NFA_USER_CRED_NAME_HASH ON dbo.NFA_USER_CRED (NUC_USER_NAME_HASH);
GO

/* 4. Stored procedures ---------------------------------------------------------------- */
-- Validate: decrypt + compare inside SQL Server. Returns one row: the user id, or NULL.
CREATE OR ALTER PROCEDURE dbo.NFA_SP_USER_CRED_VALIDATE
    @UserName NVARCHAR(100),
    @Password NVARCHAR(128)
WITH EXECUTE AS OWNER
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Name NVARCHAR(100) = LOWER(LTRIM(RTRIM(@UserName)));
    DECLARE @Hash BINARY(32) = HASHBYTES('SHA2_256', @Name);
    DECLARE @CandidateId BIGINT, @MatchId BIGINT;

    SELECT TOP (1) @CandidateId = C.NUC_USER_ID
    FROM dbo.NFA_USER_CRED C
    JOIN dbo.NFA_USER_MASTER U ON U.NUM_USER_ID = C.NUC_USER_ID AND U.NUM_USER_ACTIVE = 1
    WHERE C.NUC_USER_NAME_HASH = @Hash AND C.NUC_PASSWORD_ENC IS NOT NULL
      AND (C.NUC_LOCKED_UNTIL IS NULL OR C.NUC_LOCKED_UNTIL < SYSDATETIME());

    IF @CandidateId IS NULL
    BEGIN
        SELECT CAST(NULL AS BIGINT) AS UserId;
        RETURN;
    END

    OPEN SYMMETRIC KEY NFA_CRED_KEY DECRYPTION BY CERTIFICATE NFA_CRED_CERT;

    SELECT @MatchId = C.NUC_USER_ID
    FROM dbo.NFA_USER_CRED C
    WHERE C.NUC_USER_ID = @CandidateId
      AND CONVERT(NVARCHAR(100), DECRYPTBYKEY(C.NUC_USER_NAME_ENC, 1, CONVERT(VARBINARY(8), CAST(C.NUC_USER_ID AS BIGINT)))) = @Name
      AND CONVERT(NVARCHAR(128), DECRYPTBYKEY(C.NUC_PASSWORD_ENC, 1, CONVERT(VARBINARY(8), CAST(C.NUC_USER_ID AS BIGINT)))) = @Password COLLATE Latin1_General_100_CS_AS;

    CLOSE SYMMETRIC KEY NFA_CRED_KEY;

    IF @MatchId IS NULL
        UPDATE dbo.NFA_USER_CRED
           SET NUC_FAILED_COUNT = NUC_FAILED_COUNT + 1,
               NUC_LOCKED_UNTIL = CASE WHEN NUC_FAILED_COUNT + 1 >= 5 THEN DATEADD(MINUTE, 15, SYSDATETIME()) ELSE NUC_LOCKED_UNTIL END
         WHERE NUC_USER_ID = @CandidateId;
    ELSE
        UPDATE dbo.NFA_USER_CRED SET NUC_FAILED_COUNT = 0, NUC_LOCKED_UNTIL = NULL WHERE NUC_USER_ID = @MatchId;

    SELECT @MatchId AS UserId;
END
GO

-- Set / reset: encrypts inside SQL Server; the clear-text legacy column is cleared.
CREATE OR ALTER PROCEDURE dbo.NFA_SP_USER_CRED_SET
    @UserId    BIGINT,
    @UserName  NVARCHAR(100),
    @Password  NVARCHAR(128),
    @ChangedBy NVARCHAR(100)
WITH EXECUTE AS OWNER
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM dbo.NFA_USER_MASTER WHERE NUM_USER_ID = @UserId)
        THROW 50001, 'User not found.', 1;
    IF LEN(@Password) < 8
        THROW 50002, 'Password must be at least 8 characters.', 1;

    DECLARE @Name NVARCHAR(100) = LOWER(LTRIM(RTRIM(@UserName)));
    IF EXISTS (SELECT 1 FROM dbo.NFA_USER_CRED WHERE NUC_USER_NAME_HASH = HASHBYTES('SHA2_256', @Name) AND NUC_USER_ID <> @UserId)
        THROW 50003, 'This user name is already used by another saved credential.', 1;

    DECLARE @Auth VARBINARY(8) = CONVERT(VARBINARY(8), @UserId);
    OPEN SYMMETRIC KEY NFA_CRED_KEY DECRYPTION BY CERTIFICATE NFA_CRED_CERT;

    BEGIN TRAN;
    IF EXISTS (SELECT 1 FROM dbo.NFA_USER_CRED WITH (UPDLOCK, HOLDLOCK) WHERE NUC_USER_ID = @UserId)
        UPDATE dbo.NFA_USER_CRED
           SET NUC_USER_NAME_HASH = HASHBYTES('SHA2_256', @Name),
               NUC_USER_NAME_ENC  = ENCRYPTBYKEY(KEY_GUID('NFA_CRED_KEY'), @Name, 1, @Auth),
               NUC_PASSWORD_ENC   = ENCRYPTBYKEY(KEY_GUID('NFA_CRED_KEY'), @Password, 1, @Auth),
               NUC_PASSWORD       = NULL,
               NUC_FAILED_COUNT   = 0,
               NUC_LOCKED_UNTIL   = NULL,
               NUC_CH_LOGIN       = @ChangedBy,
               NUC_CH_DATE        = SYSDATETIME()
         WHERE NUC_USER_ID = @UserId;
    ELSE
        INSERT INTO dbo.NFA_USER_CRED (NUC_USER_ID, NUC_PASSWORD, NUC_USER_NAME_HASH, NUC_USER_NAME_ENC, NUC_PASSWORD_ENC, NUC_FAILED_COUNT, NUC_CH_LOGIN, NUC_CH_DATE)
        VALUES (@UserId, NULL, HASHBYTES('SHA2_256', @Name),
                ENCRYPTBYKEY(KEY_GUID('NFA_CRED_KEY'), @Name, 1, @Auth),
                ENCRYPTBYKEY(KEY_GUID('NFA_CRED_KEY'), @Password, 1, @Auth), 0, @ChangedBy, SYSDATETIME());
    COMMIT;

    CLOSE SYMMETRIC KEY NFA_CRED_KEY;
END
GO

-- Status view for the admin screen (no ciphertext exposed). Readable by the app user via ownership chaining.
CREATE OR ALTER VIEW dbo.NFA_V_USER_CRED_STATUS
AS
SELECT NUC_USER_ID,
       CAST(CASE WHEN NUC_PASSWORD_ENC IS NOT NULL THEN 1 ELSE 0 END AS BIT) AS HAS_CREDENTIAL,
       NUC_LOCKED_UNTIL, NUC_CH_LOGIN, NUC_CH_DATE
FROM dbo.NFA_USER_CRED;
GO

/* 5. One-time migration of legacy clear-text passwords ---------------------------------
      User name = NFA_USER_MASTER.NUM_USER_WITHOUT_DOMAIN (what the legacy login compared).
      Clear-text NUC_PASSWORD is set to NULL after encryption.                              */
OPEN SYMMETRIC KEY NFA_CRED_KEY DECRYPTION BY CERTIFICATE NFA_CRED_CERT;
UPDATE C
   SET NUC_USER_NAME_HASH = HASHBYTES('SHA2_256', CONVERT(NVARCHAR(100), LOWER(LTRIM(RTRIM(U.NUM_USER_WITHOUT_DOMAIN))))),
       NUC_USER_NAME_ENC  = ENCRYPTBYKEY(KEY_GUID('NFA_CRED_KEY'), CONVERT(NVARCHAR(100), LOWER(LTRIM(RTRIM(U.NUM_USER_WITHOUT_DOMAIN)))), 1, CONVERT(VARBINARY(8), CAST(C.NUC_USER_ID AS BIGINT))),
       NUC_PASSWORD_ENC   = ENCRYPTBYKEY(KEY_GUID('NFA_CRED_KEY'), CONVERT(NVARCHAR(128), C.NUC_PASSWORD), 1, CONVERT(VARBINARY(8), CAST(C.NUC_USER_ID AS BIGINT))),
       NUC_PASSWORD       = NULL
  FROM dbo.NFA_USER_CRED C
  JOIN dbo.NFA_USER_MASTER U ON U.NUM_USER_ID = C.NUC_USER_ID
 WHERE C.NUC_PASSWORD IS NOT NULL AND C.NUC_PASSWORD_ENC IS NULL;
CLOSE SYMMETRIC KEY NFA_CRED_KEY;
GO

/* 6. Key backup (run once, store files + passwords in the vault, then delete local copies)
BACKUP MASTER KEY TO FILE = 'X:\secure\NFA_DMK.key' ENCRYPTION BY PASSWORD = '<<BACKUP_PASSWORD_1>>';
BACKUP CERTIFICATE NFA_CRED_CERT TO FILE = 'X:\secure\NFA_CRED_CERT.cer'
    WITH PRIVATE KEY (FILE = 'X:\secure\NFA_CRED_CERT.pvk', ENCRYPTION BY PASSWORD = '<<BACKUP_PASSWORD_2>>');
*/

/* 7. Verification (expect 0 rows with clear text) ----------------------------------------
SELECT COUNT(*) AS ClearTextRows FROM dbo.NFA_USER_CRED WHERE NUC_PASSWORD IS NOT NULL;
*/
