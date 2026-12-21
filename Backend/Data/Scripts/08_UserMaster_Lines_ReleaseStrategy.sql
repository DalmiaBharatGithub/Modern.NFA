/* =====================================================================================================
   08_UserMaster_Lines_ReleaseStrategy.sql
   User Maintenance: new fields "Lines" and "Release Strategy ID" on NFA_USER_MASTER.
   NUM_RELEASE_STRATEGY_ID holds an NFA_ROUTING.NR_CODE (validated by the API when entered). Safe to run more than once.
   ===================================================================================================== */
SET NOCOUNT ON;

IF COL_LENGTH(N'dbo.NFA_USER_MASTER', N'NUM_LINES') IS NULL
    ALTER TABLE dbo.NFA_USER_MASTER ADD NUM_LINES NVARCHAR(200) NULL;

IF COL_LENGTH(N'dbo.NFA_USER_MASTER', N'NUM_RELEASE_STRATEGY_ID') IS NULL
    ALTER TABLE dbo.NFA_USER_MASTER ADD NUM_RELEASE_STRATEGY_ID BIGINT NULL;
GO
