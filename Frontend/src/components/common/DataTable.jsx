import { useMemo, useState } from 'react';
import EmptyState from './EmptyState';
import { LoadingBlock } from './Loader';

/**
 * Responsive data table: sortable columns, quick search, paging.
 * Below the md breakpoint rows render as stacked cards (no horizontal overflow).
 * columns: [{ key, header, render?(row), sortable?, className?, sortValue?(row), hideOnMobile? }]
 */
export default function DataTable({
  columns, rows = [], loading, rowKey = (r, i) => r.id ?? i, searchable = true, pageSize = 10,
  emptyTitle = 'No records found', emptyMessage, emptyIcon, toolbar, dense = false, onRowClick,
}) {
  const [q, setQ] = useState('');
  const [sort, setSort] = useState({ key: null, dir: 1 });
  const [page, setPage] = useState(1);

  const filtered = useMemo(() => {
    let r = rows;
    if (q.trim()) {
      const s = q.toLowerCase();
      r = r.filter((row) => columns.some((c) => String(c.sortValue ? c.sortValue(row) : row[c.key] ?? '').toLowerCase().includes(s)));
    }
    if (sort.key) {
      const col = columns.find((c) => c.key === sort.key);
      const get = (x) => (col?.sortValue ? col.sortValue(x) : x[sort.key]);
      r = [...r].sort((a, b) => { const A = get(a); const B = get(b); return (A > B ? 1 : A < B ? -1 : 0) * sort.dir; });
    }
    return r;
  }, [rows, q, sort, columns]);

  const pages = Math.max(1, Math.ceil(filtered.length / pageSize));
  const current = Math.min(page, pages);
  const view = filtered.slice((current - 1) * pageSize, current * pageSize);
  const toggleSort = (c) => c.sortable !== false && setSort((s) => ({ key: c.key, dir: s.key === c.key ? -s.dir : 1 }));

  return (
    <div className="nfa-table-wrap">
      {(searchable || toolbar) && (
        <div className="nfa-table-toolbar">
          {searchable && (
            <div className="input-group input-group-sm nfa-table-search">
              <span className="input-group-text bg-white"><i className="fa-solid fa-magnifying-glass" /></span>
              <input className="form-control" placeholder="Quick search…" value={q} onChange={(e) => { setQ(e.target.value); setPage(1); }} aria-label="Quick search" />
            </div>
          )}
          <div className="d-flex gap-2 align-items-center flex-wrap">{toolbar}</div>
        </div>
      )}
      {loading ? <LoadingBlock /> : filtered.length === 0 ? (
        <EmptyState title={emptyTitle} message={emptyMessage} icon={emptyIcon} />
      ) : (
        <>
          <div className="table-responsive">
            <table className={`table nfa-table align-middle mb-0 ${dense ? 'table-sm' : ''} ${onRowClick ? 'table-hover' : ''}`}>
              <thead>
                <tr>
                  {columns.map((c) => (
                    <th key={c.key} scope="col" style={c.style} className={`${c.className || ''} ${c.sortable !== false ? 'sortable' : ''}`} onClick={() => toggleSort(c)}
                      aria-sort={sort.key === c.key ? (sort.dir > 0 ? 'ascending' : 'descending') : undefined}>
                      {c.header}
                      {c.sortable !== false && <i className={`fa-solid ms-1 small ${sort.key === c.key ? (sort.dir > 0 ? 'fa-sort-up' : 'fa-sort-down') : 'fa-sort opacity-25'}`} />}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {view.map((row, i) => (
                  <tr key={rowKey(row, i)} onClick={onRowClick ? () => onRowClick(row) : undefined}>
                    {columns.map((c) => (
                      <td key={c.key} data-label={typeof c.header === 'string' ? c.header : (c.label ?? '')} className={`${c.className || ''} ${c.hideOnMobile ? 'hide-mobile' : ''}`}>
                        {c.render ? c.render(row) : row[c.key] ?? '-'}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="nfa-table-footer">
            <span className="small text-body-secondary">Showing {(current - 1) * pageSize + 1}–{Math.min(current * pageSize, filtered.length)} of {filtered.length}</span>
            {pages > 1 && (
              <ul className="pagination pagination-sm mb-0">
                <li className={`page-item ${current === 1 ? 'disabled' : ''}`}><button className="page-link" onClick={() => setPage(current - 1)} aria-label="Previous"><i className="fa-solid fa-chevron-left" /></button></li>
                {Array.from({ length: pages }).slice(Math.max(0, current - 3), current + 2).map((_, i) => {
                  const n = Math.max(1, current - 2) + i;
                  return n <= pages && <li key={n} className={`page-item ${n === current ? 'active' : ''}`}><button className="page-link" onClick={() => setPage(n)}>{n}</button></li>;
                })}
                <li className={`page-item ${current === pages ? 'disabled' : ''}`}><button className="page-link" onClick={() => setPage(current + 1)} aria-label="Next"><i className="fa-solid fa-chevron-right" /></button></li>
              </ul>
            )}
          </div>
        </>
      )}
    </div>
  );
}
