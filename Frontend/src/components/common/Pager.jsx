/** Page navigation below a list. Hidden when everything fits on one page. */
export default function Pager({ page, pageSize, total, onChange, label = 'documents' }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const current = Math.min(page, pages);
  if (total === 0) return null;
  const from = Math.max(1, Math.min(current - 2, pages - 4));
  const numbers = Array.from({ length: Math.min(5, pages) }, (_, i) => from + i);
  return (
    <div className="nfa-table-footer">
      <span className="small text-body-secondary">Showing {(current - 1) * pageSize + 1}–{Math.min(current * pageSize, total)} of {total} {label}</span>
      {pages > 1 && (
        <ul className="pagination pagination-sm mb-0" aria-label="Pages">
          <li className={`page-item ${current === 1 ? 'disabled' : ''}`}><button type="button" className="page-link" disabled={current === 1} onClick={() => onChange(current - 1)} aria-label="Previous page"><i className="fa-solid fa-chevron-left" /></button></li>
          {numbers.map((n) => <li key={n} className={`page-item ${n === current ? 'active' : ''}`}><button type="button" className="page-link" aria-current={n === current ? 'page' : undefined} onClick={() => onChange(n)}>{n}</button></li>)}
          <li className={`page-item ${current === pages ? 'disabled' : ''}`}><button type="button" className="page-link" disabled={current === pages} onClick={() => onChange(current + 1)} aria-label="Next page"><i className="fa-solid fa-chevron-right" /></button></li>
        </ul>
      )}
    </div>
  );
}
