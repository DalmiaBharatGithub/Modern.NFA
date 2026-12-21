/** KPI tile – reference .tile: condensed uppercase label, large number, note and a thin meter. */
export default function StatCard({ icon, label, value, tone = 'primary', hint, onClick, meter }) {
  const Tag = onClick ? 'button' : 'div';
  return (
    <Tag type={onClick ? 'button' : undefined} className={`nfa-stat nfa-stat-${tone}`} onClick={onClick}>
      <span className="nfa-stat-label">{icon && <i className={icon} aria-hidden="true" />}{label}</span>
      <span className="nfa-stat-value">{value}</span>
      {hint && <span className="nfa-stat-hint">{hint}</span>}
      {meter !== undefined && <span className="nfa-stat-bar"><i style={{ width: `${Math.max(0, Math.min(100, meter))}%` }} /></span>}
    </Tag>
  );
}
