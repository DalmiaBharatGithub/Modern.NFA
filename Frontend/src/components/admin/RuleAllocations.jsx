import { useEffect, useMemo, useState } from 'react';
import DataTable from '../common/DataTable';
import FormField, { SelectInput } from '../common/FormField';
import LoadingButton from '../common/LoadingButton';
import { useToast } from '../../context/ToastContext';
import { ruleService } from '../../services/ruleService';
import { exportTable } from '../../utils/excel';

const SOURCES = [{ value: 'default', label: 'Default (user type, role)' }, { value: 'admin', label: 'Allocated by admin' }];
const sourceText = (r) => (r.byAdmin ? 'Allocated by admin' : 'Default');

/** Rules → Users by rule: which user has which rule, why, and what the rule contains. Download as Excel. */
export default function RuleAllocations() {
  const toast = useToast();
  const [data, setData] = useState(null);
  const [filter, setFilter] = useState({ ruleId: '', source: '', ouName: '' });
  const [busy, setBusy] = useState(false);
  useEffect(() => { ruleService.allocations().then(setData).catch((e) => { toast.error(e); setData({ rules: [], rows: [] }); }); }, [toast]);

  const rules = useMemo(() => new Map((data?.rules || []).map((r) => [r.id, r])), [data]);
  const units = useMemo(() => [...new Set((data?.rows || []).map((r) => r.ouName).filter(Boolean))].sort().map((v) => ({ value: v, label: v })), [data]);
  const rows = useMemo(() => (data?.rows || []).filter((r) => (filter.ruleId === '' || r.ruleId === Number(filter.ruleId)) && (filter.source === '' || r.byAdmin === (filter.source === 'admin')) && (filter.ouName === '' || r.ouName === filter.ouName))
    .map((r) => ({ ...r, ruleName: rules.get(r.ruleId)?.name || '', options: rules.get(r.ruleId)?.options || '' })), [data, filter, rules]);
  const set = (k) => (v) => setFilter((f) => ({ ...f, [k]: v }));

  const download = async () => {
    setBusy(true);
    try {
      await exportTable({ fileName: 'Users_by_Rule', sheetName: 'Users by rule', columns: ['Employee code', 'Name', 'E-mail', 'Operating unit', 'Department', 'User type', 'Rule', 'Allocation', 'Reason', 'Included options'],
        rows: rows.map((r) => [r.userCode, r.name, r.email, r.ouName, r.department, r.userType, r.ruleName, sourceText(r), r.detail, r.options]) });
    } catch (e) { toast.error(e); } finally { setBusy(false); }
  };

  return (
    <>
      <div className="row g-2 align-items-end mb-2">
        <div className="col-12 col-md-4"><FormField label="Rule" htmlFor="ra-rule"><SelectInput id="ra-rule" value={filter.ruleId} onChange={set('ruleId')} options={(data?.rules || []).map((r) => ({ value: r.id, label: r.name }))} placeholder="All" /></FormField></div>
        <div className="col-12 col-md-3"><FormField label="Allocation" htmlFor="ra-src"><SelectInput id="ra-src" value={filter.source} onChange={set('source')} options={SOURCES} placeholder="All" /></FormField></div>
        <div className="col-12 col-md-3"><FormField label="Operating unit" htmlFor="ra-ou"><SelectInput id="ra-ou" value={filter.ouName} onChange={set('ouName')} options={units} placeholder="All" /></FormField></div>
        <div className="col-12 col-md-auto ms-auto"><LoadingButton className="btn btn-outline-success" loading={busy} disabled={!rows.length} icon="fa-regular fa-file-excel" onClick={download}>Download ({rows.length})</LoadingButton></div>
      </div>
      <p className="small text-body-secondary">Active users with the rules in force. Rules 5 to 11 apply to everybody and are not repeated here.</p>
      <DataTable loading={!data} rows={rows} rowKey={(r) => `${r.userId}-${r.ruleId}`} pageSize={25} pageSizes={[25, 50, 100, 500]} resetKey={JSON.stringify(filter)} emptyTitle="No users found" emptyMessage="Change the filters." emptyIcon="fa-solid fa-users"
        columns={[
          { key: 'userCode', header: 'Code', className: 'text-nowrap' },
          { key: 'name', header: 'Name', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary text-break">{r.email}</div></> },
          { key: 'ouName', header: 'OU / Department', render: (r) => <><div>{r.ouName || '-'}</div><div className="small text-body-secondary">{r.department}</div></> },
          { key: 'userType', header: 'User type' },
          { key: 'ruleName', header: 'Rule', render: (r) => <span className="fw-semibold">{r.ruleName}</span> },
          { key: 'byAdmin', header: 'Allocation', sortValue: sourceText, render: (r) => <><span className={`tag ${r.byAdmin ? 'tag-accent' : ''}`}>{sourceText(r)}</span><div className="small text-body-secondary mt-1">{r.detail}</div></> },
          { key: 'options', header: 'Included options', render: (r) => <span className="small">{r.options || '-'}</span> },
        ]} />
    </>
  );
}
