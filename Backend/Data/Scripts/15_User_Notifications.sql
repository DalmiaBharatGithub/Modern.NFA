/* =====================================================================================
   NFA.Api – 15 Notification bell (Requirement 5). Per-user read tracking over NFA_WORKFLOW_AUDIT.
   The notification feed is derived from the existing workflow audit; this table only records which
   audit rows each user has already seen, so no activity rows are duplicated per recipient.
   ===================================================================================== */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'dbo.NFA_NOTIFICATION_READ', N'U') IS NULL
BEGIN
	CREATE TABLE dbo.NFA_NOTIFICATION_READ
	(
		NNR_USER_ID   BIGINT       NOT NULL,
		NNR_AUDIT_ID  BIGINT       NOT NULL,   -- NFA_WORKFLOW_AUDIT.NWA_CODE
		NNR_READ_DATE DATETIME     NOT NULL CONSTRAINT DF_NFA_NOTIFICATION_READ_DATE DEFAULT (GETDATE()),
		CONSTRAINT PK_NFA_NOTIFICATION_READ PRIMARY KEY (NNR_USER_ID, NNR_AUDIT_ID)
	);
	CREATE INDEX IX_NFA_NOTIFICATION_READ_USER ON dbo.NFA_NOTIFICATION_READ (NNR_USER_ID);
END
GO
