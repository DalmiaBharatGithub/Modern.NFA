// Copies Bootstrap 5 and Font Awesome 6 (CSS, JS, WOFF2/TTF fonts) from node_modules
// into public/assets/vendor so the application never depends on a CDN.
// Run: npm run copy:vendor   (the copied files are already committed to source control)
import { cpSync, mkdirSync, existsSync } from 'node:fs';
import { resolve } from 'node:path';

const root = resolve(import.meta.dirname, '..');
const nm = (p) => resolve(root, 'node_modules', p);
const out = (p) => resolve(root, 'public/assets/vendor', p);

const copies = [
  [nm('bootstrap/dist/css/bootstrap.min.css'), out('bootstrap/css/bootstrap.min.css')],
  [nm('bootstrap/dist/css/bootstrap.min.css.map'), out('bootstrap/css/bootstrap.min.css.map')],
  [nm('bootstrap/dist/js/bootstrap.bundle.min.js'), out('bootstrap/js/bootstrap.bundle.min.js')],
  [nm('bootstrap/dist/js/bootstrap.bundle.min.js.map'), out('bootstrap/js/bootstrap.bundle.min.js.map')],
  [nm('@fortawesome/fontawesome-free/css/all.min.css'), out('fontawesome/css/all.min.css')],
  [nm('@fortawesome/fontawesome-free/webfonts'), out('fontawesome/webfonts')],
  [nm('@fortawesome/fontawesome-free/LICENSE.txt'), out('fontawesome/LICENSE.txt')],
  [nm('bootstrap/LICENSE'), out('bootstrap/LICENSE')],
  // IBM Plex Sans (400/500/600/700) + IBM Plex Sans Condensed (500/600) – corporate typography, served locally
  ...['400', '500', '600', '700'].map((w) => [nm(`@fontsource/ibm-plex-sans/files/ibm-plex-sans-latin-${w}-normal.woff2`), out(`fonts/ibm-plex/ibm-plex-sans-${w}.woff2`)]),
  ...['500', '600'].map((w) => [nm(`@fontsource/ibm-plex-sans-condensed/files/ibm-plex-sans-condensed-latin-${w}-normal.woff2`), out(`fonts/ibm-plex/ibm-plex-sans-condensed-${w}.woff2`)]),
  [nm('@fontsource/ibm-plex-sans/LICENSE'), out('fonts/ibm-plex/LICENSE')],
];

for (const [src, dst] of copies) {
  if (!existsSync(src)) { console.error('Missing: ' + src); process.exitCode = 1; continue; }
  mkdirSync(resolve(dst, '..'), { recursive: true });
  cpSync(src, dst, { recursive: true });
  console.log('copied ' + dst.replace(root, '.'));
}
