# 08 · Back end – architecture, authentication and security

## 1. Request flow
```
Browser (React + Axios) ──HTTPS──▶ NFA.Api (ASP.NET Core 8)
  ForwardedHeaders → CorrelationId → SecurityHeaders → Request/Response logging → Global exception handler
  → Routing → CORS → JWT authentication → Rate limiter → Authorisation (fallback = signed-in user, [FormPermission])
  → Controller → Service → DbExecutor (ADO.NET, parameters only) → SQL Server (legacy tables + stored procedures)
```
Every response is the envelope `{success,statusCode,message,data,errors,timestamp,correlationId}`; the HTTP status always equals `statusCode`.

## 2. Login (order preserved from nfaLogin.aspx)
1. **Encrypted saved credential** – `dbo.NFA_SP_USER_CRED_VALIDATE(@UserName,@Password)` decrypts and compares **inside SQL Server** and returns only the user id.
2. **Active Directory** – LDAP bind as `user@domain` (LDAPS 636), then reads `mail` by `sAMAccountName`, falling back to a `mail` filter. Filter input is RFC 4515 escaped.
3. **Profile** – active row in `NFA_USER_MASTER` where `NUM_USER_WITHOUT_DOMAIN` = part of the mail before `@`.
   Legacy messages kept: *"User credential error…"* (401) and *"User not found or not yet registered…"* (403).
4. **SSO** – the SPA signs in with MSAL and posts the **ID token** to `/api/auth/sso/exchange`; the API validates issuer, audience, signature (tenant keys) and lifetime, then maps the e-mail to the profile.

On success the API issues:
* an **access token** – JWT, HS256, 30 minutes, claims `uid, ucode, login, bus, ou, prg, utype, …`, kept **in memory** by the SPA;
* a **refresh token** – 64 random bytes, sent only as an `HttpOnly; Secure; SameSite=Strict; Path=/api/auth` cookie, stored as a SHA-256 hash in `NFA_REFRESH_TOKEN`, **single-use** (rotated at every refresh) and revoked at logout.

The user's identity (user id, OU, business…) is always taken from the token, never from request bodies.

## 3. Encrypted user name and password (requirement)
| Item | Design |
|---|---|
| Keys | Database master key → certificate `NFA_CRED_CERT` → symmetric key `NFA_CRED_KEY` (AES-256) |
| Stored | `NUC_USER_NAME_ENC`, `NUC_PASSWORD_ENC` = `ENCRYPTBYKEY(…, authenticator = user id)`; `NUC_USER_NAME_HASH` = SHA2-256 for lookup only |
| Decryption | Only inside `NFA_SP_USER_CRED_VALIDATE` (`WITH EXECUTE AS OWNER`). The API's DB user is **denied** direct access to `NFA_USER_CRED`, the key and the certificate |
| Lock-out | 5 wrong passwords → 15-minute lock (in the procedure) |
| Migration | Script 02 encrypts the legacy clear-text `NUC_PASSWORD` values and sets them to NULL |
| Set/reset | Admin screen → `PUT /api/admin/users/{id}/credential` → `NFA_SP_USER_CRED_SET` (encrypts in SQL Server) |
| Back-up | Back up the master key and certificate (script 02, section 6) and store them in the vault – without them encrypted values cannot be recovered |

Note: reversible encryption was requested. A one-way hash (e.g. PBKDF2) would be stronger if the business later agrees that stored passwords never need to be decrypted.

## 4. Data access
* One `DbExecutor` (ADO.NET, `Microsoft.Data.SqlClient` only in `SqlConnectionFactory`); every value is a parameter, IN-lists use one parameter per value.
* Legacy procedures reused unchanged: `CREATE_NFA_MASTER`, `UPDATE_NFA_MASTER`, `CREATE_NFA_FOR_APPROVAL(_DOA/_CS/_FUEL)`, `CREATE_CUSTOM_NFA_FOR_APPROVAL`, `ADD_RELEASE_STRATEGY`, `REMOVE_NFA`, `UPLOAD_FILE`, `CREATE_MAIL_TASK`, `CREATE_SWAP_ROUTING`, `MAINTAIN_RS_LEVEL`.
* Multi-statement actions (save/submit, approve, return, reject, forward, routing changes) run in **one transaction** (the legacy code had none). Mails are queued after commit.
* Strings default to `varchar` parameters to match the legacy columns.

## 5. Logging
| Where | What |
|---|---|
| `Logs/Application/Application-yyyy-MM-dd.txt` | General application events |
| `Logs/Error/Error-yyyy-MM-dd.txt` | Errors (with stack trace – server side only) |
| `Logs/API/API-yyyy-MM-dd.txt` | Every `/api` request/response: method, path, status, duration, user, IP, masked bodies |
| `Logs/Authentication/…` | Login success/failure, SSO, unregistered users |
| `dbo.ApplicationLogs` | Same API and error records, written by a background queue (never blocks a request) |

Masking removes values of `password, token, accessToken, refreshToken, idToken, authorization, cookie, secret…` and `Bearer …` before anything is written. Files older than `AppLogging:RetentionDays` are deleted. Each line carries the correlation id that the client also receives in `X-Correlation-ID`.

## 6. Other protections
Rate limiting (10 login attempts/min/IP, 300 API calls/min/user), security headers, HSTS, `Cache-Control: no-store` on API responses, upload extension + size + file-signature checks, stored rich text sanitised before it is returned for printing, configuration validated at start-up (the API will not start with placeholder secrets), Swagger disabled in Production.

## 7. Behaviour intentionally different from the legacy code
* The compose page could run more than one release procedure on a new submit (VB operator precedence); exactly one runs now.
* Approve/return/reject verify the task is still pending with the caller (409 otherwise) – the legacy code trusted the posted ids.
* A document can be read only by its initiator, its approvers, its reviewers, universal approvers and administrators.
