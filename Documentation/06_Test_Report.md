# 06 · Test & Verification Report

Executed on 01-Dec-2026 in a Linux build container (Node.js 22.23, npm 10.9). **Only what is listed here was executed.**

## 1. Automated checks
| Check | Command | Result |
|---|---|---|
| Unit tests (business rules, number-to-words, route mapping) | `npm test` | ✅ 3 files, **37 tests passed** |
| Production build | `npm run build` | ✅ Built, no warnings |
| Offline assets (no CDN, vendor files present) | `npm run verify:offline` | ✅ "no CDN references, all local vendor assets present" |

## 2. Browser tests (Playwright + Chromium, production build served by `vite preview`)
| Scenario | Result |
|---|---|
| All 10 routes rendered at **1440×900** and **390×844 (phone)** with zero console errors, zero page errors, zero failed requests | ✅ |
| No horizontal overflow on any page at both sizes | ✅ |
| Login: empty submit shows field validation; wrong password shows alert; valid login lands on Dashboard | ✅ |
| Packing Bag: Save Draft without OU → warning toast; fill fields → draft number generated; Submit with confirmation → success; attachments locked after submit | ✅ |
| Compose NFA: cost 125.75 Lacs → "One Crores Twenty Five Lacs Seventy Five Thousand Only"; ROI CAPEX without gain → "Please fill total gain and try again." | ✅ |
| My NFAs drawer opens; View loads the document | ✅ |
| Approval: Return without remarks → warning; Approve → success toast & card leaves Pending; TSM modal loads dealer address | ✅ |
| Peer review: reply with comments → success | ✅ |
| Logs: search returns grid rows | ✅ |
| Legacy URL `/mpReview.aspx` redirects to `/peer-review` | ✅ |
| User Maintenance (`/mentuser.aspx` → `/admin/users`): 8 users listed; empty Save → "numeric employee code" warning; create user → "Record successfully saved." (9 rows); authorisation toggle + Save → success; Code field disabled in edit | ✅ |
| Release Strategy (`/routing.aspx` → `/admin/release-strategy`): Search loads routing 3101 with 3 levels; Add 2 levels, duplicate approver blocked; Save → "Routing created successfully. Routing ID : 3103"; Swap approver → "All routing successfully restructured" and level 1 shows new approver; Delete → "Routing ID : 3103 deleted successfully." | ✅ |
| Both admin pages at 390×844: no horizontal overflow, no console errors | ✅ |
| Corporate restyle: all pages re-screenshotted at 1440×900 and 390×844 – zero console/page errors, no horizontal overflow; all flow tests above re-run and passing; `verify:offline` confirms IBM Plex fonts and brand images are served locally | ✅ |

## 3. Not yet tested (requires the customer environment)
* Opening/building inside Visual Studio 2022/2026 (no Windows/VS in the build container). The `.esproj` uses the standard
  `Microsoft.VisualStudio.JavaScript.Sdk`; see guide 01 Part B if VS asks for a different SDK version.
* Real Azure Entra ID sign-in (needs tenant/app registration) and real LDAP (needs AD).
* Every SQL statement and stored-procedure call against the real NFA database (no SQL Server available here) – see section 4.
* IIS/Linux deployment on target servers.

## 4. Back end (NFA.Api) – executed 01-Dec-2026, .NET SDK 8.0.134 on Ubuntu 24.04

**Important limitation:** the build container cannot reach nuget.org. The four NuGet packages (Microsoft.Data.SqlClient,
JwtBearer/IdentityModel, System.DirectoryServices.Protocols, Swashbuckle) were replaced **for verification only** by
compile-time stubs with the same public API. The stubs are not part of the delivery. Consequently the following were
**not** executed: real JWT signing/validation, real LDAP, real Entra ID validation, Swagger UI, and every database call.

| Check | Result |
|---|---|
| Full compile of all back-end sources (Release) | ✅ 0 errors, 0 warnings |
| Unit tests – the delivered `NFA.Api.Tests` sources, executed through a minimal xUnit-compatible runner | ✅ **35 passed** (1 real bug found and fixed: a `Bearer` token after `Authorization:` was not masked) |
| – covered | login order saved-credential → LDAP, legacy error messages/status codes, refresh-token rotation and revocation, admin role, log masking (JSON, key=value, bearer), HTML sanitiser, LDAP filter escaping, upload file signatures, JWT key validation, correlation id, exception → envelope (422 / 500 without internal details), React-field ⇄ `NFA_DOCUMENT_TRN` mapping, lenient JSON binding, NFA-number validation |
| Running API (HTTP, database deliberately unreachable) | ✅ `/api/health` → 503 envelope; protected endpoint without token → 401 envelope; unknown `/api/...` → 404 envelope; invalid login body → 400 with field errors; malformed JSON → 400 without parser details; 11th login in a minute → 429; correlation and security headers present |
| Log files | ✅ `API`, `Application`, `Error` daily files created; password shown as `***`; no clear-text password in any file |
| Browser (Playwright) – React build served by the API | ✅ Login form calls `POST /api/auth/ldap/login` and shows the API's 503 message; deep link without session returns to `/login` |
| Front end after switching to the live API | ✅ `npm test` 37 passed, `npm run build` OK |

**To do in the customer environment (in this order):** restore NuGet packages in Visual Studio and build; run `NFA.Api.Tests`
in Test Explorer; run SQL scripts 01–05 on a DEV copy of the database; log in with a saved credential and an AD account;
walk through compose → submit → approve / return / reject → re-submit → peer review → logs → user maintenance → routing,
comparing `NFA_FOR_APPROVAL`, `NFA_ACTION_APPROVERS`, `NFA_COMMUNICATION` rows with the legacy application.
