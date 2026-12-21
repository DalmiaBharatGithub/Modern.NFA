# 01 · Visual Studio Development Guide (explained like you're 10)

> **The big idea:** our app has two halves.
> The **front end** (React) is the part you *see* – buttons, forms, pages. It runs in the browser.
> The **back end** (ASP.NET Core Web API) is the *kitchen* – it talks to the database and checks passwords.
> Today you get the front end. It comes with a pretend kitchen (**mock data**) so every page works without a database.
> When the real back end is ready (phase 2), we flip one switch and the front end uses it instead.

---

## Part A – Install the tools (once per computer)

| # | Install | Why | How to check |
|---|---|---|---|
| 1 | **Visual Studio 2022 (17.10 or newer)** or **Visual Studio 2026** | The editor | Help → About |
| 2 | In the Visual Studio Installer tick workloads **"ASP.NET and web development"** and **"Node.js development"** | Gives VS the JavaScript project type (`.esproj`) and, later, the .NET Web API tools | Installer → Modify |
| 3 | **Node.js 20 LTS or 22 LTS** (https://nodejs.org) | Runs the React tools (npm, Vite) | `node -v` in a terminal |
| 4 | *(Phase 2)* **.NET 8 SDK** (comes with VS) | Builds the Web API | `dotnet --version` |
| 5 | *(Optional)* Microsoft Edge or Chrome | Debugging | – |

> 🧒 Think of Node.js as the "engine" and npm as the "app store" that fetches the parts React needs.

**Behind a proxy?** Run once in a terminal: `npm config set proxy http://proxy:port` and `npm config set https-proxy http://proxy:port`.

---

## Part B – Open the project

1. Unzip `NFA.Modern.zip` to a short path, e.g. `C:\Src\NFA.Modern` (long paths can break npm on Windows).
2. Double-click **`NFA.sln`** (or *File → Open → Project/Solution*).
3. Solution Explorer shows **NFA.Web** (the React project). The first time, VS runs `npm install` for you
   (see *Output → npm*). Wait until it says it finished – it can take 1–3 minutes.
   - If it does not start automatically: right-click **npm** under NFA.Web → **Install npm packages**,
     or open *View → Terminal* and type `cd Frontend` then `npm install`.

> **If VS says the JavaScript SDK version cannot be found:** open `Frontend/NFA.Web.esproj` and change the number in
> `Microsoft.VisualStudio.JavaScript.Sdk/1.0.1738743` to the version VS offers (or create a new empty
> "React and ASP.NET Core" project once – VS downloads the SDK – and copy its version). Alternative that always works:
> *File → Open → Folder…* and pick the `Frontend` folder.

---

## Part C – Run and debug (development mode)

1. Make sure **NFA.Web** is the startup project (right-click → *Set as Startup Project*).
2. In the toolbar choose the launch profile **"NFA Web (Edge)"** or **"NFA Web (Chrome)"**.
3. Press **F5** (debug) or **Ctrl+F5** (run without debugger).
   - VS runs `npm run dev` → Vite starts on **http://localhost:5173** → the browser opens.
4. Sign in:
   - **LDAP demo:** any user name + any password with 4 or more characters.
   - **SSO demo:** click *Sign in with Microsoft (Azure SSO)*.
5. **Set a breakpoint:** open e.g. `src/pages/nfa/ComposeNfaPage.jsx`, click in the grey margin next to `const onDraft = …`,
   then click **Save Draft** in the browser. VS stops on that line – hover variables to see their values. 🎯
6. **Hot reload:** change some text in a `.jsx` file and save – the browser updates instantly, no restart needed.

> 🧒 If port 5173 is "already in use", someone else is using that door. Close the other terminal, or change
> `VITE_DEV_PORT` in `.env` **and** the URL in `Frontend/.vscode/launch.json`.

### Useful commands (Terminal inside VS: *View → Terminal*, then `cd Frontend`)

| Command | What it does |
|---|---|
| `npm run dev` | Start the development server |
| `npm test` | Run the unit tests (37 tests) – also visible in *Test Explorer* |
| `npm run build` | Create the production files in `dist/` (also runs on **Build → Build Solution**) |
| `npm run verify:offline` | Prove no CDN links are used (run after build) |
| `npm run preview` | Serve the built `dist/` like a real server on http://localhost:4173 |

---

## Part D – Settings (the `.env` file)

`Frontend/.env` holds safe defaults. For **your own machine** create `Frontend/.env.local` (it is git-ignored):

```ini
VITE_USE_MOCK_API=true             # true = pretend kitchen, false = real API
VITE_API_BASE_URL=/api             # where the API lives (proxied in dev)
VITE_API_PROXY_TARGET=https://localhost:7180   # dev-time address of the ASP.NET Core API
VITE_AZURE_CLIENT_ID=<front-end app registration id>
VITE_AZURE_TENANT_ID=<your Entra tenant id>
VITE_AZURE_API_SCOPE=api://<api-app-id>/access_as_user
VITE_IDLE_TIMEOUT_SECONDS=600       # same 10-minute timeout as the old Site.Master
```
Restart `npm run dev` after editing `.env*` files. Never put passwords or secrets in these files – everything in
them is visible in the browser.

### Turning on real Azure SSO (Microsoft Entra ID)
1. Azure portal → *Microsoft Entra ID → App registrations → New registration* → name **NFA-Web**.
2. Platform **Single-page application**, redirect URIs: `http://localhost:5173/login` (dev) and `https://<your-host>/login` (prod).
3. Copy **Application (client) ID** and **Directory (tenant) ID** into `.env.local`.
4. (Phase 2) Register **NFA-API**, *Expose an API* → scope `access_as_user`; grant NFA-Web permission to it; put the scope in `VITE_AZURE_API_SCOPE`.
5. Restart `npm run dev` – the demo note under the SSO button disappears and the button redirects to Microsoft.

---

## Part E – Running the front end **and** the back end together

The back end is the ASP.NET Core 8 Web API project **NFA.Api** in `Backend/` (its own solution is `Backend/Application.sln`;
the root `NFA.sln` contains NFA.Api, NFA.Api.Tests and NFA.Web together).

**Step 1 – Prepare the database (once, by the DBA).** Run the scripts in `Backend/Data/Scripts` in order on the NFA database:

| Script | What it does |
|---|---|
| `01_ApplicationLogs.sql` | Creates the `ApplicationLogs` table (API request/response + error log) and a purge procedure |
| `02_Credential_Encryption.sql` | Master key → certificate → AES-256 key; adds encrypted columns to `NFA_USER_CRED`; creates `NFA_SP_USER_CRED_VALIDATE` / `_SET`; encrypts existing clear-text passwords. **Replace the master-key password placeholder first and back up the key afterwards.** |
| `03_RefreshTokens.sql` | Table for hashed refresh tokens |
| `04_Forms_Seed.sql` | Registers `mentuser` and `routing` in `NFA_FORMS` |
| `05_App_Login_Permissions.sql` | Least-privilege DB user for the API |

**Step 2 – Give the API its secrets (never in appsettings.json).** In Visual Studio right-click **NFA.Api → Manage User Secrets** and paste:
```json
{
  "ConnectionStrings": { "NfaDb": "Server=YOURSQL;Database=NFA;User Id=nfa_api;Password=...;Encrypt=True;TrustServerCertificate=True" },
  "Jwt": { "SigningKey": "any-random-string-of-at-least-32-characters" }
}
```
(Command line: `dotnet user-secrets set "ConnectionStrings:NfaDb" "..."` inside `Backend`.)
In Development `Ldap:Enabled` is `false` (only encrypted saved credentials work). On a domain-joined PC set it to `true` in `appsettings.Development.json` to test AD login.

**Step 3 – Start both projects.** Right-click the solution → **Configure Startup Projects… → Multiple startup projects** →
**NFA.Api = Start**, **NFA.Web = Start**. Press **F5**.
* API: `https://localhost:7180`, Swagger: `https://localhost:7180/swagger` (click **Authorize**, paste the `accessToken` from `POST /api/auth/ldap/login`).
* UI: `http://localhost:5173`. Vite forwards every `/api/*` call to the API, so there is no CORS problem.

**Step 4 – Mock or live?** `Frontend/.env` now has `VITE_USE_MOCK_API=false` (live API). To demo the UI without a database,
create `Frontend/.env.local` with `VITE_USE_MOCK_API=true`.

**Step 5 – Tests.** *Test → Test Explorer → Run All* runs `NFA.Api.Tests` (xUnit). Front-end tests: `cd Frontend && npm test`.

### Where things live in the back end
```
Backend/
├── Program.cs          Start-up: options, DI, JWT, CORS, rate limits, Swagger, middleware order
├── Controllers/        One endpoint per function, all return the standard envelope
├── Interfaces/         Contracts (services, data access, authentication, logging)
├── Services/           Business logic ported from the VB.NET pages / appService.asmx
├── DTOs/  Payload/     Response shapes / request bodies (validated)
├── Models/             Envelope, exceptions, options, constants, JSON converters
├── Data/               ADO.NET executor (parameterised SQL only) + Scripts/*.sql
├── Authentication/     JWT, LDAP, Entra ID, encrypted credential store, form permissions
├── Logging/            Correlation id, global exception handler, request/response log, masking, daily files, DB log writer
└── Tests/NFA.Api.Tests xUnit tests
```

---

## Part F – How the code is organised (so you know where to look)

```
src/
├── main.jsx / App.jsx        start-up: providers (auth, toasts, confirm) + router
├── routes/                   URL → page map, login guard, permission guard, legacy *.aspx redirects
├── layouts/MainLayout.jsx    sidebar + top bar + footer + 10-minute idle timer
├── pages/                    one folder per screen (dashboard, nfa, commercial, approval, review, logs, auth)
├── components/common/        reusable UI: Modal, DataTable, MultiSelect, RichTextEditor, toasts…
├── components/nfa/           NFA building blocks: My-NFA drawer, attachments, approvals table…
├── services/                 the ONLY place that talks to the server
│   ├── api/httpClient.js     Axios instance: token, correlation id, error handling, 401 refresh
│   ├── api/apiEndpoints.js   every REST URL in one file
│   └── *Service.js           nfaService, approvalService… (mock or real, chosen by VITE_USE_MOCK_API)
├── hooks/                    useNfaDocument (shared compose logic), useIdleTimeout, usePermissions…
├── utils/validators.js       business rules copied from the old VB code (with unit tests)
├── mocks/                    demo data used in mock mode
└── styles/                   design system (fluid fonts with clamp(), colours, components)
```

> 🧒 Rule of thumb: **pages** show things, **services** fetch things, **utils** check things.

---

## Part G – Troubleshooting

| Problem | Fix |
|---|---|
| `npm` is not recognised | Install Node.js, then restart VS |
| `npm install` fails with ETIMEDOUT / certificate errors | Configure the proxy (Part A) or `npm config set cafile <corporate-root.pem>` |
| Blank page, console says *Failed to fetch dynamically imported module* | Stop and restart `npm run dev`; hard-refresh the browser (Ctrl+F5) |
| Icons show as squares | Run `npm run copy:vendor` to restore `public/assets/vendor` |
| SSO button returns *AADSTS50011 redirect URI mismatch* | Add the exact URL (incl. `/login`) as SPA redirect URI in Azure |
| You are logged out after 10 minutes | Expected – legacy idle timeout. Change `VITE_IDLE_TIMEOUT_SECONDS` |
