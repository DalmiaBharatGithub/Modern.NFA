import { Fragment, useEffect, useMemo, useState } from 'react';
import EmptyState from './EmptyState';
import { LoadingBlock } from './Loader';

/** Codes can come as text: "9" is before "10". Empty values are last in ascending order. */
export function compareValues(a, b) {
  const none = (v) => v === null || v === undefined || v === '';
  if (none(a) || none(b)) return none(a) === none(b) ? 0 : none(a) ? 1 : -1;
  const x = Number(a); const y = Number(b);
  if (!Number.isNaN(x) && !Number.isNaN(y)) return x - y;
  return a > b ? 1 : a < b ? -1 : 0;
}

/**
 * Responsive data table: sortable columns, quick search, paging.
 * Below the md breakpoint rows render as stacked cards (no horizontal overflow).
 * pageSizes: [25, 50, …] adds the selection "Rows per page" and buttons for the first and last page (large lists).
 * resetKey: when it changes (new search, other filter) the table goes back to page 1.
 * defaultSort: { key, dir } – sorting until the user clicks a header (dir 1 = ascending).
 * toolbarStart: filters directly to the right of the quick search. rowClass(row): class of a row, for example the selected one.
 * renderDetail(row): content of a second row below the record over all columns, for example an error; null = no second row.
 * columns: [{ key, header, render?(row), sortable?, className?, sortValue?(row), hideOnMobile? }]
 */
export default function DataTable({
  columns, rows = [], loading, rowKey = (r, i) => r.id ?? i, searchable = true, pageSize = 10,
  emptyTitle = 'No records found', emptyMessage, emptyIcon, toolbar, dense = false, onRowClick, resetKey, defaultSort = null, pageSizes,
  toolbarStart, rowClass, renderDetail,
}) {
  const [q, setQ] = useState('');
  const [sort, setSort] = useState(defaultSort || { key: null, dir: 1 });
  const [page, setPage] = useState(1);
  const [size, setSize] = useState(pageSize);
  useEffect(() => { setSize(pageSize); }, [pageSize]);
  useEffect(() => { setPage(1); }, [resetKey]);

  const filtered = useMemo(() => {
    let r = rows;
    if (q.trim()) {
      const s = q.toLowerCase();
      r = r.filter((row) => columns.some((c) => String(c.sortValue ? c.sortValue(row) : row[c.key] ?? '').toLowerCase().includes(s)));
    }
    if (sort.key) {
      const col = columns.find((c) => c.key === sort.key);
      const get = (x) => (col?.sortValue ? col.sortValue(x) : x[sort.key]);
      r = [...r].sort((a, b) => { return compareValues(get(a), get(b)) * sort.dir; });
    }
    return r;
  }, [rows, q, sort, columns]);

  const pages = Math.max(1, Math.ceil(filtered.length / size));
  const current = Math.min(page, pages);
  const view = filtered.slice((current - 1) * size, current * size);
  const quickSearch = searchable && (
    <div className="input-group input-group-sm nfa-table-search">
      <span className="input-group-text bg-white"><i className="fa-solid fa-magnifying-glass" /></span>
      <input className="form-control" placeholder="Quick search…" value={q} onChange={(e) => { setQ(e.target.value); setPage(1); }} aria-label="Quick search" />
    </div>
  );
  const toggleSort = (c) => c.sortable !== false && setSort((s) => ({ key: c.key, dir: s.key === c.key ? -s.dir : 1 }));

  return (
    <div className="nfa-table-wrap">
      {(searchable || toolbar || toolbarStart) && (
        <div className="nfa-table-toolbar">
          {toolbarStart ? <div className="nfa-table-filters">{quickSearch}{toolbarStart}</div> : quickSearch}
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
                {view.map((row, i) => {
                  const detail = renderDetail?.(row);
                  return (
                    <Fragment key={rowKey(row, i)}>
                      <tr className={`${rowClass?.(row) || ''} ${detail ? 'nfa-has-detail' : ''}`.trim() || undefined} onClick={onRowClick ? () => onRowClick(row) : undefined}>
                        {columns.map((c) => (
                          <td key={c.key} data-label={typeof c.header === 'string' ? c.header : (c.label ?? '')} className={`${c.className || ''} ${c.hideOnMobile ? 'hide-mobile' : ''}`}>
                            {c.render ? c.render(row) : row[c.key] ?? '-'}
                          </td>
                        ))}
                      </tr>
                      {detail && <tr className="nfa-detail-row"><td colSpan={columns.length} data-label="">{detail}</td></tr>}
                    </Fragment>
                  );
                })}
              </tbody>
            </table>
          </div>
          <div className="nfa-table-footer">
            <span className="small text-body-secondary">Showing {(current - 1) * size + 1}–{Math.min(current * size, filtered.length)} of {filtered.length}</span>
            {pageSizes && (
              <label className="small text-body-secondary d-flex align-items-center gap-2 ms-3 me-auto">Rows per page
                <select className="form-select form-select-sm w-auto" value={size} onChange={(e) => { setSize(Number(e.target.value)); setPage(1); }}>{pageSizes.map((n) => <option key={n} value={n}>{n}</option>)}</select>
              </label>
            )}
            {pages > 1 && (
              <ul className="pagination pagination-sm mb-0">
                {pageSizes && <li className={`page-item ${current === 1 ? 'disabled' : ''}`}><button className="page-link" onClick={() => setPage(1)} aria-label="First page"><i className="fa-solid fa-angles-left" /></button></li>}
                <li className={`page-item ${current === 1 ? 'disabled' : ''}`}><button className="page-link" onClick={() => setPage(current - 1)} aria-label="Previous"><i className="fa-solid fa-chevron-left" /></button></li>
                {Array.from({ length: pages }).slice(Math.max(0, current - 3), current + 2).map((_, i) => {
                  const n = Math.max(1, current - 2) + i;
                  return n <= pages && <li key={n} className={`page-item ${n === current ? 'active' : ''}`}><button className="page-link" onClick={() => setPage(n)}>{n}</button></li>;
                })}
                <li className={`page-item ${current === pages ? 'disabled' : ''}`}><button className="page-link" onClick={() => setPage(current + 1)} aria-label="Next"><i className="fa-solid fa-chevron-right" /></button></li>
                {pageSizes && <li className={`page-item ${current === pages ? 'disabled' : ''}`}><button className="page-link" onClick={() => setPage(pages)} aria-label="Last page"><i className="fa-solid fa-angles-right" /></button></li>}
              </ul>
            )}
          </div>
        </>
      )}
    </div>
  );
}
