/* =====================================================================================
   NFA.Api – 06 Firebase (FCM) web-push tokens. One row per browser; a token belongs to the last user who registered it.
   ===================================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'dbo.NFA_PUSH_TOKEN', N'U') IS NULL
BEGIN
	CREATE TABLE dbo.NFA_PUSH_TOKEN
	(
		NPT_ID            BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_NFA_PUSH_TOKEN PRIMARY KEY,
		NPT_USER_ID       BIGINT        NOT NULL,
		NPT_TOKEN         VARCHAR(512)  NOT NULL,
		NPT_USER_AGENT    VARCHAR(300)  NULL,
		NPT_CREATED_UTC   DATETIME2(0)  NOT NULL,
		NPT_LAST_SEEN_UTC DATETIME2(0)  NOT NULL
	);
	CREATE UNIQUE INDEX UX_NFA_PUSH_TOKEN_TOKEN ON dbo.NFA_PUSH_TOKEN (NPT_TOKEN);
	CREATE INDEX IX_NFA_PUSH_TOKEN_USER ON dbo.NFA_PUSH_TOKEN (NPT_USER_ID);
END
GO
