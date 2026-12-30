// User-entered text is plain text: no HTML, no line breaks typed with Enter, no special characters (above all the apostrophe).
// Keep BLOCKED_CHARS equal to PlainText.Blocked in Backend/Services/PlainText.cs – the API removes the same characters.
export const BLOCKED_CHARS = '\'"`<>\\^|~{}[];=*$!\u2018\u2019\u201A\u201B\u201C\u201D\u201E\u00B4\u2032\u2033';
const BLOCKED = new Set(BLOCKED_CHARS);
const TAG = /<\s*[/!]?[a-z][^>]*>|<!--[\s\S]*?-->/i;
const ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' ', ndash: '–', mdash: '—', bull: '•', hellip: '…', rsquo: '’', lsquo: '‘', rdquo: '”', ldquo: '“' };
const decode = (s) => s.replace(/&(#x[0-9a-f]+|#\d+|[a-z]+);/gi, (m, e) => {
  if (e[0] !== '#') return ENTITIES[e.toLowerCase()] ?? m;
  const n = /^#x/i.test(e) ? parseInt(e.slice(2), 16) : parseInt(e.slice(1), 10);
  return n > 0 && n <= 0x10ffff ? String.fromCodePoint(n) : m;
});

/** HTML of documents written with the old rich-text editor → readable plain text (lists and table cells stay recognisable). */
export function htmlToText(value) {
  const v = value == null ? '' : String(value);
  if (!TAG.test(v)) return v.includes('&') ? decode(v).replace(/\u00A0/g, ' ') : v;
  const s = v
    .replace(/<\s*(script|style)\b[^>]*>[\s\S]*?<\s*\/\s*\1\s*>/gi, '')
    .replace(/\r/g, '').replace(/\n/g, ' ')
    .replace(/<\s*li\b[^>]*>/gi, '• ')
    .replace(/<\s*\/\s*t[dh]\s*>\s*(?=<\s*t[dh]\b)/gi, ' / ')
    .replace(/<\s*(br|\/\s*(p|div|li|tr|h[1-6]|table|ul|ol|blockquote))\b[^>]*>/gi, '\n')
    .replace(/<\s*[/!]?[a-z][^>]*>|<!--[\s\S]*?-->/gi, '');
  return decode(s).replace(/\u00A0/g, ' ').replace(/[^\S\n]+/g, ' ').replace(/ ?\n ?(\n ?)+/g, '\n').trim();
}

/** What a textbox / textarea may contain. */
export function cleanText(value) {
  const v = value == null ? '' : String(value);
  const text = TAG.test(v) ? htmlToText(v) : v;
  let out = '';
  for (const c of text) if (!BLOCKED.has(c)) out += c;
  return out;
}

const TEXT_TYPES = new Set(['text', 'search', 'email', 'tel', 'url', '']);
/** Every textbox and textarea, except passwords and fields inside [data-raw-input] (sign-in, mail template source). */
const isGuarded = (el) => (el instanceof HTMLTextAreaElement || (el instanceof HTMLInputElement && TEXT_TYPES.has((el.getAttribute('type') || '').toLowerCase())))
  && !el.closest('[data-raw-input]');

/**
 * One guard for all textboxes and textareas of the application (also those added later).
 * It runs before React sees the event, so the state only ever receives clean text – typed, pasted, dropped or auto-filled.
 */
export function installInputGuard(doc = document) {
  const clean = (e) => {
    const el = e.target;
    if (e.isComposing || !isGuarded(el)) return;
    const next = cleanText(el instanceof HTMLTextAreaElement && e.inputType?.startsWith('insertFrom') ? el.value.replace(/\s*[\r\n]+\s*/g, ' ') : el.value);
    if (next === el.value) return;
    let caret = null;
    try { caret = el.selectionStart == null ? null : cleanText(el.value.slice(0, el.selectionStart)).length; } catch { /* e-mail inputs have no caret position */ }
    const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
    Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, next);
    if (caret !== null) { try { el.setSelectionRange(caret, caret); } catch { /* ignore */ } }
  };
  // Enter never adds a line. (In a single-line textbox it still runs the search / sign-in, it enters nothing there.)
  const noEnter = (e) => { if (e.key === 'Enter' && !e.isComposing && e.target instanceof HTMLTextAreaElement && isGuarded(e.target)) e.preventDefault(); };
  doc.addEventListener('input', clean, true);
  doc.addEventListener('compositionend', clean, true);
  doc.addEventListener('keydown', noEnter, true);
  return () => { doc.removeEventListener('input', clean, true); doc.removeEventListener('compositionend', clean, true); doc.removeEventListener('keydown', noEnter, true); };
}
