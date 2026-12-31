import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { LoadingBlock } from '../../components/common/Loader';
import UnitLimitNote, { useUnitScope } from '../../components/admin/UnitLimitNote';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { ROUTES } from '../../routes/routePaths';
import { userMasterService } from '../../services/userMasterService';
import { exportTable } from '../../utils/excel';

const STEP_ICON = { ok: 'fa-circle-check text-success', problem: 'fa-circle-xmark text-danger' };

/** The way of one employee from HR4U to NFA, step by step. */
function PresentStatus({ trace, onClose }) {
  return (
    <section className="nfa-present" aria-label="Present status" aria-live="polite">
      <header><b>Present status</b><span className="text-break">{trace.email}</span>
        <button type="button" className="btn-close" aria-label="Close" onClick={onClose} /></header>
      {trace.loading ? <LoadingBlock rows={2} /> : (
        <ul>
          {trace.steps?.map((x, i) => (
            <li key={i}><i className={`fa-solid ${STEP_ICON[x.state] || 'fa-circle-info text-body-secondary'}`} aria-label={x.state} />
              <div><b>{x.title}</b><span className="text-break">{x.detail}</span></div></li>
          ))}
        </ul>
      )}
    </section>
  );
}

/** Employee Sync → Sync Data: import and synchronise NFA users from HR4U. Reports: Missing Data, Discrepancy Data, Sync Error. */
export default function SyncUserPage({ perms = {} }) {
  useDocumentTitle('Sync Data');
  const toast = useToast();
  const navigate = useNavigate();
  const scope = useUnitScope();
  const canImport = perms.canCreate !== false;
  const mayCheck = !!scope?.allUnits;
  const [hr4u, setHr4u] = useState({ search: '', loading: false, searched: false, rows: [], message: '', syncing: false, importing: '' });
  const [result, setResult] = useState(null);         // result of the last "Sync all"
  // Present status of one employee, shown below its line: { code, email, loading, steps }. code null = an e-mail that the search did not find.
  const [trace, setTrace] = useState(null);
  const [exporting, setExporting] = useState('');

  // ---- HR4U Excel export: all records, the search results, or one employee
  const exportHr4u = async (scope, codes) => {
    setExporting(scope);
    try {
      const r = await userMasterService.hr4uExport(codes || null);
      if (!r.rows?.length) { toast.warning('No employees to export.'); return; }
      await exportTable({ fileName: scope === 'all' ? 'HR4U_Active_Employees' : scope === 'one' ? `HR4U_Employee_${codes[0]}` : 'HR4U_Search_Results', sheetName: 'HR4U', columns: r.columns, rows: r.rows });
      if (r.fromLocalCopy) toast.warning(r.message); else toast.success(r.message || `${r.rows.length} employee(s) exported.`);
    } catch (e) { toast.error(e); } finally { setExporting(''); }
  };

  // ---- Search is read-only; Import saves MSSQL employee_master and NFA_USER_MASTER ----
  const searchHr4u = async () => {
    const term = hr4u.search.trim();
    if (term.length < 3) { toast.warning('Enter at least 3 characters of the employee code, name or e-mail.'); return; }
    setTrace(null);
    setHr4u((h) => ({ ...h, loading: true }));
    try {
      const { items, message } = await userMasterService.hr4uSearch(term);
      if (message) toast.warning(message);
      setHr4u((h) => ({ ...h, loading: false, searched: true, rows: items, message }));
      if (!items.length && mayCheck && /^\S+@\S+$/.test(term)) runTrace(null, term);   // not found: show at once where the employee stops
    } catch (e) { toast.error(e); setHr4u((h) => ({ ...h, loading: false })); }
  };
  const syncHr4u = async () => {
    setHr4u((h) => ({ ...h, syncing: true }));
    try {
      const r = await userMasterService.hr4uSync();
      if (r.users?.issues > 0) toast.warning(r.message); else toast.success(r.message || 'HR4U sync done.');
      setResult(r);
    } catch (e) { toast.error(e); }
    finally { setHr4u((h) => ({ ...h, syncing: false })); }
  };
  /** Follows one employee from HR4U to NFA; nothing is changed. A second click on the eye closes the result. */
  const runTrace = async (code, email) => {
    if (code && trace?.code === code) { setTrace(null); return; }
    const key = `${code}|${email}`;
    const mine = (t) => t && `${t.code}|${t.email}` === key;   // the answer of an older click is ignored
    setTrace({ code, email, loading: true, steps: null });
    try { const steps = await userMasterService.hr4uTrace(email.trim()); setTrace((t) => (mine(t) ? { ...t, loading: false, steps } : t)); }
    catch (e) { toast.error(e); setTrace((t) => (mine(t) ? null : t)); }
  };
  // Import = employee -> MSSQL employee_master and NFA_USER_MASTER (insert or update).
  // When mandatory NFA values could not be matched nothing is saved; User Maintenance opens the pre-filled form to complete them.
  const importHr4u = async (r) => {
    setHr4u((h) => ({ ...h, importing: r.employeeCode }));
    try {
      const res = await userMasterService.hr4uImport(r);
      if (res.action === 'NeedsInput') {
        toast.warning(res.message || 'Please complete the missing values.');
        navigate(ROUTES.USERS, { state: { prefill: res.employee || r } });
        return;
      }
      if (res.employee?.notMatched?.length) toast.warning(res.message); else toast.success(res.message || 'User saved in NFA.');
      setTrace(null);   // the status shown before the import is no longer right
      setHr4u((h) => ({ ...h, importing: '', rows: h.rows.map((x) => (x.employeeCode === r.employeeCode ? { ...x, existingUserId: res.user?.userId ?? x.existingUserId, existingStatus: Number(res.user?.active ?? 1) === 1 ? 'Active' : 'Inactive' } : x)) }));
    } catch (e) { toast.error(e); setHr4u((h) => ({ ...h, importing: '' })); }
  };

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-cloud-arrow-down" title="Sync Data" subtitle="Import users from HR4U and check the differences" breadcrumb={['Employee Sync', 'Sync Data']}
        actions={<>
          {hr4u.rows.length > 0 && (
            <LoadingButton className="btn btn-outline-success" loading={exporting === 'results'} disabled={!!exporting} icon="fa-regular fa-file-excel"
              onClick={() => exportHr4u('results', hr4u.rows.map((x) => x.employeeCode))}>Download Search Result ({hr4u.rows.length})</LoadingButton>
          )}
          <LoadingButton className="btn btn-outline-success" loading={exporting === 'all'} disabled={!!exporting} icon="fa-regular fa-file-excel"
            onClick={() => exportHr4u('all')}>Download All Active Users</LoadingButton>
          {scope?.allUnits && <LoadingButton className="btn btn-primary" loading={hr4u.syncing} icon="fa-solid fa-arrows-rotate" disabled={!canImport} onClick={syncHr4u}>Sync all from HR4U</LoadingButton>}
        </>} />

      <UnitLimitNote scope={scope}>You can search and import employees of this unit.</UnitLimitNote>

      {result && (
        <div className={`alert ${result.users?.issues > 0 ? 'alert-warning' : 'alert-success'} d-flex flex-wrap align-items-center gap-2 py-2`}>
          <span>{result.message}</span>
          {result.users?.issues > 0 && <button type="button" className="btn btn-sm btn-outline-primary ms-auto" onClick={() => navigate(ROUTES.USERS, { state: { review: true } })}>Review user master</button>}
        </div>
      )}

      <div className="card nfa-card">
        <div className="card-body">
          <div className="row g-2 align-items-end mb-3">
            <div className="col">
              <FormField label="Employee code, name or e-mail" htmlFor="hr4u-search">
                <input id="hr4u-search" className="form-control" autoFocus maxLength={100} value={hr4u.search}
                  onChange={(e) => setHr4u((h) => ({ ...h, search: e.target.value }))}
                  onKeyDown={(e) => { if (e.key === 'Enter') searchHr4u(); }} placeholder="e.g. 50231, Santosh, santosh.dash@" />
              </FormField>
            </div>
            <div className="col-auto"><LoadingButton loading={hr4u.loading} icon="fa-solid fa-magnifying-glass" onClick={searchHr4u}>Search</LoadingButton></div>
          </div>
          {hr4u.message && <div className="alert alert-warning small py-2"><i className="fa-solid fa-triangle-exclamation me-1" />{hr4u.message}</div>}
          {(hr4u.searched || hr4u.loading) && (
            <DataTable loading={hr4u.loading} rows={hr4u.rows} rowKey={(r) => r.employeeCode} pageSize={15} searchable={false} dense
              emptyTitle="No employee found" emptyMessage="Try another code, name or e-mail." emptyIcon="fa-solid fa-user-slash"
              renderDetail={(r) => (trace?.code === r.employeeCode ? <PresentStatus trace={trace} onClose={() => setTrace(null)} /> : null)}
              columns={[
                { key: 'employeeCode', header: 'Code', className: 'text-nowrap' },
                { key: 'name', header: 'Name', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary">{r.userName}</div></> },
                { key: 'email', header: 'e-Mail', render: (r) => <span className="text-break">{r.email}</span> },
                { key: 'business', header: 'Business / Unit', hideOnMobile: true, render: (r) => <><div>{r.business || '-'}</div><div className="small text-body-secondary">{r.operatingUnit}</div></> },
                { key: 'department', header: 'Department / Designation', hideOnMobile: true, render: (r) => <><div>{r.department || '-'}</div><div className="small text-body-secondary">{r.designation}</div>{r.notMatched?.map((x) => <div key={x} className="small text-danger">{x}</div>)}</> },
                { key: 'existingStatus', header: 'NFA', className: 'text-nowrap', render: (r) => (<>{r.existingUserId
                  ? <span className={`badge ${r.existingStatus === 'Active' ? 'text-bg-success' : 'text-bg-secondary'}`}>{r.existingStatus}</span>
                  : <span className="badge text-bg-light border">New</span>}
                  {mayCheck && r.email && (
                    <button type="button" className={`btn btn-sm nfa-eye ${trace?.code === r.employeeCode ? 'on' : ''}`} title="Present status" aria-label={`Present status of ${r.name}`}
                      aria-expanded={trace?.code === r.employeeCode} onClick={() => runTrace(r.employeeCode, r.email)}>
                      <i className={`fa-regular ${trace?.code === r.employeeCode ? 'fa-eye-slash' : 'fa-eye'}`} aria-hidden="true" />
                    </button>
                  )}</>) },
                { key: 'actions', header: '', sortable: false, className: 'text-end text-nowrap', render: (r) => (<>
                  <button className="btn btn-sm btn-outline-success me-1" title="Download this record (Excel)" disabled={!!exporting}
                    onClick={() => exportHr4u('one', [r.employeeCode])}><i className="fa-regular fa-file-excel" /></button>
                  <LoadingButton className="btn btn-sm btn-primary" loading={hr4u.importing === r.employeeCode} disabled={!canImport || (!!hr4u.importing && hr4u.importing !== r.employeeCode)}
                    icon="fa-solid fa-file-import" title={r.existingUserId ? 'Update the NFA user from HR4U' : 'Create the NFA user from HR4U'}
                    onClick={() => importHr4u(r)}>{r.existingUserId ? 'Import (update)' : 'Import'}</LoadingButton></>) },
              ]} />
          )}
          {trace && !trace.code && <PresentStatus trace={trace} onClose={() => setTrace(null)} />}
          {!hr4u.searched && !hr4u.loading && <p className="small text-body-secondary mb-0"><i className="fa-solid fa-circle-info me-1" />Searches HR4U (employee master) live – nothing is saved by the search. Import saves the employee in NFA (new or update). The downloads are Excel files.</p>}
        </div>
      </div>
    </div>
  );
}
