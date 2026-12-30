import { useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import StatusBadge from '../../components/common/StatusBadge';
import NfaSearchFilters, { EMPTY_FILTERS } from '../../components/nfa/NfaSearchFilters';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { logService } from '../../services/logService';
import { lookupService } from '../../services/lookupService';
import { DOC_STATUS, STATUS_META, effectiveStatus } from '../../utils/constants';
import { formatDate, formatLacs } from '../../utils/formatters';
import { downloadXlsx } from '../../utils/xlsx';

const statusOf = (r) => effectiveStatus(r.status, r.returnStatus);
const statusLabel = (r) => STATUS_META[statusOf(r)]?.label || r.statusText || 'Unknown';
const ageDays = (r) => { const d = new Date(r.createdOn); return Number.isNaN(d.getTime()) ? null : Math.max(0, Math.floor((Date.now() - d.getTime()) / 86400000)); };
function groupBy(rows, keyFn) {
  const m = new Map();
  rows.forEach((r) => { const k = (keyFn(r) ?? '').toString().trim() || '—'; m.set(k, (m.get(k) || 0) + 1); });
  return [...m.entries()].map(([label, count]) => ({ label, count })).sort((a, b) => b.count - a.count);
}

const REPORTS = {
  register: { title: 'NFA Register', icon: 'fa-solid fa-table-list', subtitle: 'All NFAs matching the filters' },
  summary: { title: 'Status Summary', icon: 'fa-solid fa-chart-pie', subtitle: 'Counts by status, group and document type' },
  aging: { title: 'Approval Aging', icon: 'fa-solid fa-stopwatch', subtitle: 'NFAs under approval, oldest first' },
};

/** Basic reports — all driven by the shared NFA filter set with Excel export. */
export default function ReportsPage({ report = 'register' }) {
  const meta = REPORTS[report] || REPORTS.register;
  useDocumentTitle(meta.title);
  const toast = useToast();
  const [f, setF] = useState(EMPTY_FILTERS);
  const [opts, setOpts] = useState({});
  const [state, setState] = useState({ loading: true, rows: [], searched: false });
  const [panel, setPanel] = useState(() => typeof window === 'undefined' || window.innerWidth >= 1200);
  const set = (k) => (v) => setF((x) => ({ ...x, [k]: v }));

  const run = async (filters) => {
    setState((s) => ({ ...s, loading: true }));
    try { const rows = await logService.search(filters, 'REPORT'); setState({ loading: false, rows, searched: true }); }
    catch (e) { toast.error(e); setState((s) => ({ ...s, loading: false })); }
  };

  useEffect(() => {
    Promise.all([lookupService.financialYears(), lookupService.nfaTypes(), lookupService.allDocumentTypes(), lookupService.statuses(), logService.myUnits('REPORT'), lookupService.departments(), lookupService.users(''), logService.userContext()])
      .then(([fy, types, docTypes, statuses, ous, depts, users, ctx]) => {
        setOpts({ fy, types, docTypes, statuses, ous, depts, users });
        const init = { ...EMPTY_FILTERS, financialYears: ctx.defaultFY ? [ctx.defaultFY] : [] };
        setF(init); run(init);
      }).catch((e) => { toast.error(e); setState({ loading: false, rows: [], searched: true }); });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [report]);

  const rows = state.rows || [];
  const aging = useMemo(() => rows.filter((r) => [DOC_STATUS.SUBMITTED, DOC_STATUS.UNDER_APPROVAL].includes(statusOf(r)))
    .map((r) => ({ ...r, age: ageDays(r) })).sort((x, y) => (y.age || 0) - (x.age || 0)), [rows]);

  const exportExcel = async () => {
    const stamp = new Date().toISOString().slice(0, 10);
    if (report === 'summary') {
      try {
        // Per-stage timeline for every document in the result, then enrich each row with the final-action
        // date, submission→approval ageing and the "O-O-O-O" holding-day timeline.
        const stages = await logService.stages(rows.map((r) => r.documentNo));
        const byDoc = new Map();
        stages.forEach((s) => { const k = String(Number(String(s.documentNo).replace(/\D/g, ''))); if (!byDoc.has(k)) byDoc.set(k, []); byDoc.get(k).push(s); });
        const detail = rows.map((r) => {
          const st = (byDoc.get(String(Number(String(r.documentNo).replace(/\D/g, '')))) || []).slice().sort((a, b) => a.level - b.level);
          const recs = st.map((s) => s.receivedOn).filter(Boolean).map((d) => new Date(d).getTime());
          const acts = st.map((s) => s.actionedOn).filter(Boolean).map((d) => new Date(d).getTime());
          const finalAction = acts.length ? new Date(Math.max(...acts)) : null;
          const ageing = recs.length && acts.length ? Math.max(0, Math.round((Math.max(...acts) - Math.min(...recs)) / 86400000)) : null;
          const timeline = st.length ? st.map((s) => `O(${s.holdingDays}d)`).join(' - ') : '—';
          return { ...r, _finalAction: finalAction, _ageing: ageing, _timeline: timeline };
        });

        // Sheet 1 — all summaries in one fine tabular form (dimension / value / count).
        const summaryRows = [];
        const push = (dim, data) => data.forEach((d) => summaryRows.push({ dimension: dim, value: d.label, count: d.count }));
        push('By Status', groupBy(rows, statusLabel));
        push('By Document Group', groupBy(rows, (r) => r.nfaTypeName));
        push('By Document Type', groupBy(rows, (r) => r.docTypeName));
        push('By Operating Unit', groupBy(rows, (r) => r.ouName));
        push('By Department', groupBy(rows, (r) => r.deptName));
        summaryRows.push({ dimension: 'Total', value: 'All NFAs', count: rows.length });

        const detailCols = [
          { header: 'Document No.', key: 'documentNo' },
          { header: 'Creation Date', key: 'creationDate', value: (r) => formatDate(r.creationDate || r.createdOn) },
          { header: 'Final Action Date', key: 'finalAction', value: (r) => (r._finalAction ? formatDate(r._finalAction) : '—') },
          { header: 'Document Type', key: 'docTypeName' },
          { header: 'OU', key: 'ouName' },
          { header: 'Department', key: 'deptName' },
          { header: 'Status', key: 'status', value: (r) => statusLabel(r) },
          { header: 'FY', key: 'financialYear' },
          { header: 'Proposal Text', key: 'title' },
          { header: 'Value (₹ Lacs)', key: 'cost', value: (r) => Number(r.cost) || 0 },
          { header: 'Ageing Submission→Approval (days)', key: 'ageing', value: (r) => (r._ageing ?? '—') },
          { header: 'Timeline (holding days per stage)', key: 'timeline', value: (r) => r._timeline },
        ];

        // One detail sheet per summary (status), after the consolidated summary sheet.
        const used = new Set();
        const sheetName = (label) => {
          let n = (label || 'Unknown').replace(/[\\/?*[\]:]/g, ' ').trim().slice(0, 28) || 'Status';
          let i = 1; let name = n; while (used.has(name.toLowerCase())) name = `${n.slice(0, 25)} (${++i})`;
          used.add(name.toLowerCase()); return name;
        };
        const statuses = [...new Set(detail.map(statusLabel))];
        const detailSheets = statuses.map((label) => ({
          name: sheetName(label), columns: detailCols, rows: detail.filter((r) => statusLabel(r) === label),
        }));

        await downloadXlsx(`status-summary-${stamp}`, [
          { name: 'Status Summary', columns: [{ header: 'Summary', key: 'dimension' }, { header: 'Value', key: 'value' }, { header: 'Count', key: 'count' }], rows: summaryRows },
          ...detailSheets,
        ]);
      } catch (e) { toast.error(String(e)); }
      return;
    }
    const data = report === 'aging' ? aging : rows;
    const cols = [
      { header: 'NFA ID', key: 'documentNo' }, { header: 'Description', key: 'title' }, { header: 'FY', key: 'financialYear' },
      { header: 'Submitted', key: 'createdOn', value: (r) => formatDate(r.createdOn) }, { header: 'Operating Unit', key: 'ouName' },
      { header: 'Department', key: 'deptName' }, { header: 'Group', key: 'nfaTypeName' }, { header: 'Document Type', key: 'docTypeName' },
      { header: 'Cost (Lacs)', key: 'cost', value: (r) => Number(r.cost) || 0 }, { header: 'Owner', key: 'owner' },
      { header: 'Status', key: 'statusText', value: (r) => statusLabel(r) },
      ...(report === 'aging' ? [{ header: 'Age (days)', key: 'age', value: (r) => r.age }] : []),
    ];
    downloadXlsx(`${report}-${stamp}`, [{ name: meta.title.slice(0, 31), columns: cols, rows: data }]).catch((e) => toast.error(String(e)));
  };

  const baseCols = [
    { key: 'documentNo', header: 'NFA ID', render: (r) => <span className="fw-semibold text-primary text-nowrap">{r.documentNo}</span> },
    { key: 'title', header: 'Description', render: (r) => <span className="text-truncate-2">{r.title}</span> },
    { key: 'nfaTypeName', header: 'Group', hideOnMobile: true },
    { key: 'ouName', header: 'OU', hideOnMobile: true },
    { key: 'cost', header: 'Cost (₹ L)', className: 'text-end', render: (r) => formatLacs(r.cost) },
    { key: 'createdOn', header: 'Submitted', render: (r) => formatDate(r.createdOn), hideOnMobile: true },
    { key: 'status', header: 'Status', render: (r) => <StatusBadge status={statusOf(r)} /> },
  ];
  const agingCols = [...baseCols.slice(0, 6), { key: 'age', header: 'Age (d)', className: 'text-end', render: (r) => (r.age ?? '—') }, baseCols[6]];

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon={meta.icon} title={meta.title} subtitle={meta.subtitle} breadcrumb={['Reports', meta.title]}
        actions={<>
          <button className="btn btn-outline-primary d-xl-none" onClick={() => setPanel((p) => !p)}><i className="fa-solid fa-sliders me-1" />Filters</button>
          <button className="btn btn-outline-success" disabled={!rows.length} onClick={exportExcel}><i className="fa-solid fa-file-excel me-1" />Excel</button>
        </>} />
      <div className="row g-3">
        <aside className={`col-12 col-xl-3 ${panel ? '' : 'd-none d-xl-block'}`}>
          <NfaSearchFilters f={f} set={set} opts={opts} onSearch={() => run(f)} onReset={() => setF(EMPTY_FILTERS)} loading={state.loading} />
        </aside>
        <section className={`col-12 ${panel ? 'col-xl-9' : ''}`}>
          {report === 'summary' ? (
            <div className="row g-3">
              {[['By status', 'fa-solid fa-chart-pie', groupBy(rows, statusLabel)], ['By document group', 'fa-solid fa-layer-group', groupBy(rows, (r) => r.nfaTypeName)],
                ['By document type', 'fa-solid fa-file-lines', groupBy(rows, (r) => r.docTypeName)], ['By operating unit', 'fa-solid fa-building', groupBy(rows, (r) => r.ouName)]].map(([title, icon, data]) => (
                <div className="col-12 col-md-6" key={title}>
                  <div className="card nfa-card">
                    <div className="card-header"><i className={`${icon} me-2`} />{title}</div>
                    <div className="card-body p-0">
                      <DataTable rows={data} searchable={false} pageSize={10} rowKey={(r) => r.label}
                        emptyTitle={state.searched ? 'No data' : 'Search to load'} columns={[{ key: 'label', header: 'Name' }, { key: 'count', header: 'Count', className: 'text-end' }]} />
                    </div>
                  </div>
                </div>
              ))}
            </div>
          ) : (
            <div className="card nfa-card"><div className="card-body p-0">
              <DataTable loading={state.loading} rows={report === 'aging' ? aging : rows} searchable={false} pageSize={15} rowKey={(r) => r.documentNo}
                emptyTitle={state.searched ? 'No NFAs match your filters' : 'Set filters and search'} emptyIcon="fa-solid fa-magnifying-glass"
                columns={report === 'aging' ? agingCols : baseCols} />
            </div></div>
          )}
        </section>
      </div>
    </div>
  );
}
