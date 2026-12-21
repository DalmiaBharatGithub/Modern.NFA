# NFA (Notes For Approval) – Modernisation

Replacement of the legacy **ASP.NET Web Forms (.NET Framework 4.7, VB.NET)** NFA application with
**React 18 + Bootstrap 5** (front end) and **ASP.NET Core 8 Web API** (back end).

| Part | Deliverable | Status |
|---|---|---|
| Front end | React 18 + Bootstrap 5 – every in-scope page, dashboard, LDAP + Azure SSO login, corporate design | Delivered |
| Back end | ASP.NET Core 8 Web API (`Backend/`) – JWT, LDAP, Entra ID, encrypted saved credentials, logging (files + DB), Swagger, SQL scripts | **Delivered (this package)** |
| Integration | UI calls the API (`VITE_USE_MOCK_API=false`); mock mode still available | Delivered – UAT against the real database pending |

## What is in this folder

```
NFA.Modern/
├── NFA.sln                         All projects (NFA.Api, NFA.Api.Tests, NFA.Web)
├── Backend/
│   ├── Application.sln             Back-end solution (+ front end)
│   ├── Program.cs
│   ├── Controllers/ Interfaces/ Services/ DTOs/ Models/ Data/ Payload/ Authentication/ Logging/
│   ├── Data/Scripts/               01–05 SQL scripts (logs table, credential encryption, refresh tokens, forms, permissions)
│   ├── Tests/NFA.Api.Tests/        xUnit tests
│   └── appsettings*.json           Placeholders only – secrets via user-secrets / environment variables
├── Frontend/                       React app (NFA.Web.esproj)
└── Documentation/                  01 VS guide · 02 BRD · 03 Deployment (IIS & Linux) · 04 Migration mapping ·
                                    05 API contract · 06 Test report · 07 Design system · 08 Back-end architecture & security
```

## Quick start
1. DBA runs `Backend/Data/Scripts/01…05` on a DEV copy of the NFA database (read the header of script 02 first).
2. Open `NFA.sln` in Visual Studio 2022/2026, set **NFA.Api → Manage User Secrets** (connection string + 32-char JWT key).
3. Multiple startup projects: NFA.Api + NFA.Web → **F5**. UI `http://localhost:5173`, Swagger `https://localhost:7180/swagger`.

UI demo without a database: create `Frontend/.env.local` with `VITE_USE_MOCK_API=true`, then `npm run dev`.
Full steps: `Documentation/01_VS_Development_Guide.md` (Part E).

## Scope decisions (from the request)
* In scope pages: `F1311461518131.aspx`, `packingBag.aspx`, `fuelproc.aspx`, `commercialService.aspx`,
  `CommercialRawMaterial.aspx`, `nfaApproval.aspx`, `mpReview.aspx`, `logs.aspx`, `mentuser.aspx`, `routing.aspx` + **new Dashboard** (landing page) + **new Login** (LDAP & Azure SSO).
* **Removed:** Human Resource menu. **Excluded:** `genericID_maintenance.aspx`.
* AdminLTE, jQuery, Select2 and Summernote are **not** used. Bootstrap 5 + custom CSS only; all assets local.
* **Mandatory look & feel:** Dalmia Bharat corporate portal style – IBM Plex Sans / Condensed, `#1e5d92` accent, `#003b5e` sidebar, corporate sign-in page with plant background (see `Documentation/07_Design_System.md`).
