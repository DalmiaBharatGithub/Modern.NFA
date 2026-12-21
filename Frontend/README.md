# NFA.Web – React front end

```bash
npm install          # restore packages
npm run dev          # dev server  http://localhost:5173 (hot reload)
npm test             # unit tests (Vitest)
npm run build        # production bundle -> dist/
npm run verify:offline   # fails if any CDN reference sneaks into dist/
npm run preview      # serve dist/ locally on http://localhost:4173
```

Key settings live in `.env` (copy to `.env.local` for personal overrides – never commit secrets).
`VITE_USE_MOCK_API=true` runs on built-in demo data; set it to `false` once the ASP.NET Core API is running.

Folder guide: `src/services` (Axios + one service per business area) · `src/pages` (one folder per screen) ·
`src/components` (reusable UI) · `src/context` (auth, toasts, confirm) · `src/hooks` · `src/utils` (validators that mirror legacy rules) ·
`src/mocks` (demo data) · `src/styles` (design system).

See `../Documentation` for the full guides.
