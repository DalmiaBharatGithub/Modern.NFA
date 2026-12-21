// Scans the production build (dist/) and index.html for external CDN / font references.
// Exit code 1 if any external stylesheet, script or font URL is found.
import { readdirSync, readFileSync, statSync, existsSync } from 'node:fs';
import { join, resolve } from 'node:path';

const root = resolve(import.meta.dirname, '..');
const dist = join(root, 'dist');
if (!existsSync(dist)) { console.error('dist/ not found. Run "npm run build" first.'); process.exit(1); }

const banned = [
  /cdn\.jsdelivr\.net/i, /cdnjs\.cloudflare\.com/i, /unpkg\.com/i, /fonts\.googleapis\.com/i,
  /fonts\.gstatic\.com/i, /use\.fontawesome\.com/i, /kit\.fontawesome\.com/i, /stackpath\.bootstrapcdn\.com/i,
  /code\.jquery\.com/i, /code\.ionicframework\.com/i,
  /<link[^>]+href=["']https?:\/\//i, /<script[^>]+src=["']https?:\/\//i,
];
const files = [];
(function walk(d) { for (const f of readdirSync(d)) { const p = join(d, f); statSync(p).isDirectory() ? walk(p) : files.push(p); } })(dist);

let problems = 0;
for (const f of files.filter((f) => /\.(html|css|js)$/.test(f) && !f.endsWith('.map'))) {
  const txt = readFileSync(f, 'utf8');
  for (const rx of banned) if (rx.test(txt)) { console.error(`External reference ${rx} in ${f.replace(root, '.')}`); problems++; }
}
const must = ['assets/vendor/bootstrap/css/bootstrap.min.css', 'assets/vendor/bootstrap/js/bootstrap.bundle.min.js',
  'assets/vendor/fontawesome/css/all.min.css', 'assets/vendor/fontawesome/webfonts/fa-solid-900.woff2',
  'assets/vendor/fontawesome/webfonts/fa-regular-400.woff2', 'assets/vendor/fontawesome/webfonts/fa-brands-400.woff2',
  'assets/vendor/fonts/ibm-plex/fonts.css', 'assets/vendor/fonts/ibm-plex/ibm-plex-sans-400.woff2', 'assets/vendor/fonts/ibm-plex/ibm-plex-sans-condensed-600.woff2',
  'assets/images/brand/dbl-logo-white.png', 'assets/images/brand/dalmia-mark.png', 'assets/images/brand/signin-plant.jpg',
  'assets/images/brand/signin-nfa.jpg'];
for (const m of must) if (!existsSync(join(dist, m))) { console.error('Missing local asset: ' + m); problems++; }

console.log(problems ? `FAILED: ${problems} problem(s)` : `OK: ${files.length} files scanned, no CDN references, all local vendor assets present.`);
process.exit(problems ? 1 : 0);
