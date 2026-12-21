/** Page head – reference .page-head: eyebrow (breadcrumb) + h2 + lede + actions. */
export default function PageHeader({ icon, title, subtitle, actions, breadcrumb = [] }) {
  return (
    <div className="nfa-page-header">
      <div className="min-w-0">
        {breadcrumb.length > 0 && (
          <nav aria-label="breadcrumb" className="eyebrow">
            {breadcrumb.map((b, i) => <span key={i} className="d-inline-flex align-items-center gap-2">{i > 0 && <i className="fa-solid fa-circle" aria-hidden="true" />}{b}</span>)}
          </nav>
        )}
        <h2 className="nfa-page-title">{icon && <i className={`${icon} pi`} aria-hidden="true" />}<span className="text-truncate">{title}</span></h2>
        {subtitle && <p className="lede mb-0">{subtitle}</p>}
      </div>
      {actions && <div className="head-actions">{actions}</div>}
    </div>
  );
}
