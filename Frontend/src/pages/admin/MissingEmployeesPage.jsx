import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import UnitLimitNote, { useUnitScope } from '../../components/admin/UnitLimitNote';
import { useConfirm } from '../../context/ConfirmContext';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { ROUTES } from '../../routes/routePaths';
import { userMasterService } from '../../services/userMasterService';
import { exportTable } from '../../utils/excel';
import { formatDate, formatDateTime } from '../../utils/formatters';

const BASIS = [{ value: 'both', label: 'Created or modified' }, { value: 'created', label: 'Created' }, { value: 'modified', label: 'Modified' }];
const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const day = (v) => (v ? formatDateTime(v) : '-');
const optionsOf = (rows, key) => [...new Set(rows.map((r) => r[key]).filter(Boolean))].sort((a, b) => a.localeCompare(b)).map((v) => ({ value: v, label: v }));
const SAVED = ['Created', 'Updated'];
const BATCH = 25;   // the server takes at most 50 per request

/** Employee Sync → Missing Data: employees of HR4U created or modified in a period that are not in NFA and can be imported. */
export default function MissingEmployeesPage({ perms = {} }) {
  useDocumentTitle('Missing Data');
  const toast = useToast();
  const confirm = useConfirm();
  const navigate = useNavigate();
  const scope = useUnitScope();
  const canImport = perms.canCreate !== false;
  const [query, setQuery] = useState(() => { const t = new Date(); return { from: iso(new Date(t.getFullYear(), t.getMonth(), 1)), to: iso(t), basis: 'both' }; });
  const [report, setReport] = useState(null);       // result of the server + period
  const [loading, setLoading] = useState(false);
  const [unit, setUnit] = useState('');
  const [department, setDepartment] = useState('');
  const [selected, setSelected] = useState(() => new Set());
  const [results, setResults] = useState({});       // employee code -> result of the import
  const [progress, setProgress] = useState(null);   // { done, total }
  const [exporting, setExporting] = useState(false);

  const search = async () => {
    if (!query.from || !query.to) { toast.warning('Please enter the from date and the to date.'); return; }
    if (query.from > query.to) { toast.warning('The from date must not be after the to date.'); return; }
    setLoading(true); setSelected(new Set()); setResults({}); setUnit(''); setDepartment('');
    try { const r = await userMasterService.hr4uMissing(query); setReport({ ...r, ...query }); }
    catch (e) { toast.error(e); } finally { setLoading(false); }
  };

  // Only employees with an Import button: not in NFA, and nothing that prevents the import.
  const missing = useMemo(() => (report?.rows || []).filter((r) => r.state === 'MISSING' && !r.blocked)
    .map((r) => ({ ...r, code: r.employee.employeeCode, name: r.employee.name, email: r.employee.email, unit: r.employee.operatingUnit || '', department: r.employee.department || '' })), [report]);
  const units = useMemo(() => optionsOf(missing, 'unit'), [missing]);
  const departments = useMemo(() => optionsOf(missing.filter((r) => !unit || r.unit === unit), 'department'), [missing, unit]);
  const rows = useMemo(() => missing.filter((r) => (!unit || r.unit === unit) && (!department || r.department === department)), [missing, unit, department]);
  const importable = (r) => canImport && !SAVED.includes(results[r.code]?.result);   // an imported row stays visible until the next search
  const ready = rows.filter(importable);
  const chosen = ready.filter((r) => selected.has(r.code));
  const toggle = (code) => setSelected((s) => { const n = new Set(s); if (n.has(code)) n.delete(code); else n.add(code); return n; });
  const toggleAll = () => setSelected(chosen.length === ready.length ? new Set() : new Set(ready.map((r) => r.code)));

  const run = async (codes) => {
    if (codes.length > 1 && !(await confirm({ title: 'Import employees', tone: 'primary', confirmText: `Import ${codes.length}`, message: `Create or update ${codes.length} NFA users from HR4U?` }))) return;
    const all = {};
    setProgress({ done: 0, total: codes.length });
    let part = [];
    try {
      for (let i = 0; i < codes.length; i += BATCH) {
        // One request after the other: the page shows the progress, and HR4U is not flooded.
        part = codes.slice(i, i + BATCH);
        // eslint-disable-next-line no-await-in-loop
        const saved = await userMasterService.hr4uImportList(part);
        saved.forEach((x) => { all[x.employeeCode] = x; });
        setResults((r) => ({ ...r, ...Object.fromEntries(saved.map((x) => [x.employeeCode, x])) }));
        setProgress({ done: Math.min(i + BATCH, codes.length), total: codes.length });
      }
    } catch (e) {
      toast.error(e);
      const message = e?.message || 'The import failed. Please try again.';
      setResults((r) => ({ ...r, ...Object.fromEntries(part.map((c) => [c, { employeeCode: c, result: 'Failed', message }])) }));
    } finally {
      const n = (k) => Object.values(all).filter((x) => x.result === k).length;
      const text = `${n('Created')} created, ${n('Updated')} updated, ${n('NeedsInput')} need more values, ${n('Failed')} not saved.`;
      if (Object.keys(all).length) { if (n('Failed') + n('NeedsInput') > 0) toast.warning(text); else toast.success(text); }
      setSelected(new Set()); setProgress(null);
    }
  };

  const download = async () => {
    setExporting(true);
    try {
      await exportTable({ fileName: `Missing_Employees_${report.from}_to_${report.to}`, sheetName: 'Employees',
        columns: ['Employee code', 'Name', 'E-mail', 'Business', 'Operating unit', 'Department', 'Designation', 'HR4U status', 'Created on', 'Modified on', 'Last working date', 'Not matched', 'Import result'],
        rows: rows.map((r) => [r.code, r.name, r.email, r.employee.business, r.unit, r.department, r.employee.designation, r.status, r.createdOn ? day(r.createdOn) : '', r.modifiedOn ? day(r.modifiedOn) : '', r.lastWorkingDate ? formatDate(r.lastWorkingDate) : '', (r.employee.notMatched || []).join('; '), results[r.code] ? `${results[r.code].result}: ${results[r.code].message}` : '']) });
    } catch (e) { toast.error(e); } finally { setExporting(false); }
  };

  const action = (r) => (SAVED.includes(results[r.code]?.result)
    ? <span className="badge text-bg-success">{results[r.code].result === 'Created' ? 'Imported' : 'Updated'}</span>
    : <button type="button" className="btn btn-sm btn-primary" disabled={!canImport || !!progress} onClick={() => run([r.code])}><i className="fa-solid fa-file-import me-1" />Import</button>);

  /** Message of the import in a row of its own below the employee. The Import button stays, so that it can be tried again. */
  const problem = (r) => {
    const x = results[r.code];
    if (!x || (SAVED.includes(x.result) && !x.employee?.notMatched?.length)) return null;
    return (
      <div className="text-danger small d-flex flex-wrap align-items-center gap-2" role="alert">
        <span><i className="fa-solid fa-circle-exclamation me-1" />{x.message}</span>
        {x.result === 'NeedsInput' && <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => navigate(ROUTES.USERS, { state: { prefill: x.employee } })}>Complete in User Maintenance</button>}
      </div>
    );
  };

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-user-plus" title="Missing Data" subtitle="E-mail addresses of HR4U, created or modified in a period, that are not in NFA" breadcrumb={['Employee Sync', 'Missing Data']} />
      <UnitLimitNote scope={scope}>Only employees of this unit are listed.</UnitLimitNote>
      <div className="card nfa-card mb-3">
        <div className="card-body">
          <form className="row g-2 align-items-end" onSubmit={(e) => { e.preventDefault(); search(); }}>
            <div className="col-6 col-md-3"><FormField label="From date" htmlFor="me-from"><input id="me-from" type="date" className="form-control" max={query.to} value={query.from} onChange={(e) => setQuery((q) => ({ ...q, from: e.target.value }))} /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="To date" htmlFor="me-to"><input id="me-to" type="date" className="form-control" min={query.from} value={query.to} onChange={(e) => setQuery((q) => ({ ...q, to: e.target.value }))} /></FormField></div>
            <div className="col-12 col-md-3"><FormField label="Date in HR4U" htmlFor="me-basis"><SelectInput id="me-basis" value={query.basis} onChange={(v) => setQuery((q) => ({ ...q, basis: v || 'both' }))} options={BASIS} /></FormField></div>
            <div className="col-12 col-md-auto"><LoadingButton type="submit" loading={loading} icon="fa-solid fa-magnifying-glass">Show</LoadingButton></div>
          </form>
        </div>
      </div>

      {report && (
        <div className="card nfa-card">
          <div className="card-body">
            {!report.createdOnKnown && <div className="alert alert-warning small py-2">HR4U has no creation date, so the change date was used.</div>}
            {report.truncated && <div className="alert alert-warning small py-2">Only the first 20,000 records are shown. Please select a shorter period.</div>}
            {report.rows.length > missing.length && <div className="small text-body-secondary">{report.rows.length - missing.length} more in this period are in NFA already, have left or cannot be imported.</div>}
            <DataTable rows={rows} rowKey={(r) => r.code} pageSize={25} pageSizes={[25, 50, 100, 500]} resetKey={`${report.from}${report.to}${report.basis}${unit}|${department}`} emptyTitle="No missing employees"
              emptyMessage={report.rows.length ? 'No employee to import with this selection.' : 'HR4U has no records in this period.'} emptyIcon="fa-regular fa-circle-check" renderDetail={problem}
              toolbarStart={<>
                <select className="form-select form-select-sm" aria-label="Operating unit" value={unit} onChange={(e) => { setUnit(e.target.value); setDepartment(''); setSelected(new Set()); }}><option value="">All operating units</option>{units.map((o) => <option key={o.value}>{o.label}</option>)}</select>
                <select className="form-select form-select-sm" aria-label="Department" value={department} onChange={(e) => { setDepartment(e.target.value); setSelected(new Set()); }}><option value="">All departments</option>{departments.map((o) => <option key={o.value}>{o.label}</option>)}</select>
              </>}
              toolbar={<>
                <LoadingButton className="btn btn-sm btn-outline-success" loading={exporting} disabled={!rows.length} icon="fa-regular fa-file-excel" onClick={download}>Download ({rows.length})</LoadingButton>
                <LoadingButton className="btn btn-sm btn-primary" loading={!!progress} disabled={!chosen.length} icon="fa-solid fa-file-import" onClick={() => run(chosen.map((r) => r.code))}>{progress ? `${progress.done} of ${progress.total}` : `Import selected (${chosen.length})`}</LoadingButton>
              </>}
              columns={[
                { key: 'sel', sortable: false, label: 'Select', header: <input type="checkbox" className="form-check-input" aria-label="Select all employees that can be imported" checked={ready.length > 0 && chosen.length === ready.length} disabled={!ready.length || !!progress} onChange={toggleAll} />,
                  render: (r) => <input type="checkbox" className="form-check-input" aria-label={`Select ${r.name}`} checked={selected.has(r.code) && importable(r)} disabled={!importable(r) || !!progress} onChange={() => toggle(r.code)} /> },
                { key: 'code', header: 'Code', className: 'text-nowrap' },
                { key: 'email', header: 'Name / e-Mail', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-break">{r.email || '-'}</div></> },
                { key: 'unit', header: 'OU / Department', render: (r) => <><div>{r.unit || '-'}</div><div className="small text-body-secondary">{r.department}</div>{r.employee.notMatched?.map((x) => <div key={x} className="small text-danger">{x}</div>)}</> },
                { key: 'createdOn', header: 'Created', className: 'text-nowrap', render: (r) => day(r.createdOn) },
                { key: 'modifiedOn', header: 'Modified', className: 'text-nowrap', render: (r) => day(r.modifiedOn) },
                { key: 'lastWorkingDate', header: 'Last working date', className: 'text-nowrap', render: (r) => (r.lastWorkingDate ? formatDate(r.lastWorkingDate) : '-') },
                { key: 'act', header: '', sortable: false, className: 'text-end', render: action },
              ]} />
          </div>
        </div>
      )}
    </div>
  );
}
