import { useCallback, useEffect, useRef, useState } from 'react';
import { Navigate, NavLink, Outlet, useLocation, useNavigate, useOutletContext } from 'react-router-dom';
import Modal from '../components/common/Modal';
import EmptyState from '../components/common/EmptyState';
import { LoadingBlock } from '../components/common/Loader';
import { useAuth } from '../context/AuthContext';
import { useConfirm } from '../context/ConfirmContext';
import { useToast } from '../context/ToastContext';
import { useIdleTimeout } from '../hooks/useIdleTimeout';
import { authService } from '../services/authService';
import { approvalService } from '../services/approvalService';
import { peerReviewService } from '../services/peerReviewService';
import { CHANGED_EVENT, listenForChanges } from '../services/notificationStream';
import { appConfig } from '../config/appConfig';
import { ROUTES } from '../routes/routePaths';

const TABS = [
  { path: ROUTES.APPROVAL, formId: 'nfaApproval', label: 'NFA Approval', icon: 'fa-solid fa-square-check', count: () => approvalService.search({ bucket: 'PENDING' }) },
  { path: ROUTES.PEER_REVIEW, formId: 'mpReview', label: 'Peer Review', icon: 'fa-solid fa-handshake-angle', count: () => peerReviewService.mine(0, { kind: 0 }) },
  { path: ROUTES.SME_REVIEW, formId: 'smeReview', label: 'SME Review', icon: 'fa-solid fa-user-secret', count: () => peerReviewService.mine(0, { kind: 1 }) },
];

/** First page the user may open. */
export function MobileHome() {
  const { tabs } = useOutletContext();
  if (!tabs) return <LoadingBlock rows={4} />;
  if (tabs.length === 0) return <EmptyState icon="fa-solid fa-lock" title="No access" message="You have no permission for NFA Approval, Peer Review or SME Review. Please contact the administrator." />;
  return <Navigate to={tabs[0].path} replace />;
}

/** Frame of the Android app: title bar, page, tabs at the bottom. Only pages the user has permission for get a tab. */
export default function MobileLayout() {
  const { user, method, logout } = useAuth();
  const confirm = useConfirm();
  const toast = useToast();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const [tabs, setTabs] = useState(null);
  const [counts, setCounts] = useState({});

  useEffect(() => {
    let live = true;
    authService.forms().then((f) => live && setTabs(TABS.filter((t) => f.includes(t.formId)))).catch(() => live && setTabs(TABS));   // every page checks the permission again
    return () => { live = false; };
  }, [user?.userId]);
  useEffect(() => {
    let live = true;
    tabs?.forEach((t) => t.count().then((rows) => live && setCounts((c) => ({ ...c, [t.path]: rows.length }))).catch(() => {}));
    return () => { live = false; };
  }, [tabs, pathname]);

  // Real time: new work is counted on its tab at once, with a message.
  const known = useRef({});
  useEffect(() => { known.current = counts; }, [counts]);
  useEffect(() => {
    if (!tabs?.length) return undefined;
    let live = true; let timer = null;
    const stop = listenForChanges(() => {
      clearTimeout(timer);
      timer = setTimeout(async () => {
        await Promise.all(tabs.map(async (t) => {
          try {
            const n = (await t.count()).length;
            if (!live) return;
            const before = known.current[t.path];
            if (before !== undefined && n > before) toast.info(`${n - before} new document(s) for you.`, { title: t.label, duration: 8000 });
            setCounts((c) => ({ ...c, [t.path]: n }));
          } catch { /* the next signal tries again */ }
        }));
        if (live) window.dispatchEvent(new CustomEvent(CHANGED_EVENT));
      }, 300);
    });
    return () => { live = false; clearTimeout(timer); stop(); };
  }, [tabs, toast]);

  const doLogout = useCallback(async (reason) => { await logout(reason); navigate(ROUTES.LOGIN, { replace: true }); }, [logout, navigate]);
  const { remaining, warning, keepAlive } = useIdleTimeout({
    timeoutSeconds: appConfig.idleTimeoutSeconds, warningSeconds: appConfig.idleWarningSeconds,
    onTimeout: () => doLogout('Your session has expired. Please login again.'),
  });
  const askLogout = async () => { if (await confirm({ title: 'Sign out', message: 'Do you want to sign out of NFA?', confirmText: 'Sign out', tone: 'primary' })) doLogout(); };

  return (
    <div className="m-app">
      <header className="m-top">
        <img src={`${import.meta.env.BASE_URL}assets/images/brand/dalmia-mark.png`} alt="" width="30" height="30" />
        <div className="m-title"><b>{appConfig.appTitle}</b><small>{user?.userName}{method === 'SSO' ? ' · SSO' : ''}</small></div>
        {appConfig.envLabel && <span className="tag tag-amber">{appConfig.envLabel}</span>}
        <button type="button" className="m-out" onClick={askLogout} aria-label="Sign out"><i className="fa-solid fa-right-from-bracket" /></button>
      </header>
      <main className="m-view" id="main"><Outlet context={{ tabs }} /></main>
      {tabs?.length > 0 && (
        <nav className="m-tabs" aria-label="Pages">
          {tabs.map((t) => (
            <NavLink key={t.path} to={t.path} replace className={({ isActive }) => `m-tab ${isActive ? 'on' : ''}`}>
              <span className="m-ic"><i className={t.icon} aria-hidden="true" />{counts[t.path] > 0 && <span className="m-count">{counts[t.path] > 99 ? '99+' : counts[t.path]}</span>}</span>
              <span>{t.label}</span>
            </NavLink>
          ))}
        </nav>
      )}
      <Modal show={warning} onClose={keepAlive} size="sm" icon="fa-solid fa-hourglass-end text-warning" title="Session about to expire"
        footer={<><button className="btn btn-light" onClick={() => doLogout()}>Sign out</button><button className="btn btn-primary" onClick={keepAlive}>Stay signed in</button></>}>
        <p className="mb-0">You have been inactive. You will be signed out in <strong>{remaining}</strong> seconds.</p>
      </Modal>
    </div>
  );
}
