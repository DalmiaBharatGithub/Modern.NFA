import { useEffect, useState } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { authService } from '../../services/authService';
import { menuConfig } from '../../config/menuConfig';
import { appConfig } from '../../config/appConfig';
import { useAuth } from '../../context/AuthContext';

const BRAND = `${import.meta.env.BASE_URL}assets/images/brand/`;

/** Corporate side navigation — fixed structure from menuConfig, access-filtered, collapse/expand groups. */
export default function Sidebar({ onNavigate, onToggleRail, rail, badges = {} }) {
  const { user } = useAuth();
  const location = useLocation();
  const [allowed, setAllowed] = useState(null);
  useEffect(() => {
    let live = true;
    if (!user) { setAllowed(null); return undefined; }
    authService.forms().then((f) => live && setAllowed(new Set(f))).catch(() => live && setAllowed(new Set()));
    return () => { live = false; };
  }, [user]);

  const visible = (c) => !c.formId || (allowed && allowed.has(c.formId));
  const groups = menuConfig.map((g) => (g.children ? { ...g, children: g.children.filter(visible) } : g))
    .filter((g) => (g.children ? g.children.length > 0 : visible(g)));

  // Expand/collapse state; the group that holds the active route opens automatically.
  const [open, setOpen] = useState({});
  useEffect(() => {
    const auto = {};
    groups.forEach((g) => { if (g.children && g.children.some((c) => c.path && location.pathname.startsWith(c.path))) auto[g.key] = true; });
    setOpen((o) => ({ ...auto, ...o }));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [location.pathname, allowed]);
  const toggle = (k) => setOpen((o) => ({ ...o, [k]: !o[k] }));

  const link = (c) => (
    <NavLink key={c.key} to={c.path} className={({ isActive }) => `nav-btn ${isActive ? 'on' : ''}`} onClick={onNavigate} title={c.label}>
      <i className={`${c.icon} nav-ic`} aria-hidden="true" />
      <span className="nav-txt">{c.label}</span>
      {c.badge && badges[c.badge] > 0 && <span className={`nav-badge ${c.badge === 'pending' ? 'hot' : ''}`}>{badges[c.badge]}</span>}
    </NavLink>
  );

  return (
    <aside className="side" aria-label="Navigation">
      <div className="brand">
        <img className="logo" src={`${BRAND}dbl-logo-white.png`} alt={appConfig.orgName || 'Dalmia Bharat Limited'} width="300" height="154" />
        <img className="logo-mark" src={`${BRAND}dalmia-mark.png`} alt={appConfig.orgName || 'Dalmia Bharat Limited'} width="59" height="59" />
        <div className="brand-txt"><b>{appConfig.appTitle}</b><span>NFA Workflow Portal</span></div>
      </div>

      <nav className="side-nav" aria-label="Main">
        {groups.map((g) => (g.children ? (
          <div className={`nav-group nav-collapsible ${open[g.key] ? 'open' : ''}`} key={g.key}>
            <button type="button" className={`nav-btn nav-parent ${open[g.key] ? 'on' : ''}`} aria-expanded={!!open[g.key]} onClick={() => toggle(g.key)} title={g.label}>
              <i className={`${g.icon} nav-ic`} aria-hidden="true" />
              <span className="nav-txt">{g.label}</span>
              <i className={`fa-solid fa-chevron-${open[g.key] ? 'down' : 'right'} nav-caret ms-auto`} aria-hidden="true" />
            </button>
            {open[g.key] && (
              <div className="nav-sub" style={{ marginLeft: rail ? 0 : '0.65rem', borderLeft: rail ? 'none' : '2px solid var(--side-sep, rgba(255,255,255,.12))' }}>
                {g.children.map(link)}
              </div>
            )}
          </div>
        ) : <div className="nav-group" key={g.key}>{link(g)}</div>))}
      </nav>

      <div className="side-foot">
        <div className="side-card">
          <div className="eyebrow">Signed in</div>
          <div><b>{user?.userCode}/{(user?.userName || '').toUpperCase()}</b></div>
          <div className="side-meta"><i className="fa-solid fa-location-dot" />{user?.businessName}/{user?.ouName}</div>
          <div className="side-meta"><i className="fa-solid fa-sitemap" />{user?.deptName} ({user?.prgName})</div>
          <div className="side-meta"><i className="fa-regular fa-id-badge" />{user?.userTypeName}</div>
        </div>
        <button type="button" className="rail-btn d-none d-lg-flex" onClick={onToggleRail} aria-label={rail ? 'Expand menu' : 'Collapse menu'}>
          <i className="fa-solid fa-angles-left rail-ic" /><span className="rail-txt">Collapse menu</span>
        </button>
      </div>
    </aside>
  );
}
