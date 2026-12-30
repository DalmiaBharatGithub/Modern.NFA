import { useCallback, useEffect, useMemo, useState } from 'react';
import { useParams } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import DataTable, { compareValues } from '../../components/common/DataTable';
import Modal from '../../components/common/Modal';
import FormField from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import ActiveChip from '../../components/common/ActiveChip';
import UnitLimitNote, { useUnitScope } from '../../components/admin/UnitLimitNote';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { MASTER_TABLES } from '../../config/masterTables';
import { masterTableService } from '../../services/masterTableService';
import { downloadXlsx } from '../../utils/xlsx';
import HtmlEditor from '../../components/common/HtmlEditor';

// Same letterhead used by the NFA print preview, for the master "Print List" output.
const BANNER = `${window.location.origin}${import.meta.env.BASE_URL}assets/images/brand/proposal-header.png`;

/**
 * Generic master-table maintenance screen (one per table, selected by the :key route param).
 * Add / Edit always; Active / Inactive when the table has an active flag. 1 = Active, 2 = Inactive.
 */
export default function MasterTablePage({ perms = {} }) {
  const { key } = useParams();
  const cfg = MASTER_TABLES[key];
  useDocumentTitle(cfg ? `${cfg.title} Maintenance` : 'Master Maintenance');
  const toast = useToast();
  const confirm = useConfirm();
  const scope = useUnitScope();
  // An MDM user of one unit (Rule 12) changes only the lines of this unit; the server checks it again.
  const unitOnly = scope && !scope.allUnits ? scope : null;
  const canEdit = perms.canModify !== false && !cfg?.readOnly && (!unitOnly || cfg?.key === 'lines');
  const canEditRow = useCallback((r) => canEdit && (!unitOnly || Number(r.NLM_OU) === Number(unitOnly.ouId)), [canEdit, unitOnly]);

  const [state, setState] = useState({ loading: true, rows: [] });
  const [editor, setEditor] = useState(null);      // { mode, row, saving }
  const [busy, setBusy] = useState(null);
  const [opts, setOpts] = useState({});            // select options keyed by column name

  const idOf = useCallback((r) => (cfg ? (r[cfg.pk] ?? r.__id) : r.__id), [cfg]);

  const load = useCallback(() => {
    if (!cfg) return;
    setState((s) => ({ ...s, loading: true }));
    masterTableService.list(cfg.key)
      .then((rows) => setState({ loading: false, rows: (Array.isArray(rows) ? [...rows] : []).sort((a, b) => compareValues(idOf(a), idOf(b))) }))   // screen, Excel and print by code
      .catch((e) => { toast.error(e); setState({ loading: false, rows: [] }); });
  }, [cfg, toast, idOf]);

  useEffect(() => { load(); }, [load]);

  // Build select options: static from the column, dynamic from another master table's active rows.
  useEffect(() => {
    if (!cfg) return;
    const selects = cfg.columns.filter((c) => c.type === 'select');
    const next = {};
    selects.filter((c) => c.options).forEach((c) => { next[c.name] = c.options; });
    setOpts(next);
    selects.filter((c) => c.source).forEach((c) => {
      const src = MASTER_TABLES[c.source];
      if (!src) return;
      masterTableService.list(src.key).then((rows) => {
        const valCol = c.valueCol || src.pk;
        const labelCol = c.labelCol || src.columns.find((x) => x.inList && x.name !== src.pk)?.name;
        const list = (Array.isArray(rows) ? rows : [])
          .filter((r) => !src.activeCol || Number(r[src.activeCol]) === 1)   // deactivated source rows are never offered
          .map((r) => {
            const value = r[valCol];
            const lab = labelCol ? r[labelCol] : value;
            return { value, text: lab, label: String(value) === String(lab) ? String(lab) : `${value} — ${lab}` };
          });
        setOpts((o) => ({ ...o, [c.name]: [...(c.first || []), ...list] }));
      }).catch(() => {});
    });
  }, [cfg]);

  const optLabel = useCallback((name, value) => {
    const found = (opts[name] || []).find((o) => String(o.value) === String(value));
    return found ? found.label : fmt(value);
  }, [opts]);

  const listColumns = useMemo(() => {
    if (!cfg) return [];
    const cols = [{ key: cfg.pk, header: 'Code', sortable: true, sortValue: idOf, render: (r) => <span className="fw-semibold">{idOf(r)}</span> }];
    cfg.columns.filter((c) => c.inList && c.name !== cfg.pk).forEach((c) => {
      cols.push({ key: c.name, header: c.label, sortable: c.type !== 'memo', render: (r) => <span className={c.type === 'memo' ? 'text-truncate d-inline-block' : ''} style={c.type === 'memo' ? { maxWidth: 320 } : undefined}>{c.type === 'select' ? optLabel(c.name, r[c.name]) : fmt(r[c.name])}</span> });
    });
    if (cfg.activeCol) cols.push({ key: 'active', header: 'Status', sortable: false, render: (r) => <ActiveChip active={Number(r[cfg.activeCol]) === 1} /> });
    cols.push({
      key: '_act', header: '', sortable: false, className: 'text-end', render: (r) => (
        <span className="d-inline-flex gap-1 justify-content-end">
          <button className="btn btn-sm btn-outline-secondary" title="Edit" disabled={!canEditRow(r)} onClick={() => openEdit(r)}><i className="fa-solid fa-pen" /></button>
          {cfg.activeCol && (
            <button className={`btn btn-sm ${Number(r[cfg.activeCol]) === 1 ? 'btn-outline-danger' : 'btn-outline-success'}`}
              title={Number(r[cfg.activeCol]) === 1 ? 'Deactivate' : 'Activate'} disabled={!canEditRow(r) || busy === idOf(r)} onClick={() => toggle(r)}>
              <i className={`fa-solid ${Number(r[cfg.activeCol]) === 1 ? 'fa-ban' : 'fa-check'}`} />
            </button>
          )}
        </span>
      ),
    });
    return cols;
  }, [cfg, canEditRow, busy, idOf, optLabel]);

  // List print — opens a print-ready view of the current grid.
  const printList = () => {
    const dataCols = cfg.columns.filter((c) => c.inList && c.name !== cfg.pk);
    const headers = ['Code', ...dataCols.map((c) => c.label), ...(cfg.activeCol ? ['Status'] : [])];
    const bodyRows = state.rows.map((r) => {
      const cells = [idOf(r), ...dataCols.map((c) => (c.type === 'select' ? optLabel(c.name, r[c.name]) : fmt(r[c.name])))];
      if (cfg.activeCol) cells.push(Number(r[cfg.activeCol]) === 1 ? 'Active' : 'Inactive');
      return cells;
    });
    const html = `<!doctype html><html><head><title>${esc(cfg.title)} Maintenance</title>`
      + '<style>body{font-family:Arial,Helvetica,sans-serif;margin:24px;color:#222}h2{margin:0 0 2px}.meta{color:#666;font-size:12px;margin-bottom:12px}'
      + '.banner{width:100%;max-height:120px;object-fit:contain;margin-bottom:12px}'
      + 'table{border-collapse:collapse;width:100%;font-size:12px}th,td{border:1px solid #999;padding:4px 8px;text-align:left}th{background:#eee}</style></head><body>'
      + `<img class="banner" src="${esc(BANNER)}" alt="" />`
      + `<h2>${esc(cfg.title)} Maintenance</h2><div class="meta">Printed ${esc(new Date().toLocaleString())} &middot; ${state.rows.length} record(s)</div>`
      + `<table><thead><tr>${headers.map((h) => `<th>${esc(h)}</th>`).join('')}</tr></thead><tbody>`
      + bodyRows.map((row) => `<tr>${row.map((c) => `<td>${esc(c)}</td>`).join('')}</tr>`).join('')
      + '</tbody></table></body></html>';
    const w = window.open('', '_blank');
    if (!w) { toast.error('Please allow pop-ups to print the list.'); return; }
    w.document.write(html); w.document.close();
    // Printing starts from here: the security policy of the site does not run scripts written into a page.
    const banner = w.document.querySelector('.banner');
    const print = () => { w.focus(); w.print(); };
    if (!banner || banner.complete) setTimeout(print, 100);
    else { banner.onload = print; banner.onerror = () => { banner.remove(); print(); }; }
  };

  // Excel export of the current grid (real .xlsx via ExcelJS). Select columns export their label.
  const exportExcel = () => {
    const dataCols = cfg.columns.filter((c) => c.inList && c.name !== cfg.pk);
    const columns = [
      { header: 'Code', key: '__code', value: (r) => idOf(r) },
      ...dataCols.map((c) => ({ header: c.label, key: c.name, value: (r) => (c.type === 'select' ? optLabel(c.name, r[c.name]) : fmt(r[c.name])) })),
      ...(cfg.activeCol ? [{ header: 'Status', key: '__status', value: (r) => (Number(r[cfg.activeCol]) === 1 ? 'Active' : 'Inactive') }] : []),
    ];
    downloadXlsx(`${cfg.key}-${new Date().toISOString().slice(0, 10)}`, [{ name: cfg.title, columns, rows: state.rows }])
      .catch((e) => toast.error(String(e)));
  };

  if (!cfg) return <div className="alert alert-warning m-3">Unknown master table.</div>;

  function openAdd() {
    const row = {};
    cfg.columns.forEach((c) => { row[c.name] = c.initial; });
    setEditor({ mode: 'add', row, saving: false });
  }
  function openEdit(r) {
    const row = {};
    cfg.columns.forEach((c) => { row[c.name] = r[c.name] ?? ''; });
    row[cfg.pk] = idOf(r);
    setEditor({ mode: 'edit', row, saving: false });
  }

  const setField = (name, v) => setEditor((e) => {
    const row = { ...e.row, [name]: v };
    cfg.columns.filter((c) => c.fillFrom === name).forEach((c) => { row[c.name] = (opts[name] || []).find((o) => String(o.value) === String(v))?.text ?? ''; });
    return { ...e, row };
  });

  const save = async () => {
    const { mode, row } = editor;
    // validate
    for (const c of cfg.columns) {
      if (mode === 'edit' && c.name === cfg.pk) continue;           // PK not edited
      const val = String(row[c.name] ?? '').trim();
      if (c.required && !val) { toast.warning(`${c.label} is required.`); return; }
      if (c.maxLen && val.length > c.maxLen) { toast.warning(`${c.label} cannot exceed ${c.maxLen} characters.`); return; }
      if (c.type === 'int' && val && !/^-?\d+$/.test(val)) { toast.warning(`${c.label} must be a whole number.`); return; }
    }
    const values = {};
    cfg.columns.forEach((c) => {
      if (mode === 'edit' && c.name === cfg.pk) return;             // don't send PK on edit
      const raw = String(row[c.name] ?? '').trim();
      values[c.name] = (c.type === 'int' || (c.type === 'select' && !c.textValue)) ? (raw === '' ? null : Number(raw)) : (raw === '' ? null : raw);
    });
    setEditor((e) => ({ ...e, saving: true }));
    try {
      if (mode === 'add') await masterTableService.create(cfg.key, values);
      else await masterTableService.update(cfg.key, idOf(row), values);
      toast.success(mode === 'add' ? `${cfg.title} record saved.` : `${cfg.title} record updated.`);
      setEditor(null); load();
    } catch (e) { toast.error(e); setEditor((x) => ({ ...x, saving: false })); }
  };

  const toggle = async (r) => {
    const next = Number(r[cfg.activeCol]) === 1 ? 2 : 1;
    const label = fmt(r[cfg.columns.find((c) => c.name !== cfg.pk)?.name] ?? idOf(r));
    const okc = await confirm({
      title: next === 2 ? `Deactivate ${cfg.title}` : `Activate ${cfg.title}`,
      message: next === 2 ? `Deactivate "${label}"? It will no longer be offered for new selections (existing records keep it).` : `Activate "${label}" for new selections?`,
      confirmText: next === 2 ? 'Deactivate' : 'Activate', tone: next === 2 ? 'danger' : 'primary',
    });
    if (!okc) return;
    setBusy(idOf(r));
    try { await masterTableService.setActive(cfg.key, idOf(r), next, cfg.activeCol); toast.success(next === 2 ? 'Deactivated.' : 'Activated.'); load(); }
    catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  return (
    <div className="container-fluid py-3">
      <PageHeader title={`${cfg.title} Maintenance`} icon={cfg.icon}
        actions={<>
          <button className="btn btn-outline-success btn-sm me-2" disabled={!state.rows.length} onClick={exportExcel}><i className="fa-solid fa-file-excel me-1" />Excel</button>
          <button className="btn btn-outline-secondary btn-sm me-2" onClick={printList}><i className="fa-solid fa-print me-1" />Print List</button>
          {canEdit && <button className="btn btn-primary btn-sm" onClick={openAdd}><i className="fa-solid fa-plus me-1" />Add {cfg.title}</button>}
        </>} />
      <UnitLimitNote scope={scope}>{cfg.key === 'lines' ? 'You can change the lines of this unit.' : 'This table applies to all units, so you can read it but not change it.'}</UnitLimitNote>
      <div className="card">
        <div className="card-body">
          <DataTable key={cfg.key} defaultSort={{ key: cfg.pk, dir: 1 }} columns={listColumns} rows={state.rows} loading={state.loading}
            rowKey={(r) => idOf(r)} emptyMessage={`No ${cfg.title.toLowerCase()} records yet.`} />
        </div>
      </div>

      {editor && (
        <Modal show onClose={() => setEditor(null)} size="lg" icon={cfg.icon}
          title={`${editor.mode === 'add' ? 'Add' : 'Edit'} ${cfg.title}`}
          footer={<>
            <button className="btn btn-light" onClick={() => setEditor(null)}>Cancel</button>
            <LoadingButton loading={editor.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton>
          </>}>
          <div className="row g-3">
            {cfg.columns.map((c) => {
              const readOnly = (editor.mode === 'edit' && c.name === cfg.pk) || !!c.fillFrom;
              const wide = c.type === 'memo' || c.type === 'html';
              return (
                <div className={wide ? 'col-12' : 'col-12 col-sm-6'} key={c.name}>
                  <FormField label={c.label} required={c.required}>
                    {c.type === 'memo'
                      ? <textarea className="form-control" rows={3} maxLength={c.maxLen || undefined} value={editor.row[c.name] ?? ''} onChange={(e) => setField(c.name, e.target.value)} />
                      : c.type === 'html'
                      ? <HtmlEditor value={editor.row[c.name] ?? ''} onChange={(html) => setField(c.name, html)} />
                      : c.type === 'select'
                      ? <select className="form-select" disabled={readOnly} value={editor.row[c.name] ?? ''} onChange={(e) => setField(c.name, e.target.value)}>
                          <option value="">SELECT</option>
                          {(opts[c.name] || []).map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                        </select>
                      : <input className="form-control" type={c.type === 'int' ? 'number' : 'text'} readOnly={readOnly} disabled={readOnly}
                          maxLength={c.type === 'int' ? undefined : (c.maxLen || undefined)} value={editor.row[c.name] ?? ''} onChange={(e) => setField(c.name, e.target.value)} />}
                  </FormField>
                </div>
              );
            })}
          </div>
        </Modal>
      )}
    </div>
  );
}

function fmt(v) { return v === null || v === undefined ? '' : String(v); }
function esc(v) { return String(v ?? '').replace(/[&<>"]/g, (m) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])); }
