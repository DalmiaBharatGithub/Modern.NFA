# 07 · Design System – Dalmia Bharat corporate style (mandatory)

The NFA UI follows the look of the corporate **Plant Daily KPI Dashboard**
(`https://mfgexceptionreport.dalmiabharat.com/`). The tokens below were taken from that site's own stylesheets
(`pulse.css`, `portal.css`) and are **mandatory** for every NFA screen. They live in
`Frontend/src/styles/theme.css` – change them there only.

## Typography
| Use | Font | Weight / size (desktop) |
|---|---|---|
| All UI text | **IBM Plex Sans** | 400 body 14px/1.45 · 500 buttons 13px · 600 titles |
| Eyebrows, form labels, table headers, KPI labels, nav group labels | **IBM Plex Sans Condensed** | 600 · 10.5–11px · UPPERCASE · letter-spacing .06–.1em |
| Page heading | IBM Plex Sans | 700 · 24px (fluid 20→24px) |
| Top-bar title / modal title | IBM Plex Sans | 600 · 17px |
| Card title | IBM Plex Sans | 600 · 14.5px |
| KPI number | IBM Plex Sans | 600 · 30px (fluid 25→30px) |
| Login headline | IBM Plex Sans | 700 · clamp(32px, 5.2vw, 66px) |

Fonts are served **locally** from `public/assets/vendor/fonts/ibm-plex/` (`fonts.css` + 6 WOFF2 files) – no Google Fonts CDN.
Icons remain **Font Awesome 6** (local).

## Colours
| Token | Value | Use |
|---|---|---|
| `--accent` | `#1e5d92` | Primary buttons, links, active tab, focus |
| `--accent-hover` | `#174d7a` | Primary hover |
| `--accent-soft` / `--accent-line` | `#eaf4ff` / `#c3dcf3` | Hover backgrounds, chips, badges |
| `--side-bg` | `#003b5e` | Sidebar |
| `--brand-navy` | `#004268` | Login gradient start |
| `--orange` | `#ff6700` | Brand accent: pending badges, stripe, step 1 |
| `--brand-green` / `--brand-sky` | `#75c046` / `#66b8ff` | Brand stripe, focus glow |
| `--bg` / `--surface` / `--surface-2` / `--sunken` | `#f5f7fa` / `#fff` / `#f8fafc` / `#edf1f5` | Page, cards, table heads, meters |
| `--ink` / `--ink-2` / `--muted` | `#1a2733` / `#4b5866` / `#6b7884` | Text |
| `--line` / `--line-2` | `#e1e6ec` / `#cbd4dd` | Borders |
| Status green / amber / red / grey | `#13672c on #e7f5ea` · `#845600 on #fff5dc` · `#a11f2c on #fdeced` · `#5f6b76 on #eff2f5` | Status pills |

## Shapes & components
* Radius: buttons/inputs **8px**, cards/tiles **10px**, modals **12px**, login card **22px**, pills 999px.
* Shadow: `0 1px 2px rgba(0,40,70,.05), 0 3px 12px rgba(0,40,70,.05)`; overlays `0 18px 50px rgba(0,30,55,.24)`.
* Buttons: min-height 34px, padding 5×12px; primary = accent fill; secondary = white with `--line-2` border, hover accent-soft.
* Sidebar 236px (64px rail), white active item with accent text, condensed uppercase group labels, signed-in card at the bottom.
* Top bar 60px, translucent white with blur; date/FY chip; bell; avatar + name.
* Tables: header `--surface-2`, condensed uppercase 11px muted; cells 9×10px, 13px; rows become cards on phones.
* Tabs: underline style, accent text. Segments: bordered group, active = accent fill.
* Toasts: dark ink pill at bottom-centre with coloured icon and colour bar.

## Login page
Same composition as the corporate portal sign-in: navy→blue gradient with the plant photo (`signin-plant.jpg`, luminosity blend,
masked), rings, drifting blobs and dot grain; white Dalmia Bharat logo + application name (**Notes For Approval** /
*NFA Workflow Portal*); shimmering headline; orange-green-sky stripe; 3-step flow; white card with Dalmia mark badge,
gradient **SSO Login** button, "or use your Dalmia network login", username/password with icons and eye toggle, outlined **Sign in**.

## Brand assets (local, `public/assets/images/brand/`)
| File | Source | Use |
|---|---|---|
| `dbl-logo-white.png` (300×154) | corporate portal | Login header, sidebar |
| `dalmia-mark.png` (59×59) | corporate portal | Login badge, collapsed sidebar, favicon |
| `signin-plant.jpg` (1536×864) | corporate portal | Login background photo |
