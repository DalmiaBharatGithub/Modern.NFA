import { lazy, Suspense } from 'react';
import { Navigate, Route, Routes, useLocation, useParams } from 'react-router-dom';
import ProtectedRoute from './ProtectedRoute';
import PermissionGate from './PermissionGate';
import { ROUTES, LEGACY_REDIRECTS } from './routePaths';
import MainLayout from '../layouts/MainLayout';
import LoginPage from '../pages/auth/LoginPage';
import { LoadingBlock } from '../components/common/Loader';

// Code-split each feature page.
const DashboardPage = lazy(() => import('../pages/dashboard/DashboardPage'));
const ComposeNfaPage = lazy(() => import('../pages/nfa/ComposeNfaPage'));
const CommercialNfaPage = lazy(() => import('../pages/commercial/CommercialNfaPage'));
const NfaApprovalPage = lazy(() => import('../pages/approval/NfaApprovalPage'));
const PeerReviewPage = lazy(() => import('../pages/review/PeerReviewPage'));
const NfaLogsPage = lazy(() => import('../pages/logs/NfaLogsPage'));
const ReportsPage = lazy(() => import('../pages/reports/ReportsPage'));
const ActivityLogReportPage = lazy(() => import('../pages/reports/ActivityLogReportPage'));
import AccessDenied from '../pages/errors/AccessDenied';
const UserMaintenancePage = lazy(() => import('../pages/admin/UserMaintenancePage'));
const SyncUserPage = lazy(() => import('../pages/admin/SyncUserPage'));
const MissingEmployeesPage = lazy(() => import('../pages/admin/MissingEmployeesPage'));
const DiscrepancyReportPage = lazy(() => import('../pages/admin/DiscrepancyReportPage'));
const AuthorisationPage = lazy(() => import('../pages/admin/AuthorisationPage'));
const RulesPage = lazy(() => import('../pages/admin/RulesPage'));
const SchedulerPage = lazy(() => import('../pages/admin/SchedulerPage'));
const RoutingPage = lazy(() => import('../pages/admin/RoutingPage'));
const ReleasePlanAllocationPage = lazy(() => import('../pages/admin/ReleasePlanAllocationPage'));
const MasterMaintenancePage = lazy(() => import('../pages/admin/MasterMaintenancePage'));
const MasterTablePage = lazy(() => import('../pages/admin/MasterTablePage'));
const SeparationPage = lazy(() => import('../pages/admin/SeparationPage'));
const NotFound = lazy(() => import('../pages/errors/NotFound'));

const gated = (formId, render) => <PermissionGate formId={formId}>{(perms) => render(perms)}</PermissionGate>;
const commercial = (key) => gated(key, (perms) => <CommercialNfaPage key={key} screenKey={key} perms={perms} />);

function MasterTableRoute() {
  const { key } = useParams();
  return <PermissionGate key={key} formId={`master-${key}`}>{(p) => <MasterTablePage perms={p} />}</PermissionGate>;
}

/** Old *.aspx links (e-mails, bookmarks) are redirected to the new routes. */
function LegacyOrNotFound() {
  const { pathname, search } = useLocation();
  const page = pathname.split('/').pop().toLowerCase();
  const target = LEGACY_REDIRECTS[page];
  return target ? <Navigate to={target + search} replace /> : <NotFound />;
}

export default function AppRoutes() {
  return (
    <Suspense fallback={<div className="p-4"><LoadingBlock /></div>}>
      <Routes>
        <Route path={ROUTES.LOGIN} element={<LoginPage />} />
        <Route element={<ProtectedRoute />}>
          <Route element={<MainLayout />}>
            <Route index element={<Navigate to={ROUTES.DASHBOARD} replace />} />
            <Route path={ROUTES.DASHBOARD} element={<DashboardPage />} />
            <Route path={ROUTES.COMPOSE} element={gated('mfgCapex', (p) => <ComposeNfaPage key="capex" category="capex" perms={p} />)} />
            <Route path={ROUTES.COMPOSE_OPEX} element={gated('mfgOpex', (p) => <ComposeNfaPage key="opex" category="opex" perms={p} />)} />
            <Route path={ROUTES.COMPOSE_CUSTOM} element={gated('customDocument', (p) => <ComposeNfaPage key="custom" category="custom" perms={p} />)} />
            <Route path={ROUTES.PACKING_BAG} element={commercial('packingBag')} />
            <Route path={ROUTES.FUEL} element={commercial('fuelproc')} />
            <Route path={ROUTES.COMM_SERVICE} element={commercial('commercialService')} />
            <Route path={ROUTES.RAW_MATERIAL} element={commercial('CommercialRawMaterial')} />
            <Route path={ROUTES.APPROVAL} element={gated('nfaApproval', () => <NfaApprovalPage />)} />
            <Route path={ROUTES.PEER_REVIEW} element={gated('mpReview', () => <PeerReviewPage key="peer" kind={0} />)} />
            <Route path={ROUTES.SME_REVIEW} element={gated('smeReview', () => <PeerReviewPage key="sme" kind={1} />)} />
            <Route path={ROUTES.LOGS} element={gated('logs', () => <NfaLogsPage />)} />
            <Route path={ROUTES.REPORT_REGISTER} element={gated('reports', () => <ReportsPage report="register" />)} />
            <Route path={ROUTES.REPORT_ACTIVITY} element={gated('activityLog', () => <ActivityLogReportPage />)} />
            <Route path={ROUTES.USERS} element={gated('mentuser', (p) => <UserMaintenancePage perms={p} />)} />
            <Route path={ROUTES.SYNC_USER} element={gated('syncUser', (p) => <SyncUserPage perms={p} />)} />
            <Route path={ROUTES.MISSING_EMPLOYEES} element={gated('missingEmployees', (p) => <MissingEmployeesPage perms={p} />)} />
            <Route path={ROUTES.DISCREPANCY_REPORT} element={gated('discrepancyReport', () => <DiscrepancyReportPage key="all" />)} />
            <Route path={ROUTES.SYNC_ERRORS} element={gated('syncErrors', () => <DiscrepancyReportPage key="errors" errorsOnly />)} />
            <Route path={ROUTES.AUTHORISATION} element={gated('authorisation', () => <AuthorisationPage />)} />
            <Route path={ROUTES.RULES} element={gated('rules', () => <RulesPage />)} />
            <Route path={ROUTES.SCHEDULER} element={gated('scheduler', () => <SchedulerPage />)} />
            <Route path={ROUTES.ROUTING} element={gated('routing', (p) => <RoutingPage perms={p} />)} />
            <Route path={ROUTES.RELEASE_PLANS} element={gated('releaseAllocation', () => <ReleasePlanAllocationPage />)} />
            <Route path={ROUTES.MASTERS} element={gated('masters', (p) => <MasterMaintenancePage perms={p} />)} />
            <Route path={`${ROUTES.MASTER_TABLE}/:key`} element={<MasterTableRoute />} />
            <Route path={ROUTES.SEPARATION} element={gated('separation', () => <SeparationPage />)} />
            <Route path={ROUTES.ACCESS_DENIED} element={<AccessDenied />} />
            <Route path="*" element={<LegacyOrNotFound />} />
          </Route>
        </Route>
      </Routes>
    </Suspense>
  );
}
