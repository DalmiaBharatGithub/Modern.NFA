import { STATUS_META } from '../../utils/constants';

export default function StatusBadge({ status, text }) {
  const m = STATUS_META[Number(status)] || { label: text || 'Unknown', icon: 'fa-solid fa-circle-question', tone: 'secondary' };
  return <span className={`nfa-status nfa-status-${m.tone}`}><i className={m.icon} aria-hidden="true" /> {text || m.label}</span>;
}
