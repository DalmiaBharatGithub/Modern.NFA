/* =====================================================================================
   NFA.Api – 01 ApplicationLogs (request/response + error log written by the API)
   Idempotent. Run once per database (DEV/UAT/PROD) with a DBA login.
   Passwords, tokens, cookies and Authorization headers are masked by the API before insert.
   ===================================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'dbo.ApplicationLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApplicationLogs
    (
        LogId            BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ApplicationLogs PRIMARY KEY,
        CorrelationId    VARCHAR(64)    NOT NULL,
        UserId           BIGINT         NULL,
        UserName         VARCHAR(150)   NULL,
        LogLevel         VARCHAR(20)    NOT NULL,
        LogType          VARCHAR(30)    NOT NULL,      -- API | Error | Authentication | Application
        ControllerName   VARCHAR(100)   NULL,
        ActionName       VARCHAR(100)   NULL,
        ApiEndpoint      VARCHAR(500)   NULL,
        HttpMethod       VARCHAR(10)    NULL,
        RequestPayload   NVARCHAR(MAX)  NULL,          -- masked
        ResponsePayload  NVARCHAR(MAX)  NULL,          -- masked
        HttpStatusCode   INT            NULL,
        ResponseMessage  NVARCHAR(1000) NULL,
        ExecutionTimeMs  BIGINT         NULL,
        ExceptionMessage NVARCHAR(MAX)  NULL,
        StackTrace       NVARCHAR(MAX)  NULL,
        IpAddress        VARCHAR(64)    NULL,
        CreatedDate      DATETIME2(3)   NOT NULL CONSTRAINT DF_ApplicationLogs_CreatedDate DEFAULT (SYSDATETIME())
    );
    CREATE INDEX IX_ApplicationLogs_CreatedDate ON dbo.ApplicationLogs (CreatedDate DESC) INCLUDE (LogLevel, HttpStatusCode);
    CREATE INDEX IX_ApplicationLogs_Correlation ON dbo.ApplicationLogs (CorrelationId);
    CREATE INDEX IX_ApplicationLogs_User ON dbo.ApplicationLogs (UserId, CreatedDate DESC);
END
GO

/* Housekeeping: delete rows older than @Days (schedule with SQL Agent, e.g. nightly). */
CREATE OR ALTER PROCEDURE dbo.NFA_SP_PURGE_APPLICATION_LOGS
    @Days INT = 90
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Cutoff DATETIME2(3) = DATEADD(DAY, -ABS(@Days), SYSDATETIME());
    WHILE 1 = 1
    BEGIN
        DELETE TOP (5000) FROM dbo.ApplicationLogs WHERE CreatedDate < @Cutoff;
        IF @@ROWCOUNT = 0 BREAK;
    END
END
GO
