// Excel helpers (ExcelJS, MIT, bundled locally – loaded only when an Excel action is used).
const load = async () => (await import('exceljs')).default;

const HEAD_FILL = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FF0F4C7A' } };
const MANDATORY_FILL = { type: 'pattern', pattern: 'solid', fgColor: { argb: 'FFB3261E' } };

function download(buffer, fileName) {
  const blob = new Blob([buffer], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = fileName; document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 2000);
}

const stamp = () => new Date().toISOString().slice(0, 16).replace(/[-:T]/g, '');

function styleHeader(row, mandatory = []) {
  row.eachCell((c, i) => {
    c.font = { bold: true, color: { argb: 'FFFFFFFF' } };
    c.fill = mandatory.includes(i) ? MANDATORY_FILL : HEAD_FILL;
    c.alignment = { vertical: 'middle', wrapText: true };
  });
  row.height = 30;
}

/** Plain table export (HR4U records). columns: string[]; rows: (string|null)[][]. */
export async function exportTable({ fileName, sheetName = 'Data', columns, rows }) {
  const ExcelJS = await load();
  const wb = new ExcelJS.Workbook();
  wb.creator = 'NFA'; wb.created = new Date();
  const ws = wb.addWorksheet(sheetName, { views: [{ state: 'frozen', ySplit: 1 }] });
  ws.addRow(columns);
  styleHeader(ws.getRow(1));
  rows.forEach((r) => ws.addRow(r.map((v) => (v ?? ''))));
  ws.columns.forEach((col, i) => {
    const longest = Math.max(String(columns[i] ?? '').length, ...rows.slice(0, 500).map((r) => String(r[i] ?? '').length));
    col.width = Math.min(Math.max(10, longest + 2), 50);
  });
  ws.autoFilter = { from: { row: 1, column: 1 }, to: { row: 1, column: Math.max(1, columns.length) } };
  download(await wb.xlsx.writeBuffer(), `${fileName}_${stamp()}.xlsx`);
}

// ------------------------------------------------------------------ release strategy template

export const ROUTING_SHEET = 'Release Strategy';
export const ROUTING_COLUMNS = [
  { key: 'routingId', header: 'Routing ID', width: 12, mandatory: false },
  { key: 'business', header: 'Business *', width: 26, mandatory: true },
  { key: 'operatingUnit', header: 'Operating Unit *', width: 30, mandatory: true },
  { key: 'prGroup', header: 'Department *', width: 28, mandatory: true },
  { key: 'documentType', header: 'Document Type *', width: 30, mandatory: true },
  { key: 'line', header: 'Line', width: 26, mandatory: false },
  { key: 'budget', header: 'Budgeted / Unbudgeted *', width: 22, mandatory: true },
  { key: 'level', header: 'Level *', width: 9, mandatory: true },
  { key: 'approver', header: 'Approver *', width: 36, mandatory: true },
  { key: 'doaLimit', header: 'DoA Limit (Rs. Lacs)', width: 18, mandatory: false },
];

const opt = (code, name) => `${code} - ${name}`;

/**
 * Release strategy workbook: data sheet with dropdowns, reference sheets with the current master data and an instruction sheet.
 * Without rows it is the blank template; with rows (search list, one row per level) the data sheet is pre-filled in the same
 * format, Routing ID included, so the file can be edited and uploaded again.
 */
export async function downloadRoutingTemplate(ref, { rows = [], fileName = 'Release_Strategy_Template' } = {}) {
  const ExcelJS = await load();
  const wb = new ExcelJS.Workbook();
  wb.creator = 'NFA'; wb.created = new Date();

  // ---- instructions
  const info = wb.addWorksheet('Instructions');
  info.columns = [{ width: 120 }];
  [
    'RELEASE STRATEGY UPLOAD – how to fill this file',
    '',
    `1. Fill the "${ROUTING_SHEET}" sheet: one row per approval level. Columns with * (red heading) are mandatory.`,
    '2. All rows with the same Business, Operating Unit, Department, Document Type, Line and Budgeted / Unbudgeted form ONE release strategy.',
    '3. Levels of a strategy must be 1, 2, 3 … without gaps; the same approver may appear only once in a strategy.',
    '4. Pick values from the dropdowns (format "code - name"). Typing only the code also works; for the approver the employee code or e-mail also works.',
    '5. Routing ID: leave EMPTY for a new release strategy. When it is filled (as in the file downloaded from the search list), the levels of that saved strategy are REPLACED by the rows of this file; its Business, OU, Department, Document Type, Line and Budget cannot be changed.',
    '6. Line is optional. When given, it must be a line of the selected Operating Unit (see the "Lines" sheet).',
    '7. Approver must be an OU approver or unit approver of the selected Operating Unit, or a universal approver (see the "Approvers" sheet).',
    '8. DoA Limit is in Rs. Lacs (0 or more). Leave empty for 0.',
    '9. A row without Routing ID for a combination that already has a release strategy is refused – enter that Routing ID to change it.',
    '10. Strategies whose rows are unchanged are skipped; to remove a level of a saved strategy, delete its row and renumber the levels.',
    ref.lineSpecificRouting ? '11. Line-specific routing is ON: each line of an OU can have its own strategy.'
      : '11. New strategies: one per Business / OU / Department / Document Type / Budget. For another line use Copy Release Strategy. Saved strategies of several lines can be changed here with their Routing ID.',
    '',
    'Upload: Release Strategy screen → Upload Excel. Every row is checked first and the errors are listed with row number and column.',
    'Nothing is saved until the whole file is correct and you confirm; then all strategies are saved together.',
  ].forEach((t, i) => { const r = info.addRow([t]); if (i === 0) r.font = { bold: true, size: 14 }; });

  // ---- reference sheets
  const refSheet = (name, headers, rows) => {
    const ws = wb.addWorksheet(name, { views: [{ state: 'frozen', ySplit: 1 }] });
    ws.addRow(headers); styleHeader(ws.getRow(1));
    rows.forEach((r) => ws.addRow(r));
    ws.columns.forEach((c, i) => { c.width = i === 0 ? 42 : 22; });
    return Math.max(2, rows.length + 1);
  };
  const ouName = Object.fromEntries(ref.operatingUnits.map((o) => [o.code, o.name]));
  const bizName = Object.fromEntries(ref.businesses.map((b) => [b.code, b.name]));
  const nB = refSheet('Businesses', ['Business (pick)', 'Code'], ref.businesses.map((b) => [opt(b.code, b.name), b.code]));
  const nO = refSheet('Operating Units', ['Operating Unit (pick)', 'Code', 'Business'], ref.operatingUnits.map((o) => [opt(o.code, o.name), o.code, bizName[o.businessId] || o.businessId]));
  const nP = refSheet('Departments', ['Department (pick)', 'Code'], ref.prGroups.map((p) => [opt(p.code, p.name), p.code]));
  const nD = refSheet('Document Types', ['Document Type (pick)', 'Code'], ref.documentTypes.map((d) => [opt(d.code, d.name), d.code]));
  const nL = refSheet('Lines', ['Line (pick)', 'Code', 'Operating Unit'], ref.lines.map((l) => [opt(l.code, l.name), l.code, ouName[l.ouId] || l.ouId]));
  const nBd = refSheet('Budgets', ['Budgeted / Unbudgeted (pick)', 'Code'], ref.budgets.map((b) => [opt(b.code, b.name), b.code]));
  const kind = (a) => [a.universalApprover && 'Universal', a.unitApprover && 'Unit', a.ouApprover && 'OU'].filter(Boolean).join(', ');
  const nA = refSheet('Approvers', ['Approver (pick)', 'E-mail', 'Operating Unit', 'Approver type'],
    ref.approvers.map((a) => [opt(a.code, a.name), a.email, ouName[a.ouId] || a.ouId, kind(a)]));

  // ---- data sheet
  const ws = wb.addWorksheet(ROUTING_SHEET, { views: [{ state: 'frozen', ySplit: 1 }] });
  ws.columns = ROUTING_COLUMNS.map((c) => ({ header: c.header, key: c.key, width: c.width }));
  styleHeader(ws.getRow(1), ROUTING_COLUMNS.map((c, i) => (c.mandatory ? i + 1 : 0)));
  const list = (sheet, n) => ({ type: 'list', allowBlank: true, formulae: [`'${sheet}'!$A$2:$A$${n}`], showErrorMessage: false });
  const rules = [{ type: 'whole', operator: 'greaterThan', formulae: [0], allowBlank: true, showErrorMessage: true, errorTitle: 'Routing ID', error: 'Leave empty for a new strategy, or keep the Routing ID of the downloaded list.' },
    list('Businesses', nB), list('Operating Units', nO), list('Departments', nP), list('Document Types', nD), list('Lines', nL), list('Budgets', nBd),
    { type: 'whole', operator: 'greaterThan', formulae: [0], allowBlank: true, showErrorMessage: true, errorTitle: 'Level', error: 'Level must be a whole number (1, 2, 3 …).' },
    list('Approvers', nA),
    { type: 'decimal', operator: 'greaterThanOrEqual', formulae: [0], allowBlank: true, showErrorMessage: true, errorTitle: 'DoA Limit', error: 'DoA limit must be 0 or more (Rs. Lacs).' }];
  rows.forEach((x) => ws.addRow({
    routingId: x.routingId, business: opt(x.businessId, x.business), operatingUnit: opt(x.ouId, x.ou), prGroup: opt(x.prgId, x.prGroup),
    documentType: opt(x.docType, x.docTypeName), line: x.lineId ? opt(x.lineId, x.line) : '', budget: opt(x.budget, x.budgetName),
    level: x.level, approver: x.approverCode ? opt(x.approverCode, x.approver) : x.approver, doaLimit: Number(x.amount || 0),
  }));
  const last = Math.max(1001, rows.length + 501);
  for (let r = 2; r <= last; r += 1) rules.forEach((v, i) => { ws.getCell(r, i + 1).dataValidation = v; });
  if (rows.length) ws.autoFilter = { from: { row: 1, column: 1 }, to: { row: 1, column: ROUTING_COLUMNS.length } };
  ws.getCell('A1').note = 'Rows with the same Business, OU, Department, Document Type, Line and Budget form one release strategy.';

  wb.views = [{ activeTab: wb.worksheets.indexOf(ws) }];
  download(await wb.xlsx.writeBuffer(), `${fileName}_${stamp()}.xlsx`);
}

const cellText = (v) => {
  if (v == null) return '';
  if (typeof v === 'object') {
    if (v.richText) return v.richText.map((t) => t.text).join('');
    if (v.text != null) return String(v.text);
    if (v.result != null) return String(v.result);
    if (v instanceof Date) return v.toISOString().slice(0, 10);
  }
  return String(v);
};

/** Reads the "Release Strategy" sheet (or the first sheet) by header text. Returns { rows, problems }. Blank rows are skipped. */
export async function readRoutingUpload(file) {
  if (!/\.xlsx$/i.test(file.name)) return { rows: [], problems: ['Please choose the .xlsx template file.'] };
  if (file.size > 10 * 1024 * 1024) return { rows: [], problems: ['The file is larger than 10 MB.'] };
  const ExcelJS = await load();
  const wb = new ExcelJS.Workbook();
  let data;
  try { data = await file.arrayBuffer(); } catch { return { rows: [], problems: ['The browser cannot read the file. It was changed or moved after it was chosen. Please choose it again.'] }; }
  const head = new Uint8Array(data.slice(0, 4));
  // An .xlsx file is a ZIP file (PK). Excel stores files with a password or a sensitivity label (encryption) in another format.
  if (head[0] === 0xD0 && head[1] === 0xCF) return { rows: [], problems: ['The file is protected by a password or an encrypting sensitivity label, so it cannot be read. Save a copy without protection and upload the copy.'] };
  if (head[0] !== 0x50 || head[1] !== 0x4B) return { rows: [], problems: ['This is not an Excel workbook (.xlsx). Please use the downloaded template.'] };
  try { await wb.xlsx.load(data); }
  catch (e) { return { rows: [], problems: [`The Excel file cannot be read (${e?.message || 'unknown format'}). Copy the rows into a new blank template and upload that file.`] }; }
  const ws = wb.getWorksheet(ROUTING_SHEET) || wb.worksheets[0];
  if (!ws) return { rows: [], problems: ['The file has no sheets.'] };

  const norm = (s) => String(s || '').toLowerCase().replace(/[^a-z]/g, '');
  const header = {};
  ws.getRow(1).eachCell((c, i) => { header[norm(cellText(c.value))] = i; });
  // Files downloaded before the PR group was replaced have the old column title.
  const colOf = (c) => header[norm(c.header)] ?? (c.key === 'prGroup' ? header.prgroup : undefined);
  const missing = ROUTING_COLUMNS.filter((c) => c.mandatory && !colOf(c)).map((c) => c.header.replace(' *', ''));
  if (missing.length) return { rows: [], problems: [`Column(s) not found in row 1: ${missing.join(', ')}. Use the downloaded template.`] };

  const rows = [];
  ws.eachRow({ includeEmpty: false }, (row, n) => {
    if (n === 1) return;
    const rec = { rowNumber: n };
    ROUTING_COLUMNS.forEach((c) => { const i = colOf(c); rec[c.key] = i ? cellText(row.getCell(i).value).trim() : ''; });
    if (ROUTING_COLUMNS.some((c) => rec[c.key])) rows.push(rec);
  });
  return { rows, problems: rows.length ? [] : ['The sheet has no data rows.'] };
}
