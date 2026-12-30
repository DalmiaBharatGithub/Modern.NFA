import { useEffect, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { appConfig } from '../../config/appConfig';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { http } from '../../services/api/httpClient';
import { API } from '../../services/api/apiEndpoints';
import { pushService } from '../../services/pushService';
import { ROUTES } from '../../routes/routePaths';
import { noticeTitle } from '../../routes/documentLinks';
import { currentFinancialYear } from '../../utils/formatters';
import NafaButton from '../nafa/NafaButton';

function Dropdown({ button, children, onOpen, closeOnClickInside = true }) {
  const [open, setOpen] = useState(false);
  const ref = useRef(null);
  const { pathname, search } = useLocation();
  useEffect(() => { setOpen(false); }, [pathname, search]);   // the chosen page must not stay covered
  useEffect(() => {
    const h = (e) => { if (!ref.current?.contains(e.target)) setOpen(false); };
    document.addEventListener('mousedown', h); return () => document.removeEventListener('mousedown', h);
  }, []);
  const toggle = () => setOpen((o) => { const next = !o; if (next && onOpen) onOpen(); return next; });
  return (
    <div className="position-relative" ref={ref}>
      {button({ open, toggle })}
      {open && <div className="menu-pop" onClick={closeOnClickInside ? () => setOpen(false) : undefined}>{children}</div>}
    </div>
  );
}

/** Sticky top bar (reference: .top / .top-title / .day-chip / .icon-btn / .avatar / .user-txt). */
export default function Topbar({ onToggleMobile, notifications = [], unreadCount = 0, onBellOpen, onNotificationClick, onMarkAllRead, onLogout, nafaOpen = false, onToggleNafa }) {
  const { user, method } = useAuth();
  const toast = useToast();
  const [server, setServer] = useState(null);   // { version, environment } of the API
  useEffect(() => {
    if (appConfig.useMockApi) { setServer({ version: appConfig.appVersion, environment: appConfig.envLabel || 'Demo' }); return; }
    http.get(API.version).then(setServer).catch(() => setServer({}));
  }, []);
  const [pushOn, setPushOn] = useState(() => pushService.isEnabled());
  const [pushBusy, setPushBusy] = useState(false);
  const pushAvailable = pushService.available();

  // Silent re-registration after sign-in; never prompts.
  useEffect(() => { if (pushAvailable) pushService.refresh(); }, [pushAvailable, user?.userId]);

  const togglePush = async () => {
    setPushBusy(true);
    try {
      if (pushOn) { await pushService.disable(); setPushOn(false); toast.info('Push notifications are off for this browser.'); }
      else { await pushService.enable(); setPushOn(true); toast.success('Push notifications are on for this browser.'); }
    } catch (e) { toast.error(e); } finally { setPushBusy(false); }
  };
  const initials = (user?.userName || '?').split(' ').map((x) => x[0]).slice(0, 2).join('').toUpperCase();
  const both = (a, b, join) => [a, b].filter(Boolean).join(join);
  const profile = [
    ['fa-solid fa-briefcase', 'Job', user?.job],
    ['fa-solid fa-location-dot', 'Business / Operating unit', both(user?.businessName, user?.ouName, ' / ')],
    ['fa-solid fa-sitemap', 'Department', user?.deptName ? `${user.deptName}${user.prgName && user.prgName !== user.deptName ? ` (${user.prgName})` : ''}` : user?.prgName],
    ['fa-regular fa-id-badge', 'User type', user?.userTypeName],
  ].filter(([, , v]) => v);
  const today = new Date().toLocaleDateString('en-GB', { weekday: 'short', day: '2-digit', month: 'short', year: 'numeric' });

  return (
    <header className="top">
      <button type="button" className="icon-btn menu-btn" onClick={onToggleMobile} aria-label="Open menu"><i className="fa-solid fa-bars" /></button>
      <div className="top-title">
        <h1><Link to={ROUTES.DASHBOARD} className="text-reset text-decoration-none">{appConfig.appTitle}</Link></h1>
        <div className="top-versions">
          <span title="Environment of the API server">{server?.environment || appConfig.envLabel || 'Environment –'}{appConfig.useMockApi ? ' · DEMO DATA' : ''}</span>
          <span title="Frontend version (website)">Web v{appConfig.appVersion}</span>
          <span title="Backend version (API)">API {server?.version ? `v${server.version}` : '–'}</span>
        </div>
      </div>
      <div className="day-chip d-none d-md-flex"><i className="fa-regular fa-calendar" /><span className="day-txt">{today}</span><b>FY {currentFinancialYear()}</b></div>

      {onToggleNafa && <NafaButton open={nafaOpen} onClick={onToggleNafa} />}

      <Dropdown closeOnClickInside={false} onOpen={onBellOpen} button={({ toggle }) => (
        <button type="button" className="icon-btn position-relative" onClick={toggle} aria-label={`${unreadCount} new notifications`}>
          <i className="fa-regular fa-bell" />
          {unreadCount > 0 && <span className="bell-badge">{unreadCount}</span>}
        </button>
      )}>
        <div className="menu-head eyebrow d-flex align-items-center">
          <span>Recent activity</span>
          {notifications.length > 0 && <button type="button" className="btn btn-link btn-sm p-0 ms-auto" onClick={onMarkAllRead}>Mark all read</button>}
        </div>
        {notifications.length === 0 && <div className="menu-item text-body-secondary"><span><i className="fa-regular fa-bell-slash me-2" />No new notifications</span></div>}
        {notifications.slice(0, 12).map((n) => (
          <button type="button" key={n.id} className={`menu-item nfa-notif ${n.read ? '' : 'nfa-notif-unread'}`} onClick={() => onNotificationClick?.(n)}>
            <span className="nfa-notif-body">
              <span className="nfa-notif-title"><strong>{n.documentNo}</strong> · {noticeTitle(n)}</span>
              <span className="nfa-notif-desc">{n.description || n.proposalText}</span>
              <span className="nfa-notif-meta">{n.performedBy}{n.date ? ` · ${n.date}` : ''}</span>
            </span>
          </button>
        ))}
      </Dropdown>

      <Dropdown button={({ toggle }) => (
        <button type="button" className="user-chip" onClick={toggle} aria-label="Account menu">
          <span className="avatar">{initials}</span>
          <span className="user-txt"><b>{user?.userName}</b><small title={user?.job || user?.userTypeName}>{user?.job || user?.userTypeName}</small></span>
          <i className="fa-solid fa-chevron-down small text-body-secondary d-none d-md-inline" />
        </button>
      )}>
        <div className="menu-user">
          <b>{both(user?.userCode, (user?.userName || '').toUpperCase(), ' / ')}</b>
          <span>{user?.email}</span>
          <dl className="menu-profile">
            {profile.map(([icon, label, value]) => <div key={label}><dt title={label}><i className={icon} aria-hidden="true" /><span className="visually-hidden">{label}</span></dt><dd title={label}>{value}</dd></div>)}
          </dl>
          <span className="tag tag-accent mt-1"><i className={`fa-solid ${method === 'SSO' ? 'fa-shield-halved' : 'fa-network-wired'}`} />Signed in via {method === 'SSO' ? 'SSO' : 'LDAP'}</span>
        </div>
        {pushAvailable && (
          <button type="button" className="menu-item" onClick={togglePush} disabled={pushBusy}>
            <span><i className={`fa-regular ${pushOn ? 'fa-bell-slash' : 'fa-bell'} me-2`} />{pushOn ? 'Turn off push notifications' : 'Turn on push notifications'}</span>
          </button>
        )}
        <button type="button" className="menu-item text-danger" onClick={onLogout}><span><i className="fa-solid fa-right-from-bracket me-2" />Sign out</span></button>
      </Dropdown>
    </header>
  );
}
