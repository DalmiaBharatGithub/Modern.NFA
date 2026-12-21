# 03 · Deployment Guide – Windows IIS and Linux

This guide covers the **React front end (ready now)** and the **ASP.NET Core API (phase 2)**, so the servers can be
prepared once. Recommended topology – one host name, API under `/api`:

```
https://nfa.company.com/          → React static files (dist/)
https://nfa.company.com/api/...   → ASP.NET Core Web API (Kestrel)
https://nfa.company.com/swagger   → Swagger UI (restrict to internal network / non-prod)
```
Same origin ⇒ no CORS issues, cookies stay first-party, simplest certificates.

---

## 1. Build the front end (any machine with Node.js)

```bash
cd Frontend
npm ci                       # exact versions from package-lock.json
# Set production values (or put them in .env.production before building):
#   VITE_USE_MOCK_API=false  VITE_API_BASE_URL=/api
#   VITE_AZURE_CLIENT_ID=...  VITE_AZURE_TENANT_ID=...  VITE_AZURE_API_SCOPE=...
#   VITE_ENV_LABEL=          (empty in production; e.g. UAT on test servers)
#   VITE_BASE_PATH=/         (or /nfa/ if hosted as a sub-application)
npm run build
npm run verify:offline       # must print OK
```
Output: `Frontend/dist/` (index.html, assets/, assets/vendor/… and web.config). **Vite settings are baked in at build
time** – build once per environment (DEV/UAT/PROD) or use the same build with identical settings.

> Keep `VITE_USE_MOCK_API=true` only for a demo server without the API.

---

## 2. Windows Server + IIS

### 2.1 Prerequisites
| Item | Notes |
|---|---|
| Windows Server 2019 / 2022 / 2025 | |
| IIS role | `Install-WindowsFeature Web-Server,Web-Static-Content,Web-Default-Doc,Web-Http-Errors,Web-Http-Redirect,Web-Stat-Compression,Web-Dyn-Compression,Web-Filtering,Web-Mgmt-Console` |
| **URL Rewrite 2.1** | Required for the SPA fallback (download from iis.net "URL Rewrite") |
| *(Phase 2)* **ASP.NET Core Hosting Bundle 8.x** | Install **after** IIS, then `iisreset` |
| *(Optional)* Application Request Routing 3.0 | Only if the API runs on another server and IIS must proxy `/api` |
| TLS certificate | From your internal CA or public CA, imported to *Local Machine → Personal* |

### 2.2 Deploy the front end
1. Create folder `D:\Sites\NFA\web` and copy **everything inside** `dist\` into it (including `web.config`).
2. IIS Manager → *Application Pools* → **Add**: name `NFA_Web`, .NET CLR version **No Managed Code**, pipeline Integrated.
3. *Sites* → **Add Website**: name `NFA`, physical path `D:\Sites\NFA\web`, pool `NFA_Web`,
   binding **https**, port 443, host name `nfa.company.com`, select the certificate. Add an **http** binding only if you
   also add an HTTP→HTTPS redirect rule.
4. Permissions: give `IIS AppPool\NFA_Web` **Read & execute** on `D:\Sites\NFA\web`.
5. Browse `https://nfa.company.com` → login page appears. Refresh on `/approvals` must still work (proves URL Rewrite).

The shipped `web.config` already contains: SPA fallback (excluding `/api` and `/swagger`), MIME types for
`.woff/.woff2/.json`, `index.html` no-cache, and security headers.

**HTTP→HTTPS redirect (optional)** – add inside `<rules>` before the SPA rule:
```xml
<rule name="Force HTTPS" stopProcessing="true">
  <match url="(.*)" />
  <conditions><add input="{HTTPS}" pattern="off" /></conditions>
  <action type="Redirect" url="https://{HTTP_HOST}/{R:1}" redirectType="Permanent" />
</rule>
```

**Hosting under a virtual directory** (e.g. `https://intranet/nfa/`): build with `VITE_BASE_PATH=/nfa/`, create an
*Application* `nfa` under the site, and change the rewrite action to `url="/nfa/index.html"`.

### 2.3 Deploy the API (recommended: one IIS site serves UI + API)
All API routes already start with `/api`, so **do not** create an IIS sub-application called `api` (that would give `/api/api/...`).
The API can host the React build itself:

1. Install the **ASP.NET Core 8 Hosting Bundle** on the server, then `iisreset`.
2. Publish: right-click **NFA.Api → Publish → Folder** (Release, net8.0, Framework-dependent, win-x64) or
   `dotnet publish Backend/NFA.Api.csproj -c Release -o D:\Sites\NFA`.
3. Build the front end (section 1) and copy **the contents of** `Frontend/dist` into `D:\Sites\NFA\wwwroot`.
   The API serves `index.html` for every non-API URL (client routing) and returns JSON 404 for unknown `/api/...` URLs.
   (Delete the `web.config` that comes from `Frontend/dist`; the one produced by `dotnet publish` must stay in the site root.)
4. Site `NFA` → physical path `D:\Sites\NFA`, application pool `NFA` = **No Managed Code**, Start Mode *AlwaysRunning*.
   Identity: a domain service account if SQL uses Windows authentication; otherwise ApplicationPoolIdentity.
5. Secrets as environment variables in the published `web.config` (or the pool's environment / a vault) – never in `appsettings.json`:
```xml
<aspNetCore processPath="dotnet" arguments=".\NFA.Api.dll" stdoutLogEnabled="false" stdoutLogFile=".\logs\stdout" hostingModel="inprocess">
  <environmentVariables>
    <environmentVariable name="ASPNETCORE_ENVIRONMENT" value="Production" />
    <environmentVariable name="ConnectionStrings__NfaDb" value="Server=...;Database=NFA;User Id=nfa_api;Password=...;Encrypt=True" />
    <environmentVariable name="Jwt__SigningKey" value="(64 random characters)" />
    <environmentVariable name="Application__TsmUserTypeId" value="(legacy TSM user type)" />
    <environmentVariable name="Application__TsmDocumentTypeId" value="(legacy TSMDOC_ID)" />
  </environmentVariables>
</aspNetCore>
```
   Restrict the `web.config` NTFS ACL to the pool identity and administrators.
   The API **refuses to start** if the connection string or signing key is still a placeholder.
6. Folder permissions for the pool identity: `D:\Sites\NFA\Logs` = Modify (daily files `Application`, `Error`, `API`, `Authentication`). Everything else Read & execute.
7. Settings to review in `appsettings.Production.json`: `Ldap` (server, port 636, domain, search base), `AzureAd` (enable + tenant/client ids),
   `Cors:AllowedOrigins` (only needed if the UI is on another host), `Notifications` (SMTP relay; set `DispatchEnabled=false`
   if the existing mail job still sends from `NFA_COMMUNICATION`), `Application:SiteAddress`, `ReverseProxy:KnownProxies`.
8. Connectivity: SQL `Test-NetConnection sqlserver -Port 1433`; LDAPS `Test-NetConnection dc01 -Port 636` (import the AD root CA);
   SSO: API server needs outbound HTTPS to `login.microsoftonline.com` (signing keys).
9. NFA numbers contain `/`; the UI sends them URL-encoded (`%2F`). IIS passes these through by default – do not enable rules that decode or block `%2F`.
10. Checks: `https://nfa.company.com/api/health` → `{"success":true,...}`; Swagger is **off** in Production (`Swagger:Enabled`).

### 2.4 IIS troubleshooting
| Symptom | Cause / fix |
|---|---|
| 404 on refresh of `/approvals` | URL Rewrite not installed or `web.config` missing |
| 500.19 on site start | URL Rewrite module missing (the `<rewrite>` section is unknown) |
| Icons are squares | `.woff2` MIME type missing – keep the `staticContent` block |
| 500.30 / 502.5 on `/api` | Hosting Bundle missing or wrong .NET runtime; set `stdoutLogEnabled="true"` temporarily and read `logs\stdout*` |
| 500.31 | Runtime version not found – install matching Hosting Bundle |
| LDAP "server is not operational" | Firewall 389/636, wrong domain/DC in settings, certificate trust for LDAPS |
| Users see an old UI after deployment | Browser cached `index.html` – the shipped config disables caching for it; ask users for Ctrl+F5 once |

---

## 3. Linux (Ubuntu 22.04/24.04 LTS or RHEL 9 recommended) – Nginx + systemd

### 3.1 Install
```bash
# Ubuntu
sudo apt update && sudo apt install -y nginx
# Phase 2: ASP.NET Core runtime 8
sudo apt install -y aspnetcore-runtime-8.0        # RHEL: sudo dnf install aspnetcore-runtime-8.0
```

### 3.2 Deploy the front end
```bash
sudo mkdir -p /var/www/nfa/web
sudo rsync -a --delete Frontend/dist/ /var/www/nfa/web/     # web.config is ignored by Nginx (harmless)
sudo chown -R root:www-data /var/www/nfa/web && sudo chmod -R 755 /var/www/nfa/web
```

### 3.3 Nginx site – `/etc/nginx/sites-available/nfa` (RHEL: `/etc/nginx/conf.d/nfa.conf`)
```nginx
server {
    listen 80;
    server_name nfa.company.com;
    return 301 https://$host$request_uri;
}

server {
    listen 443 ssl http2;
    server_name nfa.company.com;

    ssl_certificate     /etc/ssl/nfa/nfa.crt;
    ssl_certificate_key /etc/ssl/nfa/nfa.key;
    ssl_protocols TLSv1.2 TLSv1.3;
    ssl_prefer_server_ciphers on;

    root  /var/www/nfa/web;
    index index.html;
    client_max_body_size 12m;            # 10 MB attachments + multipart overhead

    add_header X-Content-Type-Options nosniff always;
    add_header X-Frame-Options DENY always;
    add_header Referrer-Policy strict-origin-when-cross-origin always;
    add_header Strict-Transport-Security "max-age=31536000" always;

    gzip on;
    gzip_types text/css application/javascript application/json image/svg+xml;

    # Hashed assets can be cached for a long time
    location /assets/ {
        expires 30d;
        add_header Cache-Control "public, immutable";
        try_files $uri =404;
    }

    # index.html must never be cached
    location = /index.html {
        add_header Cache-Control "no-store, no-cache, must-revalidate";
    }

    # Phase 2: reverse proxy to Kestrel
    location /api/ {
        proxy_pass         http://127.0.0.1:5000;
        proxy_http_version 1.1;
        proxy_set_header   Host $host;
        proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header   X-Forwarded-Proto $scheme;
        proxy_set_header   X-Correlation-ID $request_id;
        proxy_read_timeout 120s;
    }
    location /swagger {                  # restrict or remove in production
        allow 10.0.0.0/8; deny all;
        proxy_pass http://127.0.0.1:5000;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-Proto $scheme;
    }

    # SPA fallback – every other route serves index.html
    location / {
        try_files $uri $uri/ /index.html;
    }
}
```
```bash
sudo ln -s /etc/nginx/sites-available/nfa /etc/nginx/sites-enabled/nfa   # Ubuntu only
sudo nginx -t && sudo systemctl reload nginx
# RHEL with SELinux, allow proxying to Kestrel:
sudo setsebool -P httpd_can_network_connect 1
```

### 3.4 API as a systemd service
```bash
dotnet publish NFA.Api -c Release -r linux-x64 --self-contained false -o ./publish
sudo useradd -r -s /usr/sbin/nologin nfa
sudo mkdir -p /opt/nfa/api /var/log/nfa
sudo rsync -a ./publish/ /opt/nfa/api/
sudo chown -R nfa:nfa /opt/nfa/api /var/log/nfa && sudo chmod 750 /var/log/nfa
```
`/etc/systemd/system/nfa-api.service`
```ini
[Unit]
Description=NFA ASP.NET Core Web API
After=network-online.target
Wants=network-online.target

[Service]
User=nfa
Group=nfa
WorkingDirectory=/opt/nfa/api
ExecStart=/usr/bin/dotnet /opt/nfa/api/NFA.Api.dll
Restart=always
RestartSec=10
KillSignal=SIGINT
SyslogIdentifier=nfa-api
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://127.0.0.1:5000
Environment=DOTNET_PRINT_TELEMETRY_MESSAGE=false
# Secrets: keep them in a root-owned file (chmod 600), never in git
EnvironmentFile=/etc/nfa/nfa-api.env
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full
ReadWritePaths=/var/log/nfa

[Install]
WantedBy=multi-user.target
```
`/etc/nfa/nfa-api.env` (`sudo chmod 600`, owner root):
```ini
ConnectionStrings__NfaDb=Server=sql01;Database=NFA;User Id=nfa_app;Password=***;Encrypt=True;TrustServerCertificate=False
Ldap__BindPassword=***
Logging__FilePath=/var/log/nfa
```
```bash
sudo systemctl daemon-reload
sudo systemctl enable --now nfa-api
sudo systemctl status nfa-api        # start/stop/restart: sudo systemctl restart nfa-api
journalctl -u nfa-api -f              # live logs
```

### 3.5 Connectivity checks
```bash
nc -vz sql01 1433          # SQL Server
nc -vz dc01.company.com 636 # LDAPS  (trust AD CA: copy .crt to /usr/local/share/ca-certificates && sudo update-ca-certificates)
curl -I https://login.microsoftonline.com
```
Linux has no Windows integrated authentication for SQL by default – use SQL logins (or Kerberos keytab). LDAP on Linux
must use `System.DirectoryServices.Protocols` (the API will be built that way) – `System.DirectoryServices` used by the
legacy code is Windows-only.

### 3.6 HTTPS with Let's Encrypt (internet-facing only)
`sudo apt install certbot python3-certbot-nginx && sudo certbot --nginx -d nfa.company.com`
For intranet hosts use the corporate CA certificate as shown above.

### 3.7 Linux troubleshooting
| Symptom | Fix |
|---|---|
| 404 on page refresh | `try_files $uri $uri/ /index.html;` missing |
| 413 Request Entity Too Large on upload | Increase `client_max_body_size` |
| 502 Bad Gateway on `/api` | `systemctl status nfa-api`; check port 5000; SELinux boolean on RHEL |
| Permission denied writing logs | `chown nfa:nfa /var/log/nfa` and `ReadWritePaths` in the unit |
| Wrong scheme in redirects | Ensure `X-Forwarded-Proto` header and ForwardedHeaders middleware in the API |

---

### 3.8 Linux notes for the API
* Keep `proxy_pass http://127.0.0.1:5000;` **without** a trailing path so Nginx forwards `%2F` in NFA numbers unchanged.
* `/etc/nfa/nfa-api.env` (chmod 600, owner root) holds `ConnectionStrings__NfaDb=...` and `Jwt__SigningKey=...`.
* LDAP on Linux uses `System.DirectoryServices.Protocols` and needs `libldap` (`apt install libldap-2.5-0` / `dnf install openldap`).
* Alternatively copy `Frontend/dist` into `/opt/nfa/api/wwwroot` and let the API serve the UI (then Nginx only proxies `/`).

## 4. IIS vs Linux – key differences
| Topic | Windows IIS | Linux |
|---|---|---|
| SPA routing | URL Rewrite rule in `web.config` | `try_files` in Nginx |
| API process | ANCM in-process inside `w3wp.exe` | Kestrel behind Nginx, managed by systemd |
| Process identity | Application-pool identity / domain account | Dedicated `nfa` system user |
| Secrets | ACL-protected `appsettings.Production.json`, env vars in web.config, Key Vault | `EnvironmentFile` (chmod 600), Key Vault |
| SQL auth | Windows or SQL authentication | SQL authentication (or Kerberos) |
| LDAP library | DirectoryServices or Protocols | `System.DirectoryServices.Protocols` only |
| Logs | `D:\Sites\NFA\api\Logs` + Event Viewer | `/var/log/nfa` + `journalctl` |
| Certificates | Windows certificate store | PEM files referenced by Nginx |

## 5. Release checklist
- [ ] `npm ci && npm test && npm run build && npm run verify:offline` all green
- [ ] Correct `.env.production` values (mock **off**, Azure IDs, base path)
- [ ] Redirect URI for the host registered in Entra ID
- [ ] Old build backed up; new `dist/` copied; `index.html` not cached
- [ ] Smoke test: login (LDAP + SSO), dashboard, compose draft, approval inbox, logs search, refresh on a deep link
