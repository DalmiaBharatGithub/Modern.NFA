import DataTable from '../common/DataTable';
import PlainText from '../common/PlainText';
import { formatDate, formatLacs } from '../../utils/formatters';

/** Map an approval row to a status symbol (icon), using the numeric action flag + change mode.
 *  The original status text is kept as the tooltip so meaning is preserved on hover. */
function statusSymbol(r) {
  const f = Number(r.actionFlag);
  const returned = Number(r.changeMode) > 0 && f === 1;
  if (returned) return { icon: 'fa-solid fa-rotate-left', tone: 'orange', label: r.status || 'Returned' };
  if (f === 2 || f === 9) return { icon: 'fa-solid fa-circle-check', tone: 'success', label: r.status || 'Approved' };
  if (f === 5) return { icon: 'fa-solid fa-circle-xmark', tone: 'danger', label: r.status || 'Rejected' };
  if (f === 1) return { icon: 'fa-solid fa-hourglass-half', tone: 'warning', label: r.status || 'Pending' };
  return { icon: 'fa-regular fa-clock', tone: 'secondary', label: r.status || 'Waiting' };
}

const ageText = (d) => (d === null || d === undefined || d === '' ? '—' : `${d}d`);
const padCode = (c) => (c ? String(c).trim().padStart(8, '0') : '');

/** Break a name onto a second line at the first whitespace at/after 20 chars; otherwise keep one line. */
function splitName(name) {
  const n = String(name || '').trim();
  if (n.length <= 20) return [n];
  const idx = n.indexOf(' ', 20);
  return idx === -1 ? [n] : [n.slice(0, idx), n.slice(idx + 1).trim()];
}

/** Release strategy / approval levels (gridRS, gridRS1).
 *  onRemind(row): optional — shows a reminder button on the approver currently holding the document. */
export default function ApprovalsTable({ rows, loading, showDoa = true, onRemind, remindingId = null,
  emptyTitle = 'No approval route yet', emptyMessage = 'The release strategy appears after selecting the document type.' }) {
  return (
    <DataTable
      loading={loading} rows={rows} rowKey={(r) => `${r.level}-${r.id}`} searchable={false}
      emptyTitle={emptyTitle} emptyMessage={emptyMessage} emptyIcon="fa-solid fa-route"
      columns={[
        { key: 'level', header: 'Level', render: (r) => <span className="nfa-level">{r.level}</span> },
        {
          key: 'approver', header: 'Approver', style: { width: '15%' }, render: (r) => (
            <div className="nfa-approver-cell">
              {splitName(r.approver).map((ln, i) => (
                <div key={i} className="fw-semibold nfa-approver-name" style={{ whiteSpace: 'nowrap' }}>{ln}</div>
              ))}
              {padCode(r.code) && <div className="small text-body-secondary font-monospace">{padCode(r.code)}</div>}
            </div>
          ),
        },
        ...(showDoa ? [{ key: 'doaAmount', header: '₹ (Lacs)', render: (r) => formatLacs(r.doaAmount) }] : []),
        {
          key: 'status', header: 'Status', render: (r) => {
            const s = statusSymbol(r);
            return <span className={`nfa-status-symbol text-${s.tone}`} title={s.label} aria-label={s.label}><i className={s.icon} /></span>;
          },
        },
        {
          key: 'age', header: <i className="fa-solid fa-clock" title="Age (days with approver)" />, label: 'Age', sortable: false,
          render: (r) => <span title="Days with this approver">{ageText(r.ageDays)}</span>,
        },
        {
          key: 'dates', header: 'Received / Action', sortable: false, render: (r) => (
            <div className="small nfa-date-stack">
              <div title="Received date"><i className="fa-solid fa-inbox me-1 text-body-secondary" />{formatDate(r.receivedOn) || '—'}</div>
              <div title="Action date"><i className="fa-solid fa-flag-checkered me-1 text-body-secondary" />{formatDate(r.actionOn) || '—'}</div>
            </div>
          ),
        },
        {
          key: 'comments', header: 'Remark', style: { width: '25%' }, render: (r) => (r.comments
            ? <PlainText text={r.comments} className="small nfa-approval-remark" />
            : <span className="text-body-secondary">—</span>),
        },
        ...(onRemind ? [{
          key: 'remind', header: <i className="fa-solid fa-envelope" title="Send reminder" />, label: 'Remind', sortable: false,
          render: (r) => (Number(r.actionFlag) === 1 ? (
            <button type="button" className="btn btn-sm nfa-remind-btn"
              style={{ backgroundColor: '#d63384', borderColor: '#d63384', color: '#fff' }}
              title={`Send a reminder e-mail to ${r.approver}`} aria-label="Send reminder"
              disabled={remindingId === r.id} onClick={() => onRemind(r)}>
              <i className={remindingId === r.id ? 'fa-solid fa-spinner fa-spin' : 'fa-solid fa-envelope'} />
            </button>
          ) : null),
        }] : []),
      ]}
    />
  );
}
