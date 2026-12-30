import { useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import StatCard from '../../components/common/StatCard';
import StatusBadge from '../../components/common/StatusBadge';
import DataTable from '../../components/common/DataTable';
import { LoadingBlock } from '../../components/common/Loader';
import StatusSummaryChart from '../../components/dashboard/StatusSummaryChart';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { dashboardService } from '../../services/dashboardService';
import { ROUTES } from '../../routes/routePaths';
import { approvalLink, documentLink, reviewLink } from '../../routes/documentLinks';
import { effectiveStatus } from '../../utils/constants';
import { currentFinancialYear, formatDate, formatLacs } from '../../utils/formatters';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';

function TrendChart({ data }) {
  const max = Math.max(1, ...data.flatMap((d) => [d.submitted, d.approved]));
  const H = 220;
  return (
    <div className="nfa-chart" role="img" aria-label="Submitted versus approved NFAs per month">
      <div className="nfa-chart-bars" style={{ height: H }}>
        {data.map((d) => (
          <div key={d.month} className="nfa-chart-group">
            <div className="nfa-chart-pair">
              <div className="nfa-bar bar-a" style={{ height: `${(d.submitted / max) * 100}%` }} title={`${d.month}: ${d.submitted} submitted`}><span>{d.submitted}</span></div>
              <div className="nfa-bar bar-b" style={{ height: `${(d.approved / max) * 100}%` }} title={`${d.month}: ${d.approved} approved`}><span>{d.approved}</span></div>
            </div>
            <div className="nfa-chart-label">{d.month}</div>
          </div>
        ))}
      </div>
      <div className="d-flex gap-3 small mt-2 justify-content-center">
        <span><span className="nfa-legend bar-a" />Submitted</span><span><span className="nfa-legend bar-b" />Approved</span>
      </div>
    </div>
  );
}

export default function DashboardPage() {
  useDocumentTitle('Dashboard');
  const { user } = useAuth();
  const toast = useToast();
  const navigate = useNavigate();
  const [state, setState] = useState({ loading: true });

  useEffect(() => {
    Promise.all([dashboardService.summary(), dashboardService.pendingByType(), dashboardService.recent(), dashboardService.monthlyTrend(),
      // Defensive: tolerate an older dashboardService that doesn't yet expose pendingTasks (Requirement 3).
      typeof dashboardService.pendingTasks === 'function' ? dashboardService.pendingTasks() : Promise.resolve([])])
      .then(([summary, pending, recent, trend, tasks]) => setState({ loading: false, summary, pending, recent, trend, tasks }))
      .catch((e) => { toast.error(e); setState({ loading: false, error: true }); });
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Requirement 3 — a pending task row opens the right screen with the document loaded and its action ready.
  const openTask = (t) => {
    if (t.kind === 'PEER' || t.kind === 'SME') navigate(reviewLink(t.documentNo, { sme: t.kind === 'SME', questionId: t.refId }));
    else if (t.kind === 'RETURN_CREATOR') navigate(documentLink(t.documentNo, t.screen, 'edit'));
    else navigate(approvalLink(t.documentNo));
  };
  const actionTone = (k) => (k === 'RETURN_CREATOR' ? 'warning' : k === 'PEER' || k === 'SME' ? 'primary' : 'info');

  const hour = new Date().getHours();
  const greet = hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening';
  const s = state.summary || {};
  const maxPending = Math.max(1, ...(state.pending || []).map((p) => p.count));

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-gauge-high" title={`${greet}, ${(user?.userName || '').split(' ')[0]}`}
        subtitle={`Here is what needs your attention · FY ${currentFinancialYear()}`}
        actions={<>
          <Link to={ROUTES.APPROVAL} className="btn btn-outline-primary"><i className="fa-solid fa-inbox me-1" />Approval inbox</Link>
          <Link to={ROUTES.COMPOSE} className="btn btn-primary"><i className="fa-solid fa-plus me-1" />New NFA</Link>
        </>} />

      {state.loading ? <LoadingBlock rows={6} /> : (
        <>
          <div className="row g-3 mb-3">
            <div className="col-6 col-md-4 col-xxl-2"><StatCard icon="fa-solid fa-inbox" label="Pending with me" value={s.pendingWithMe} tone="warning" onClick={() => navigate(ROUTES.APPROVAL)} /></div>
            <div className="col-6 col-md-4 col-xxl-2"><StatCard icon="fa-regular fa-pen-to-square" label="My drafts" value={s.myDrafts} tone="secondary" onClick={() => navigate(ROUTES.COMPOSE)} /></div>
            <div className="col-6 col-md-4 col-xxl-2"><StatCard icon="fa-solid fa-hourglass-half" label="Under approval" value={s.underApproval} tone="info" /></div>
            <div className="col-6 col-md-4 col-xxl-2"><StatCard icon="fa-solid fa-square-check" label="Approved" value={s.approvedThisFy} tone="success" hint={`₹ ${formatLacs(s.approvedValueLacs)} Lacs`} /></div>
            <div className="col-6 col-md-4 col-xxl-2"><StatCard icon="fa-solid fa-handshake-angle" label="Open peer reviews" value={s.openPeerReviews} tone="primary" onClick={() => navigate(ROUTES.PEER_REVIEW)} /></div>
            <div className="col-6 col-md-4 col-xxl-2"><StatCard icon="fa-solid fa-stopwatch" label="Avg. approval time" value={`${s.avgApprovalDays} d`} tone="orange" /></div>
          </div>

          <div className="row g-3 mb-3">
            <div className="col-12 col-xl-8">
          <div className="card nfa-card h-100">
            <div className="card-header d-flex align-items-center">
              <i className="fa-solid fa-list-check me-2" />Pending action tasks
              <span className="badge bg-warning text-dark ms-2">{(state.tasks || []).length}</span>
              <span className="ms-auto small text-body-secondary d-none d-md-inline">Click a row to open the document and take action</span>
            </div>
            <div className="card-body p-0">
              <DataTable rows={state.tasks || []} searchable={false} pageSize={8} rowKey={(r) => `${r.kind}-${r.documentNo}-${r.refId}`}
                onRowClick={openTask}
                emptyTitle="You're all caught up" emptyIcon="fa-solid fa-mug-hot"
                columns={[
                  { key: 'documentNo', header: 'Document No.', render: (r) => <span className="fw-semibold text-primary text-nowrap">{r.documentNo}</span> },
                  { key: 'proposalText', header: 'Proposal Text', render: (r) => <span className="text-truncate-2">{r.proposalText}</span> },
                  { key: 'currentStatus', header: 'Current Status', hideOnMobile: true, render: (r) => <span className="text-nowrap">{r.currentStatus}</span> },
                  { key: 'requiredAction', header: 'Required Action', render: (r) => <span className={`badge bg-${actionTone(r.kind)}-subtle text-${actionTone(r.kind)}-emphasis text-nowrap`}>{r.requiredAction}</span> },
                  { key: 'receivedDate', header: 'Received Date', hideOnMobile: true, render: (r) => formatDate(r.receivedDate) },
                  { key: 'pendingDays', header: 'Pending Days', className: 'text-end', render: (r) => <span className={`fw-semibold ${r.pendingDays > 7 ? 'text-danger' : ''}`}>{r.pendingDays}</span> },
                ]} />
            </div>
          </div>
            </div>
            <div className="col-12 col-xl-4">
              <div className="card nfa-card h-100">
                <div className="card-header"><i className="fa-solid fa-chart-pie me-2" />Status summary</div>
                <div className="card-body"><StatusSummaryChart /></div>
              </div>
            </div>
          </div>

          <div className="row g-3 mb-3">
            <div className="col-12 col-xl-8">
              <div className="card nfa-card h-100">
                <div className="card-header"><i className="fa-solid fa-chart-column me-2" />NFA activity – last 6 months</div>
                <div className="card-body"><TrendChart data={state.trend || []} /></div>
              </div>
            </div>
            <div className="col-12 col-xl-4">
              <div className="card nfa-card h-100">
                <div className="card-header"><i className="fa-regular fa-bell me-2" />Pending by NFA type</div>
                <div className="card-body">
                  {(state.pending || []).map((p) => (
                    <div key={p.type} className="mb-3">
                      <div className="d-flex justify-content-between small mb-1"><span>{p.type}</span><strong>{p.count}</strong></div>
                      <div className="progress" style={{ height: 8 }}><div className="progress-bar" style={{ width: `${(p.count / maxPending) * 100}%` }} /></div>
                    </div>
                  ))}
                  <div className="d-grid mt-4">
                    <Link className="btn btn-light" to={ROUTES.APPROVAL}>Review pending NFAs <i className="fa-solid fa-arrow-right ms-1" /></Link>
                  </div>
                </div>
              </div>
            </div>
          </div>

          <div className="row g-3">
            <div className="col-12 col-xl-8">
              <div className="card nfa-card">
                <div className="card-header"><i className="fa-regular fa-clock me-2" />Recent documents</div>
                <div className="card-body p-0">
                  <DataTable rows={state.recent || []} searchable={false} pageSize={6} rowKey={(r) => r.documentNo}
                    columns={[
                      { key: 'documentNo', header: 'NFA ID', render: (r) => <span className="fw-semibold text-primary text-nowrap">{r.documentNo}</span> },
                      { key: 'title', header: 'Proposal', render: (r) => <span className="text-truncate-2">{r.title}</span> },
                      { key: 'cost', header: 'Cost (₹ L)', className: 'text-end', render: (r) => formatLacs(r.cost) },
                      { key: 'createdOn', header: 'Date', render: (r) => formatDate(r.createdOn), hideOnMobile: true },
                      { key: 'status', header: 'Status', render: (r) => <StatusBadge status={effectiveStatus(r.status, r.returnStatus)} /> },
                    ]} />
                </div>
              </div>
            </div>
            <div className="col-12 col-xl-4">
              <div className="card nfa-card">
                <div className="card-header"><i className="fa-solid fa-bolt me-2" />Quick actions</div>
                <div className="card-body d-grid gap-2">
                  {[
                    [ROUTES.COMPOSE, 'fa-regular fa-file-lines', 'CAPEX NFA'],
                    [ROUTES.COMPOSE_OPEX, 'fa-solid fa-file-invoice', 'OPEX NFA'],
                    [ROUTES.PACKING_BAG, 'fa-solid fa-bag-shopping', 'Packing Bag NFA'],
                    [ROUTES.FUEL, 'fa-solid fa-gas-pump', 'Fuel Procurement NFA'],
                    [ROUTES.COMM_SERVICE, 'fa-solid fa-screwdriver-wrench', 'Commercial Service NFA'],
                    [ROUTES.RAW_MATERIAL, 'fa-solid fa-cubes', 'Raw Material NFA'],
                    [ROUTES.LOGS, 'fa-solid fa-clock-rotate-left', 'Search NFA logs'],
                  ].map(([to, icon, label]) => (
                    <Link key={to} to={to} className="nfa-quick"><i className={icon} /><span>{label}</span><i className="fa-solid fa-chevron-right ms-auto small" /></Link>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
