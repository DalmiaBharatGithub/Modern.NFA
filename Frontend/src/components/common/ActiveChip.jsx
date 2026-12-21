/** Status chip for 1 = Active (green) / 2 = Inactive (red). Pass `active` (1 | 2) or `text` ('Active' | 'Inactive'). */
export default function ActiveChip({ active, text }) {
  const on = text ? String(text).toLowerCase() === 'active' : Number(active) === 1;
  return on
    ? <span className="nfa-status nfa-status-success"><i className="fa-solid fa-circle-check" aria-hidden="true" />Active</span>
    : <span className="nfa-status nfa-status-danger"><i className="fa-solid fa-circle-xmark" aria-hidden="true" />Inactive</span>;
}
