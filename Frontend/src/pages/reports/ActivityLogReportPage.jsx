import { useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField, { SelectInput } from '../../components/common/FormField';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { logService } from '../../services/logService';
import { lookupService } from '../../services/lookupService';
import { downloadXlsx } from '../../utils/xlsx';

// Workflow-audit event codes → friendly activity labels (Requirement 6 activity types).
const ACTIVITY_TYPES = [
  { value: '', label: 'All activities' },
  { value: 'CREATED', label: 'Creation' },
  { value: 'SUBMITTED', label: 'Submission' },
  { value: 'APPROVED', label: 'Approval' },
  { value: 'FINAL_APPROVED', label: 'Final Approval' },
  { value: 'REJECTED', label: 'Rejection' },
  { value: 'RETURNED', label: 'Return for Correction' },
  { value: 'RETURN_CREATED', label: 'Return Initiated' },
  { value: 'RETURN_CLOSED', label: 'Return Closed' },
  { value: 'RESUBMITTED', label: 'Clarification Response / Resubmission' },
  { value: 'PEER_REMARK', label: 'Peer Review' },
  { value: 'REMINDER', label: 'Reminder' },
];
const label = (code) => ACTIVITY_TYPES.find((a) => a.value === code)?.label || code;
const EMPTY = { documentNo: '', operatingUnit: '', activityType: '', userId: '', fromDate: '', toDate: '', status: '' };

/** Requirement 6A — Activity Log Report: filtered, chronological activity history consolidated per document. */
export default function ActivityLogReportPage() {
  useDocumentTitle('Activity Log Report');
  const toast = useToast();
  const [f, setF] = useState(EMPTY);
  const [opts, setOpts] = useState({ ous: [], users: [], statuses: [] });
  const [state, setState] = useState({ loading: false, rows: [], searched: false });
  const set = (k) => (v) => setF((x) => ({ ...x, [k]: v }));

  useEffect(() => {
    Promise.all([lookupService.operatingUnits(), lookupService.users(''), lookupService.statuses()])
      .then(([ous, users, statuses]) => setOpts({ ous, users, statuses })).catch((e) => toast.error(e));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const run = async () => {
    setState((s) => ({ ...s, loading: true }));
    try {
      const rows = await logService.activityLog({
        documentNo: f.documentNo.trim() || null,
        operatingUnit: f.operatingUnit ? Number(f.operatingUnit) : null,
        activityType: f.activityType || null,
        userId: f.userId ? Number(f.userId) : null,
        fromDate: f.fromDate || null, toDate: f.toDate || null,
        status: f.status || null,
      });
      setState({ loading: false, rows, searched: true });
    } catch (e) { toast.error(e); setState((s) => ({ ...s, loading: false })); }
  };

  // Consolidate per document for display (one block per document number, chronological inside).
  const groups = useMemo(() => {
    const m = new Map();
    (state.rows || []).forEach((r) => { if (!m.has(r.documentNo)) m.set(r.documentNo, { documentNo: r.documentNo, proposalText: r.proposalText, rows: [] }); m.get(r.documentNo).rows.push(r); });
    return [...m.values()];
  }, [state.rows]);

  const exportExcel = () => {
    const stamp = new Date().toISOString().slice(0, 10);
    downloadXlsx(`activity-log-${stamp}`, [{
      name: 'Activity Log',
      columns: [
        { header: 'Document No.', key: 'documentNo' },
        { header: 'Proposal', key: 'proposalText' },
        { header: 'Date & Time', key: 'date' },
        { header: 'Activity', key: 'event', value: (r) => label(r.event) },
        { header: 'Description', key: 'description' },
        { header: 'Performed By', key: 'performedBy' },
        { header: 'From', key: 'fromUser', value: (r) => r.fromUser || '' },
        { header: 'To', key: 'toUser', value: (r) => r.toUser || '' },
        { header: 'Status', key: 'status' },
        { header: 'Operating Unit', key: 'ouName' },
      ],
      rows: state.rows || [],
    }]).catch((e) => toast.error(String(e)));
  };

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-clock-rotate-left" title="Activity Log Report" subtitle="Document activity history by filter" breadcrumb={['Reports', 'Activity Log']}
        actions={<button className="btn btn-outline-success" disabled={!state.rows.length} onClick={exportExcel}><i className="fa-solid fa-file-excel me-1" />Excel</button>} />

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <div className="row g-3">
            <div className="col-6 col-md-3"><FormField label="Document No."><input className="form-control" value={f.documentNo} onChange={(e) => set('documentNo')(e.target.value.replace(/\D/g, ''))} placeholder="e.g. 1024" /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="Operating Unit"><SelectInput value={f.operatingUnit} onChange={set('operatingUnit')} options={[{ value: '', label: 'All' }, ...opts.ous]} /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="Activity Type"><SelectInput value={f.activityType} onChange={set('activityType')} options={ACTIVITY_TYPES} /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="User"><SelectInput value={f.userId} onChange={set('userId')} options={[{ value: '', label: 'All' }, ...opts.users]} /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="Activity Date From"><input type="date" className="form-control" value={f.fromDate} onChange={(e) => set('fromDate')(e.target.value)} /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="Activity Date To"><input type="date" className="form-control" value={f.toDate} onChange={(e) => set('toDate')(e.target.value)} /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="Workflow Status"><SelectInput value={f.status} onChange={set('status')} options={[{ value: '', label: 'All' }, ...opts.statuses.map((s) => ({ value: s.label, label: s.label }))]} /></FormField></div>
            <div className="col-6 col-md-3 d-flex align-items-end gap-2">
              <button className="btn btn-primary" onClick={run} disabled={state.loading}><i className={`fa-solid ${state.loading ? 'fa-spinner fa-spin' : 'fa-magnifying-glass'} me-1`} />Search</button>
              <button className="btn btn-light" onClick={() => setF(EMPTY)}>Reset</button>
            </div>
          </div>
        </div>
      </div>

      {!state.searched ? (
        <div className="card nfa-card"><div className="card-body text-center text-body-secondary py-5"><i className="fa-solid fa-clock-rotate-left fa-2x mb-2 d-block" />Set filters and search to view the activity log.</div></div>
      ) : groups.length === 0 ? (
        <div className="card nfa-card"><div className="card-body text-center text-body-secondary py-5">No activity matches your filters.</div></div>
      ) : groups.map((g) => (
        <div className="card nfa-card mb-3" key={g.documentNo}>
          <div className="card-header"><i className="fa-solid fa-file-lines me-2" /><span className="fw-semibold text-primary">{g.documentNo}</span><span className="ms-2 text-body-secondary">{g.proposalText}</span><span className="badge bg-secondary-subtle text-secondary-emphasis ms-2">{g.rows.length} activities</span></div>
          <div className="card-body p-0">
            <DataTable rows={g.rows} searchable={false} pageSize={15} rowKey={(r, i) => `${g.documentNo}-${i}`}
              columns={[
                { key: 'date', header: 'Date & Time', render: (r) => <span className="text-nowrap">{r.date}</span> },
                { key: 'event', header: 'Activity', render: (r) => <span className="badge bg-info-subtle text-info-emphasis">{label(r.event)}</span> },
                { key: 'description', header: 'Description', render: (r) => <span className="text-truncate-2">{r.description}</span> },
                { key: 'performedBy', header: 'Performed By', hideOnMobile: true },
                { key: 'flow', header: 'From → To', hideOnMobile: true, render: (r) => (r.fromUser || r.toUser) ? `${r.fromUser || '—'} → ${r.toUser || '—'}` : '—' },
                { key: 'status', header: 'Status', hideOnMobile: true },
              ]} />
          </div>
        </div>
      ))}
    </div>
  );
}
