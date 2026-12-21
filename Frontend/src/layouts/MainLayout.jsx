import { useCallback, useEffect, useState } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import Sidebar from '../components/layout/Sidebar';
import Topbar from '../components/layout/Topbar';
import Modal from '../components/common/Modal';
import NafaChat from '../components/nafa/NafaChat';
import { useAuth } from '../context/AuthContext';
import { useConfirm } from '../context/ConfirmContext';
import { useIdleTimeout } from '../hooks/useIdleTimeout';
import { dashboardService } from '../services/dashboardService';
import { peerReviewService } from '../services/peerReviewService';
import { notificationService } from '../services/notificationService';
import { appConfig } from '../config/appConfig';
import { ROUTES } from '../routes/routePaths';

export default function MainLayout() {
  const { logout } = useAuth();
  const confirm = useConfirm();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('nfa.sidebar') === 'collapsed');
  const [mobileOpen, setMobileOpen] = useState(false);
  const [badges, setBadges] = useState({});
  const [nafaOpen, setNafaOpen] = useState(false);
  const [notifications, setNotifications] = useState([]);
  const [unreadCount, setUnreadCount] = useState(0);

  useEffect(() => { setMobileOpen(false); }, [pathname]);
  useEffect(() => {
    // Sidebar badges (NFA Approval count, peer reviews) stay as they were.
    dashboardService.pendingByType().then((p) => setBadges((b) => ({ ...b, pending: p.reduce((s, x) => s + x.count, 0) }))).catch(() => {});
    peerReviewService.mine(0).then((r) => setBadges((b) => ({ ...b, reviews: r.length }))).catch(() => {});
    // Requirement 5 — bell unread count.
    notificationService.unreadCount().then(setUnreadCount).catch(() => {});
  }, [pathname]);

  // Load the unread feed when the bell is opened, then clear the badge (viewing = read).
  const onBellOpen = useCallback(() => {
    notificationService.feed(20, true).then((list) => {
      setNotifications(list);
      if (list.length) { notificationService.markAllRead().then(() => setUnreadCount(0)).catch(() => {}); }
    }).catch(() => {});
  }, []);
  const onNotificationClick = useCallback((n) => {
    notificationService.markRead([n.id]).catch(() => {});
    navigate(`${ROUTES.COMPOSE}?doc=${encodeURIComponent(n.documentNo)}&mode=view`);
  }, [navigate]);
  const onMarkAllRead = useCallback(() => {
    notificationService.markAllRead().then(() => { setNotifications([]); setUnreadCount(0); }).catch(() => {});
  }, []);

  const doLogout = useCallback(async (reason) => { await logout(reason); navigate(ROUTES.LOGIN, { replace: true }); }, [logout, navigate]);
  const { remaining, warning, keepAlive } = useIdleTimeout({
    timeoutSeconds: appConfig.idleTimeoutSeconds, warningSeconds: appConfig.idleWarningSeconds,
    onTimeout: () => doLogout('Your session has expired. Please login again.'),
  });

  const toggleCollapse = () => setCollapsed((c) => { try { localStorage.setItem('nfa.sidebar', c ? 'expanded' : 'collapsed'); } catch { /* ignore */ } return !c; });
  const askLogout = async () => { if (await confirm({ title: 'Sign out', message: 'Do you want to sign out of NFA?', confirmText: 'Sign out', tone: 'primary' })) doLogout(); };
  const mmss = `${String(Math.floor(remaining / 60)).padStart(2, '0')}:${String(remaining % 60).padStart(2, '0')}`;

  return (
    <div className={`app ${collapsed ? 'rail' : ''} ${mobileOpen ? 'side-open' : ''}`}>
      <a href="#main" className="visually-hidden-focusable nfa-skip">Skip to content</a>
      <Sidebar rail={collapsed} onToggleRail={toggleCollapse} onNavigate={() => setMobileOpen(false)} badges={badges} />
      <div className="scrim" onClick={() => setMobileOpen(false)} />
      <div className="main">
        <Topbar onToggleMobile={() => setMobileOpen(true)} notifications={notifications} unreadCount={unreadCount}
          onBellOpen={onBellOpen} onNotificationClick={onNotificationClick} onMarkAllRead={onMarkAllRead}
          onLogout={askLogout} nafaOpen={nafaOpen} onToggleNafa={() => setNafaOpen((o) => !o)} />
        <main id="main" className="view" tabIndex={-1}><Outlet /></main>
        <footer className="app-foot">
          <span>{appConfig.orgName} · {appConfig.appTitle}</span>
          <span className={remaining <= appConfig.idleWarningSeconds ? 'text-danger fw-semibold' : ''}><i className="fa-regular fa-clock me-1" />Session {mmss}</span>
        </footer>
      </div>

      <NafaChat open={nafaOpen} onClose={() => setNafaOpen(false)} />

      <Modal show={warning} onClose={keepAlive} size="sm" icon="fa-solid fa-hourglass-end text-warning" title="Session about to expire"
        footer={<><button className="btn btn-light" onClick={() => doLogout()}>Sign out</button><button className="btn btn-primary" onClick={keepAlive} autoFocus>Stay signed in</button></>}>
        <p className="mb-0">You have been inactive. You will be signed out in <strong>{remaining}</strong> seconds.</p>
      </Modal>
    </div>
  );
}
