import { useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import UnitLimitNote, { useUnitScope } from '../../components/admin/UnitLimitNote';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { userMasterService } from '../../services/userMasterService';
import { exportTable } from '../../utils/excel';
import { formatDateTime } from '../../utils/formatters';

const options = (rows, key) => [...new Set(rows.map((r) => r[key]).filter(Boolean))].sort().map((v) => ({ value: v, label: v }));

/** Employee Sync → Discrepancy Data, and with errorsOnly → Sync Error: employees that were not saved, and the error files. */
export default function DiscrepancyReportPage({ errorsOnly = false }) {
  const title = errorsOnly ? 'Sync Error' : 'Discrepancy Data';
  useDocumentTitle(title);
  const toast = useToast();
  const scope = useUnitScope();
  const [rows, setRows] = useState(null);
  const [files, setFiles] = useState([]);
  const [filter, setFilter] = useState({ ouName: '', field: '', result: '' });
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    userMasterService.hr4uDiscrepancyRows(errorsOnly).then(setRows).catch((e) => { toast.error(e); setRows([]); });
    if (errorsOnly) userMasterService.hr4uSyncErrors().then(setFiles).catch((e) => toast.error(e));
  }, [errorsOnly, toast]);

  const visible = useMemo(() => (rows || []).filter((r) => Object.entries(filter).every(([k, v]) => v === '' || r[k] === v)), [rows, filter]);
  const set = (k) => (v) => setFilter((f) => ({ ...f, [k]: v }));
  const download = async () => {
    setBusy(true);
    try {
      if (!errorsOnly) await userMasterService.hr4uDiscrepancies();
      else await exportTable({ fileName: 'HR4U_Sync_Errors', sheetName: 'Sync errors', columns: ['Employee code', 'Name', 'E-mail', 'Operating unit', 'Department in HR4U', 'Field', 'Value in HR4U', 'Problem'],
        rows: visible.map((r) => [r.employeeCode, r.name, r.email, r.ouName || r.hr4uUnit, r.department, r.field, r.value, r.problem]) });
    } catch (e) { toast.error(e); } finally { setBusy(false); }
  };

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon={errorsOnly ? 'fa-solid fa-file-circle-exclamation' : 'fa-solid fa-triangle-exclamation'} title={title} breadcrumb={['Employee Sync', title]}
        subtitle={`${errorsOnly ? 'Employees that could not be saved in NFA' : 'Differences between HR4U and NFA'}${rows?.length ? `, synchronisation of ${formatDateTime(rows[0].runOn)}` : ', last synchronisation'}`}
        actions={<LoadingButton className="btn btn-outline-success" loading={busy} disabled={!rows?.length} icon="fa-regular fa-file-excel" onClick={download}>Download Excel</LoadingButton>} />
      <UnitLimitNote scope={scope}>Employees whose unit is not known in NFA are shown to users of all units only.</UnitLimitNote>

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <div className="row g-2 mb-2">
            <div className="col-12 col-md-4"><FormField label="Operating unit" htmlFor="dr-ou"><SelectInput id="dr-ou" value={filter.ouName} onChange={set('ouName')} options={options(rows || [], 'ouName')} placeholder="All" /></FormField></div>
            <div className="col-6 col-md-4"><FormField label="Field" htmlFor="dr-field"><SelectInput id="dr-field" value={filter.field} onChange={set('field')} options={options(rows || [], 'field')} placeholder="All" /></FormField></div>
            {!errorsOnly && <div className="col-6 col-md-4"><FormField label="Result" htmlFor="dr-result"><SelectInput id="dr-result" value={filter.result} onChange={set('result')} options={options(rows || [], 'result')} placeholder="All" /></FormField></div>}
          </div>
          <DataTable loading={!rows} rows={visible} rowKey={(r, i) => `${r.employeeCode}-${r.field}-${i}`} pageSize={25} pageSizes={[25, 50, 100, 500]} resetKey={JSON.stringify(filter)}
            emptyTitle={errorsOnly ? 'No sync errors' : 'No discrepancies'} emptyMessage={rows?.length ? 'Change the filters.' : 'The last synchronisation found no problems.'} emptyIcon="fa-regular fa-circle-check"
            columns={[
              { key: 'employeeCode', header: 'Code', className: 'text-nowrap' },
              { key: 'name', header: 'Name', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary text-break">{r.email}</div></> },
              { key: 'ouName', header: 'OU / Department', render: (r) => <><div>{r.ouName || <span className="text-danger">{r.hr4uUnit ? `${r.hr4uUnit} (not in NFA)` : 'Not known'}</span>}</div><div className="small text-body-secondary">{r.department}</div></> },
              ...(errorsOnly ? [] : [{ key: 'result', header: 'NFA user', className: 'text-nowrap' }]),
              { key: 'field', header: 'Field' },
              { key: 'value', header: 'Value in HR4U', render: (r) => <span className="text-break">{r.value || '-'}</span> },
              { key: 'problem', header: 'Problem', render: (r) => <span className="small">{r.problem}</span> },
            ]} />
        </div>
      </div>

      {errorsOnly && scope?.allUnits && (
        <div className="card nfa-card">
          <div className="card-body">
            <h6>Error files</h6>
            <p className="small text-body-secondary">One file per synchronisation with problems, newest first.</p>
            <DataTable rows={files} rowKey={(r) => r.name} pageSize={10} searchable={false} emptyTitle="There are no error files" emptyIcon="fa-regular fa-circle-check"
              columns={[
                { key: 'createdOn', header: 'Time', render: (r) => formatDateTime(r.createdOn) }, { key: 'issues', header: 'Problems' }, { key: 'name', header: 'File', hideOnMobile: true },
                { key: 'act', header: '', sortable: false, className: 'text-end', render: (r) => <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => userMasterService.hr4uSyncErrorFile(r.name).catch((e) => toast.error(e))}><i className="fa-solid fa-download me-1" />Download</button> },
              ]} />
          </div>
        </div>
      )}
    </div>
  );
}
