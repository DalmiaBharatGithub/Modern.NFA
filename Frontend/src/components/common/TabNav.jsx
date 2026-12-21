/** Accessible horizontal tabs that scroll on small screens. tabs: [{ key, label, icon, badge }] */
export default function TabNav({ tabs, active, onChange }) {
  return (
    <div className="nfa-tabs-wrap">
      <ul className="nav nfa-tabs" role="tablist">
        {tabs.map((t) => (
          <li className="nav-item" key={t.key} role="presentation">
            <button type="button" role="tab" aria-selected={active === t.key} className={`nav-link ${active === t.key ? 'active' : ''}`} onClick={() => onChange(t.key)}>
              {t.icon && <i className={`${t.icon} me-2`} />}{t.label}
              {t.badge ? <span className="badge rounded-pill text-bg-primary ms-2">{t.badge}</span> : null}
            </button>
          </li>
        ))}
      </ul>
    </div>
  );
}
