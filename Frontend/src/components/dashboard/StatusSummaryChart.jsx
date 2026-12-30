import { useEffect, useMemo, useState } from 'react';
import { LoadingBlock } from '../common/Loader';
import { logService } from '../../services/logService';
import { DOC_STATUS, effectiveStatus } from '../../utils/constants';
import { formatLacs } from '../../utils/formatters';

// The four Status Summary buckets, with a fixed colour each.
const BUCKETS = [
  { status: DOC_STATUS.UNDER_APPROVAL, label: 'Under Approval', color: '#f59e0b' },
  { status: DOC_STATUS.APPROVED, label: 'Approved', color: '#16a34a' },
  { status: DOC_STATUS.RETURNED, label: 'Returned', color: '#ea580c' },
  { status: DOC_STATUS.REJECTED, label: 'Rejected', color: '#dc2626' },
];

const polar = (cx, cy, r, deg) => { const a = ((deg - 90) * Math.PI) / 180; return [cx + r * Math.cos(a), cy + r * Math.sin(a)]; };
const arc = (cx, cy, r, start, end) => {
  const [sx, sy] = polar(cx, cy, r, end);
  const [ex, ey] = polar(cx, cy, r, start);
  return `M ${cx} ${cy} L ${sx} ${sy} A ${r} ${r} 0 ${end - start > 180 ? 1 : 0} 0 ${ex} ${ey} Z`;
};

/**
 * Status Summary visualisation for the dashboard (replaces the Status Summary report). Shows the four status
 * buckets as a Pie, Bar or Column chart, by document count or document value (toggle).
 */
export default function StatusSummaryChart({ financialYear }) {
  const [rows, setRows] = useState(null);
  const [chart, setChart] = useState('pie');   // pie | bar | column
  const [byValue, setByValue] = useState(false); // false = count, true = value

  useEffect(() => {
    let alive = true;
    logService.search({ financialYears: financialYear ? [financialYear] : [] }, 'DASHBOARD')
      .then((r) => { if (alive) setRows(r); })
      .catch(() => { if (alive) setRows([]); });
    return () => { alive = false; };
  }, [financialYear]);

  const data = useMemo(() => BUCKETS.map((b) => {
    const items = (rows || []).filter((r) => effectiveStatus(r.status, r.returnStatus) === b.status);
    return { ...b, count: items.length, value: items.reduce((s, r) => s + (Number(r.cost) || 0), 0) };
  }), [rows]);
  const metric = (d) => (byValue ? d.value : d.count);
  const total = data.reduce((s, d) => s + metric(d), 0);
  const fmt = (n) => (byValue ? `₹${formatLacs(n)} L` : n);

  if (rows === null) return <LoadingBlock />;

  return (
    <div>
      <div className="d-flex align-items-center flex-wrap gap-2 mb-3">
        <div className="btn-group btn-group-sm" role="group" aria-label="Chart type">
          {[['pie', 'fa-chart-pie'], ['bar', 'fa-chart-bar'], ['column', 'fa-chart-column']].map(([k, icon]) => (
            <button key={k} type="button" className={`btn ${chart === k ? 'btn-primary' : 'btn-outline-secondary'}`} onClick={() => setChart(k)} title={k}><i className={`fa-solid ${icon}`} /></button>
          ))}
        </div>
        <div className="form-check form-switch ms-auto mb-0">
          <input className="form-check-input" type="checkbox" role="switch" id="byValue" checked={byValue} onChange={(e) => setByValue(e.target.checked)} />
          <label className="form-check-label small" htmlFor="byValue">{byValue ? 'By value (₹ Lacs)' : 'By document count'}</label>
        </div>
      </div>

      {total === 0 ? (
        <div className="text-center text-body-secondary py-4"><i className="fa-solid fa-chart-pie fa-2x mb-2 d-block" />No data for this view.</div>
      ) : chart === 'pie' ? (
        <div className="d-flex align-items-center gap-3 flex-wrap justify-content-center">
          <svg viewBox="0 0 200 200" width="180" height="180" role="img" aria-label="Status summary pie">
            {(() => { let a = 0; return data.filter((d) => metric(d) > 0).map((d) => { const sweep = (metric(d) / total) * 360; const p = arc(100, 100, 95, a, a + sweep); a += sweep; return <path key={d.label} d={p} fill={d.color} stroke="#fff" strokeWidth="1" />; }); })()}
          </svg>
          <ul className="list-unstyled small mb-0">
            {data.map((d) => (
              <li key={d.label} className="d-flex align-items-center gap-2 mb-1">
                <span style={{ width: 11, height: 11, background: d.color, borderRadius: 3, display: 'inline-block' }} />
                <span className="flex-grow-1">{d.label}</span>
                <strong className="ms-2">{fmt(metric(d))}</strong>
                <span className="text-body-secondary">({total ? Math.round((metric(d) / total) * 100) : 0}%)</span>
              </li>
            ))}
          </ul>
        </div>
      ) : chart === 'column' ? (
        <div className="d-flex align-items-end justify-content-around" style={{ height: 200 }}>
          {data.map((d) => { const max = Math.max(1, ...data.map(metric)); return (
            <div key={d.label} className="d-flex flex-column align-items-center" style={{ width: '22%' }}>
              <strong className="small mb-1">{fmt(metric(d))}</strong>
              <div style={{ width: '70%', height: `${(metric(d) / max) * 150}px`, background: d.color, borderRadius: '4px 4px 0 0', minHeight: 2 }} title={d.label} />
              <div className="small text-body-secondary text-center mt-1" style={{ lineHeight: 1.1 }}>{d.label}</div>
            </div>
          ); })}
        </div>
      ) : (
        <div>
          {data.map((d) => { const max = Math.max(1, ...data.map(metric)); return (
            <div key={d.label} className="mb-2">
              <div className="d-flex justify-content-between small mb-1"><span>{d.label}</span><strong>{fmt(metric(d))}</strong></div>
              <div className="progress" style={{ height: 14 }}><div className="progress-bar" style={{ width: `${(metric(d) / max) * 100}%`, background: d.color }} /></div>
            </div>
          ); })}
        </div>
      )}
    </div>
  );
}
