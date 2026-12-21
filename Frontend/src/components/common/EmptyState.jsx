export default function EmptyState({ icon = 'fa-regular fa-folder-open', title = 'Nothing here yet', message, action }) {
  return (
    <div className="nfa-empty">
      <div className="nfa-empty-icon"><i className={icon} /></div>
      <h6 className="mb-1">{title}</h6>
      {message && <p className="text-body-secondary small mb-3">{message}</p>}
      {action}
    </div>
  );
}
