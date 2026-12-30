import { useMemo, useState } from 'react';
import FormField from '../../../components/common/FormField';

const GROUPS = ['OU approver', 'Unit approver', 'Universal approver', ''];
const title = (k) => (k ? `${k}s` : 'Not an approver any more');

/** People who can be chosen. present: part of a release strategy (of the unit), or an NFA is pending with them; otherwise active approvers of the unit and universal approvers. */
export const switchPeople = (people, ou, present) => people.filter((p) => (present
  ? (ou ? p.strategyOus.includes(ou) || (p.pending && p.ouId === ou) : p.strategyOus.length > 0 || p.pending)
  : p.active && p.kind && (!ou || p.kind === 'Universal approver' || p.ouId === ou)));

/** List box with a find field, grouped by type of approver. */
export default function SwitchPersonList({ id, label, people, value, onChange, help }) {
  const [text, setText] = useState('');
  const shown = useMemo(() => {
    const t = text.trim().toLowerCase();
    return people.filter((p) => !t || `${p.name} ${p.code} ${p.email} ${p.ou}`.toLowerCase().includes(t) || String(p.value) === String(value));
  }, [people, text, value]);
  return (
    <FormField label={`${label} (${people.length})`} required htmlFor={id} help={help}>
      <input className="form-control mb-1" autoComplete="off" placeholder="Find by name, code, e-mail or OU" aria-label={`Find: ${label}`} value={text} onChange={(e) => setText(e.target.value)} />
      <select id={id} className="form-select nfa-person-list" size={12} value={String(value || '')} onChange={(e) => onChange(e.target.value)}>
        {/* Without this the browser marks the first person, and a click on that person changes nothing. */}
        <option value="" hidden />
        {GROUPS.map((k) => {
          const rows = shown.filter((p) => p.kind === k);
          return rows.length ? <optgroup key={k} label={title(k)}>{rows.map((p) => <option key={p.value} value={String(p.value)}>{`${p.name} (${p.code})${p.ou ? ` – ${p.ou}` : ''}${p.active ? '' : ' – inactive'}`}</option>)}</optgroup> : null;
        })}
      </select>
      {!shown.length && <div className="small text-body-secondary mt-1">Nobody found.</div>}
    </FormField>
  );
}
