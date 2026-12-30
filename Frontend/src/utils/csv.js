/** Exports rows to a CSV download (logs.aspx "download" button). Values are quoted & formula-injection safe. */
export function downloadCsv(filename, columns, rows) {
  const esc = (v) => {
    let s = String(v ?? '');
    if (/^[\s]*[=+\-@]/.test(s)) s = "'" + s; // prevent CSV formula injection in Excel
    return '"' + s.replace(/"/g, '""') + '"';
  };
  const lines = [columns.map((c) => esc(c.header)).join(',')]
    .concat(rows.map((r) => columns.map((c) => esc(typeof c.csv === 'function' ? c.csv(r) : r[c.key])).join(',')));
  const blob = new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const a = Object.assign(document.createElement('a'), { href: url, download: filename });
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
