// Allow-list HTML sanitiser for rich-text fields (replaces legacy Summernote output handling).
// Prevents stored XSS when rendering proposal text / comments. Server must sanitise too.
const ALLOWED = new Set(['P', 'BR', 'B', 'STRONG', 'I', 'EM', 'U', 'UL', 'OL', 'LI', 'H4', 'H5', 'H6', 'TABLE', 'THEAD', 'TBODY', 'TR', 'TD', 'TH', 'SPAN', 'DIV', 'BLOCKQUOTE']);

export function sanitizeHtml(html) {
  if (!html) return '';
  if (typeof DOMParser === 'undefined') return String(html).replace(/<[^>]*>/g, '');
  const doc = new DOMParser().parseFromString(`<div>${html}</div>`, 'text/html');
  const walk = (node) => {
    [...node.childNodes].forEach((child) => {
      if (child.nodeType === 1) {
        if (!ALLOWED.has(child.tagName)) {
          if (['SCRIPT', 'STYLE', 'IFRAME', 'OBJECT', 'EMBED'].includes(child.tagName)) child.remove();
          else { walk(child); child.replaceWith(...child.childNodes); }
          return;
        }
        [...child.attributes].forEach((a) => child.removeAttribute(a.name)); // drop all attributes (on*, style, href…)
        walk(child);
      } else if (child.nodeType !== 3) child.remove();
    });
  };
  const root = doc.body.firstChild;
  walk(root);
  return root.innerHTML;
}
