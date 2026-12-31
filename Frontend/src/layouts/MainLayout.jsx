import { useCallback, useEffect, useRef, useState } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import Sidebar from '../components/layout/Sidebar';
import Topbar from '../components/layout/Topbar';
import Modal from '../components/common/Modal';
import NafaChat from '../components/nafa/NafaChat';
import { useAuth } from '../context/AuthContext';
import { useConfirm } from '../context/ConfirmContext';
import { useToast } from '../context/ToastContext';
import { useIdleTimeout } from '../hooks/useIdleTimeout';
import { dashboardService } from '../services/dashboardService';
import { peerReviewService } from '../services/peerReviewService';
import { notificationService } from '../services/notificationService';
import { CHANGED_EVENT, listenForChanges } from '../services/notificationStream';
import { appConfig } from '../config/appConfig';
import { ROUTES } from '../routes/routePaths';
import { noticeTitle, notificationTarget } from '../routes/documentLinks';

export default function MainLayout() {
  const { logout } = useAuth();
  const confirm = useConfirm();
  const toast = useToast();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  // Left menu: hides itself to a narrow strip, opens while the mouse is on it, and stays open when pinned (remembered per browser).
  const [pinned, setPinned] = useState(() => { try { return localStorage.getItem('nfa.menu') === 'pinned'; } catch { return false; } });
  const [peek, setPeek] = useState(false);
  const peekTimer = useRef(null);
  const [mobileOpen, setMobileOpen] = useState(false);
  const [badges, setBadges] = useState({});
  const [nafaOpen, setNafaOpen] = useState(false);
  const [notifications, setNotifications] = useState([]);
  const [unreadCount, setUnreadCount] = useState(0);

  useEffect(() => { setMobileOpen(false); }, [pathname]);
  const loadCounts = useCallback(() => {
    // Sidebar badges (NFA Approval count, peer reviews) stay as they were.
    dashboardService.pendingByType().then((p) => setBadges((b) => ({ ...b, pending: p.reduce((s, x) => s + x.count, 0) }))).catch(() => {});
    peerReviewService.mine(0, { kind: 0 }).then((r) => setBadges((b) => ({ ...b, reviews: r.length }))).catch(() => {});
    peerReviewService.mine(0, { kind: 1 }).then((r) => setBadges((b) => ({ ...b, smeReviews: r.length }))).catch(() => {});
    // Requirement 5 — bell unread count.
    notificationService.unreadCount().then(setUnreadCount).catch(() => {});
  }, []);
  useEffect(() => { loadCounts(); }, [pathname, loadCounts]);

  // Real time: the server signals a new activity, the bell and the badges are read at once and new entries are shown as a message.
  const lastSeen = useRef(null);
  useEffect(() => {
    let live = true; let timer = null;
    const refresh = () => {
      clearTimeout(timer);
      timer = setTimeout(async () => {   // several signals in a row are read once
        try {
          const list = await notificationService.feed(30, true);
          if (!live) return;
          setNotifications(list);
          const newest = list.reduce((m, n) => Math.max(m, Number(n.id) || 0), lastSeen.current ?? 0);
          const fresh = lastSeen.current === null ? [] : list.filter((n) => Number(n.id) > lastSeen.current);
          lastSeen.current = newest;
          fresh.slice(0, 3).forEach((n) => toast.info(`${n.documentNo} · ${n.performedBy}`, { title: noticeTitle(n), duration: 8000 }));
          if (fresh.length > 3) toast.info(`${fresh.length - 3} more in the bell list.`, { title: 'New notifications' });
        } catch { /* the next signal or page change tries again */ }
        if (!live) return;
        loadCounts();
        window.dispatchEvent(new CustomEvent(CHANGED_EVENT));
      }, 300);
    };
    refresh();
    const stop = listenForChanges(refresh);
    return () => { live = false; clearTimeout(timer); stop(); };
  }, [loadCounts, toast]);

  // Opening the bell only loads the unread list; a notification leaves it when it is clicked (or with "Mark all read").
  const onBellOpen = useCallback(() => {
    notificationService.feed(30, true).then(setNotifications).catch(() => {});
    notificationService.unreadCount().then(setUnreadCount).catch(() => {});
  }, []);
  const onNotificationClick = useCallback(async (n) => {
    setNotifications((list) => list.filter((x) => x.id !== n.id));
    setUnreadCount((c) => Math.max(0, c - 1));
    // Saved before the page changes, because the page change reads the unread count again.
    await notificationService.markRead([n.id]).catch(() => {});
    navigate(notificationTarget(n));
  }, [navigate]);
  const onMarkAllRead = useCallback(() => {
    notificationService.markAllRead().then(() => { setNotifications([]); setUnreadCount(0); }).catch(() => {});
  }, []);

  const doLogout = useCallback(async (reason) => { await logout(reason); navigate(ROUTES.LOGIN, { replace: true }); }, [logout, navigate]);
  const { remaining, warning, keepAlive } = useIdleTimeout({
    timeoutSeconds: appConfig.idleTimeoutSeconds, warningSeconds: appConfig.idleWarningSeconds,
    onTimeout: () => doLogout('Your session has expired. Please login again.'),
  });

  // A short delay, so that the menu does not flicker when the mouse only crosses it.
  const showMenu = (show, delay = show ? 100 : 250) => {
    clearTimeout(peekTimer.current);
    peekTimer.current = setTimeout(() => setPeek(show), delay);
  };
  useEffect(() => () => clearTimeout(peekTimer.current), []);
  const togglePin = () => {
    const next = !pinned;
    try { localStorage.setItem('nfa.menu', next ? 'pinned' : 'auto'); } catch { /* ignore */ }
    setPinned(next);
    clearTimeout(peekTimer.current);
    setPeek(true);   // the mouse is still on the menu; it hides when the mouse leaves
  };
  const rail = !pinned && !peek;
  const askLogout = async () => { if (await confirm({ title: 'Sign out', message: 'Do you want to sign out of NFA?', confirmText: 'Sign out', tone: 'primary' })) doLogout(); };
  const mmss = `${String(Math.floor(remaining / 60)).padStart(2, '0')}:${String(remaining % 60).padStart(2, '0')}`;

  return (
    <div className={`app ${pinned ? '' : 'unpinned'} ${rail ? 'rail' : ''} ${mobileOpen ? 'side-open' : ''}`}>
      <a href="#main" className="visually-hidden-focusable nfa-skip">Skip to content</a>
      <Sidebar rail={rail && !mobileOpen} pinned={pinned} onTogglePin={togglePin} onPeek={showMenu} onNavigate={() => setMobileOpen(false)} badges={badges} />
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
