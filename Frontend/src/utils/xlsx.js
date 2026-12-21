import ExcelJS from 'exceljs';

/**
 * Download one or more sheets as a real .xlsx workbook (via ExcelJS, fully client-side).
 * sheets: [{ name, columns: [{ header, key, width?, value?(row) }], rows: [] }]
 * When a column has value(row) it is used; otherwise row[key].
 */
export async function downloadXlsx(filename, sheets) {
  const wb = new ExcelJS.Workbook();
  wb.creator = 'NFA Portal';
  wb.created = new Date();

  (Array.isArray(sheets) ? sheets : [sheets]).forEach((s, idx) => {
    const safe = (s.name || `Sheet${idx + 1}`).replace(/[\\/*?:[\]]/g, ' ').slice(0, 31) || `Sheet${idx + 1}`;
    const ws = wb.addWorksheet(safe, { views: [{ state: 'frozen', ySplit: 1 }] });
    const cols = s.columns || [];
    ws.columns = cols.map((c) => ({ header: c.header, key: c.key, width: c.width || Math.min(40, Math.max(12, String(c.header || '').length + 4)) }));
    (s.rows || []).forEach((r) => ws.addRow(cols.reduce((o, c) => {
      o[c.key] = typeof c.value === 'function' ? c.value(r) : r[c.key];
      return o;
    }, {})));
    const head = ws.getRow(1);
    head.font = { bold: true, color: { argb: 'FFFFFFFF' } };
    head.fill = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FF1F4E79' } };
    head.alignment = { vertical: 'middle' };
    ws.autoFilter = { from: { row: 1, column: 1 }, to: { row: 1, column: Math.max(1, cols.length) } };
  });

  const buf = await wb.xlsx.writeBuffer();
  const blob = new Blob([buf], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
  const url = URL.createObjectURL(blob);
  const a = Object.assign(document.createElement('a'), { href: url, download: filename.endsWith('.xlsx') ? filename : `${filename}.xlsx` });
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
