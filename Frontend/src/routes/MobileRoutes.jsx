import { lazy, Suspense } from 'react';
import { Navigate, Route, Routes } from 'react-router-dom';
import ProtectedRoute from './ProtectedRoute';
import PermissionGate from './PermissionGate';
import { ROUTES } from './routePaths';
import MobileLayout, { MobileHome } from '../layouts/MobileLayout';
import LoginPage from '../pages/auth/LoginPage';
import { LoadingBlock } from '../components/common/Loader';

const NfaApprovalPage = lazy(() => import('../pages/approval/NfaApprovalPage'));
const PeerReviewPage = lazy(() => import('../pages/review/PeerReviewPage'));

const gated = (formId, page) => <PermissionGate formId={formId}>{() => page}</PermissionGate>;

/** Pages of the Android app. vite.config.js uses this file in place of AppRoutes.jsx for `npm run build:app`; the pages are the same as on the website. */
export default function MobileRoutes() {
  return (
    <Suspense fallback={<div className="p-4"><LoadingBlock /></div>}>
      <Routes>
        <Route path={ROUTES.LOGIN} element={<LoginPage />} />
        <Route element={<ProtectedRoute />}>
          <Route element={<MobileLayout />}>
            <Route index element={<MobileHome />} />
            <Route path={ROUTES.APPROVAL} element={gated('nfaApproval', <NfaApprovalPage />)} />
            <Route path={ROUTES.PEER_REVIEW} element={gated('mpReview', <PeerReviewPage key="peer" kind={0} />)} />
            <Route path={ROUTES.SME_REVIEW} element={gated('smeReview', <PeerReviewPage key="sme" kind={1} />)} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Route>
        </Route>
      </Routes>
    </Suspense>
  );
}
