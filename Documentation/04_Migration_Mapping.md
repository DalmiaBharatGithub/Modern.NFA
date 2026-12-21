# 04 · Migration Mapping & Checklist

## 1. Legacy analysis summary
* **Technology:** ASP.NET Web Forms, **VB.NET**, .NET Framework 4.7.2, AdminLTE 3 + Bootstrap 4, jQuery, Select2, Summernote,
  ASMX web services (`WS/appService.asmx` ≈ 50 WebMethods), ADO.NET with inline SQL (`dbHelper`, `Class/mstrSQL.vb`) and
  stored procedure `UPLOAD_FILE`.
* **Session:** cookie `nfa_userInfo` (userID, userCode, userName, userBusiness, userOU, userPRG, display names, userType, userLogged);
  10-minute idle timeout in `Site.Master`.
* **Authentication:** `System.DirectoryServices.DirectoryEntry` LDAP bind, then lookup in `NFA_USER_MASTER`.
* **Authorisation:** `NFA_USER_AUTHORISATION` per form id; user type 4 = admin bypass.
* **Menu:** DB-driven (`NFA_MENU_GROUP`, `NFA_DOCUMENT_SCREEN`).
* **Migration risks found:** SQL built by string concatenation (SQL-injection risk) – to be replaced by parameterised
  queries/stored procedures; unsanitised HTML stored from Summernote (XSS) – sanitised in new UI and must be sanitised in API;
  synchronous `XMLHttpRequest` calls – replaced with async Axios; LDAP code is Windows-only – API will use
  `System.DirectoryServices.Protocols` for IIS + Linux.

## 2. Page mapping

| Legacy ASPX (code-behind / JS) | React page (route) | Phase-2 backend service | REST APIs (see 05_API_Contract) |
|---|---|---|---|
| `nfaLogin.aspx` (.vb) | `pages/auth/LoginPage.jsx` (`/login`) | `AuthService`, `LdapAuthenticator`, `EntraIdTokenValidator` | `POST /auth/ldap/login`, `POST /auth/sso/exchange`, `POST /auth/logout`, `GET /auth/me` |
| `Site.Master` menu/profile/pending | `layouts/MainLayout.jsx`, `Sidebar`, `Topbar` | `MenuService`, `DashboardService` | `GET /menu`, `GET /dashboard/pending-by-type` |
| *(new)* | `pages/dashboard/DashboardPage.jsx` (`/dashboard`) | `DashboardService` | `GET /dashboard/summary`, `/recent-documents` |
| `F1311461518131.aspx` (.vb) | `pages/nfa/ComposeNfaPage.jsx` (`/nfa/compose`) | `NfaDocumentService`, `RoutingService`, `AttachmentService` | `/nfa/documents*`, `/nfa/routing/preview`, `/attachments*` |
| `packingBag.aspx` + `JS/commercialService.js` | `CommercialNfaPage` key `packingBag` (`/commercial/packing-bag`) | `NfaDocumentService` | same as above |
| `fuelproc.aspx` | `CommercialNfaPage` key `fuelproc` (`/commercial/fuel-procurement`) | ″ | ″ |
| `commercialService.aspx` | `CommercialNfaPage` key `commercialService` (`/commercial/service`) | ″ | ″ |
| `CommercialRawMaterial.aspx` | `CommercialNfaPage` key `CommercialRawMaterial` (`/commercial/raw-material`) | ″ | ″ |
| `nfaApproval.aspx` + `JS/js_nfaApproval.js` | `pages/approval/NfaApprovalPage.jsx` (`/approvals`) | `ApprovalService`, `CollaborationService`, `TsmService` | `/approvals*`, `/collaborations*` |
| `mpReview.aspx` | `pages/review/PeerReviewPage.jsx` (`/peer-review`) | `PeerReviewService` | `/peer-reviews*` |
| `logs.aspx` + filters JS | `pages/logs/NfaLogsPage.jsx` (`/reports/logs`) | `NfaLogService` | `POST /nfa-logs/search`, `GET /nfa-logs/user-context` |
| `mentuser.aspx` (.vb) | `pages/admin/UserMaintenancePage.jsx` (`/admin/users`) | `UserAdminService`, `AuthorisationService` | `/admin/users*`, `/lookups/businesses`, `/user-types`, `/designations` |
| `routing.aspx` + `JS/js_Routing.js` | `pages/admin/RoutingPage.jsx` (`/admin/release-strategy`) | `ReleaseStrategyService` | `/admin/routings*` |
| HR menu / HR screens | **Removed** | – | – |
| `genericID_maintenance.aspx` | **Excluded** | – | – |

Old URLs such as `/nfaApproval.aspx` automatically redirect to the new routes (`routes/routePaths.js → LEGACY_REDIRECTS`).

## 3. Concept mapping

| Legacy ASP.NET Framework | New ASP.NET Core / React |
|---|---|
| ASPX page + UpdatePanel postback | React page component + async Axios call |
| Code-behind (`*.aspx.vb`) | Backend service class (C#) behind a controller |
| ASMX `WebMethod` (`appService.asmx/...`) | One REST endpoint per function, standard JSON envelope |
| Cookie `nfa_userInfo` | Entra ID / app **JWT access token in memory** + HttpOnly Secure refresh cookie; profile from `GET /auth/me` |
| `Request.Cookies("…")("userID")` in every page | `useAuth()` hook / `User` claims in API |
| `dbHelper.SelectData(sql)` / `executeDML` | Repository layer with **parameterised** ADO.NET/Dapper, async, transactions; existing stored procedures reused |
| `messageClass.generateMessage` / `MessageBox()` / `alert()` | Central toast service + confirm dialog |
| Server-side `mandatoryFields` / JS checks | `utils/validators.js` (client) **and** FluentValidation/DataAnnotations (server) |
| Summernote rich text | Built-in `RichTextEditor` + allow-list `sanitizeHtml` |
| Select2 multi-select | `MultiSelect` component |
| GridView | `DataTable` (sort, search, paging, mobile cards) |
| AdminLTE layout | Custom Bootstrap 5 design system (`styles/*.css`) |
| `Response.Redirect("nfaLogin.aspx")` | `ProtectedRoute` + `nfa:session-expired` event |
| `getMy_authorisation()` | `usePermissions(formId)` + `PermissionGate`; `[Authorize(Policy=…)]` in API |
| `ScriptManager.RegisterStartupScript` | React state |

## 4. Migration checklist

| # | Item | Status |
|---|---|---|
| 1 | Analyse legacy pages, code-behind, JS, ASMX, SQL | ✅ Done |
| 2 | React project structure, Axios client, env config, VS `.esproj` + `.sln` | ✅ Done |
| 3 | Offline Bootstrap 5 + Font Awesome 6 (CSS, JS, WOFF2) | ✅ Done, verified |
| 4 | Login page – LDAP + Azure SSO (MSAL, demo mode until configured) | ✅ Front end done |
| 5 | Dashboard (new landing page) | ✅ Done |
| 6 | Remove Human Resource menu | ✅ Done |
| 7 | F1311461518131 Compose NFA | ✅ Done (UI + rules; mock data) |
| 8 | packingBag / fuelproc / commercialService / CommercialRawMaterial | ✅ Done |
| 9 | nfaApproval (approve/return/reject/forward/collaboration/SME/TSM/review/files) | ✅ Done |
| 10 | mpReview | ✅ Done |
| 11 | logs | ✅ Done (+ CSV download) |
| 12 | Toasts, confirmations, loaders, empty states, responsive & fluid type | ✅ Done |
| 13 | Unit tests for business rules | ✅ 37 tests passing |
| 13a | mentuser – User Maintenance (list, create, edit, authorisation) | ✅ Done |
| 13b | routing – Release Strategy (search, add, save, delete, switch/add/remove approver) | ✅ Done |
| 14 | ASP.NET Core Web API + Swagger + DI + global exception handling | ⏳ Phase 2 |
| 15 | LDAP (Protocols) + Entra ID JWT validation + role/form policies + rate limiting | ⏳ Phase 2 |
| 16 | Request/response logging – daily text files + `ApplicationLogs` table + SQL script | ⏳ Phase 2 |
| 17 | Repositories with parameterised SQL / existing stored procedures | ⏳ Phase 2 |
| 18 | E-mail notifications (`mailService`) | ⏳ Phase 2 |
| 19 | Switch UI to live API, integration & UAT | ⏳ Phase 3 |


## Back-end mapping (legacy → NFA.Api)
| Legacy | New |
|---|---|
| `nfaLogin.aspx` (auth_SavedCRED, IsValidActiveDirectoryUser_1/_2, getEmail, cookie `nfa_userInfo`) | `AuthService`, `SqlCredentialStore`, `LdapAuthenticator`, `UserDirectory`, JWT + refresh cookie |
| `Site.Master` (menu, pending bell) | `MenuService`, `DashboardService.PendingByType` |
| `F1311461518131.aspx.vb`, `appService.createNFA_Master` | `NfaDocumentService` (save / submit / resubmit / delete / routing preview / report) |
| `packingBag`, `fuelproc`, `commercialService`, `CommercialRawMaterial` | same service; screen resolved via `NFA_DOCUMENT_SCREEN` (`ScreenResolver`) |
| `appService.Process_Approval / Process_Return / Process_Reject / AddAdditional_Approver / generatePeer_Click / TSMAddressUpdate` | `ApprovalService` |
| `mpReview.aspx`, `submitComments_Click`, `checkComments_Submit` | `PeerReviewService` |
| `logs.aspx` (`mstrSQL.getLogData`) | `NfaLogService` (all filters parameterised) |
| `mentuser.aspx` | `UserAdminService` (+ encrypted credential) |
| `routing.aspx`, `saveRouting`, `deleteRouting`, `SwapApprover`, `addApprover` | `RoutingAdminService` |
| `btnUpload_Click`, `UPLOAD_FILE`, `genDownloadFile`, `removeAttachment` | `AttachmentService` |
| `mailClass.createTask` + `eMail.process_email_O365` | `NotificationService` (queue) + `MailDispatchService` (optional SMTP sender) |
| `dbHelper.vb` (string-built SQL) | `DbExecutor` (parameters only, transactions) |
| `NFA_DB_ERROR_LOGS` / `logClass` | Daily text logs + `dbo.ApplicationLogs` |
