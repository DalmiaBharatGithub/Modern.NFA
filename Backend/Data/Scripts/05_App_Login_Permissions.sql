/* =====================================================================================
   NFA.Api – 05 Least-privilege database user for the API.
   Replace the login name; create the login itself on the server with a strong password
   (store it only in the server's environment / secret store, never in appsettings.json).
   ===================================================================================== */
-- CREATE LOGIN [nfa_api] WITH PASSWORD = '<<SET_BY_DBA>>', CHECK_POLICY = ON;   -- run in master
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'nfa_api')
    CREATE USER [nfa_api] FOR LOGIN [nfa_api];
GO
ALTER ROLE db_datareader ADD MEMBER [nfa_api];
ALTER ROLE db_datawriter ADD MEMBER [nfa_api];
GRANT EXECUTE TO [nfa_api];                                  -- legacy procedures + new NFA_SP_* procedures
GO
-- The API must not read or write credential ciphertext directly: only through the procedures
-- and the status view dbo.NFA_V_USER_CRED_STATUS (same owner → ownership chaining).
DENY SELECT, INSERT, UPDATE, DELETE ON dbo.NFA_USER_CRED TO [nfa_api];
-- The key and certificate are used inside EXECUTE AS OWNER procedures; no direct permission for the app user.
DENY VIEW DEFINITION ON CERTIFICATE::NFA_CRED_CERT TO [nfa_api];
DENY VIEW DEFINITION ON SYMMETRIC KEY::NFA_CRED_KEY TO [nfa_api];
GO
