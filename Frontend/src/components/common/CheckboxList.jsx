import { useMemo, useState } from 'react';

/**
 * A visible "check listbox" for multi-selection: every option is shown at once with a checkbox,
 * instead of a dropdown multi-select. Options: [{ value, label }]; value is an array of selected values.
 */
export default function CheckboxList({ options = [], value = [], onChange, disabled, searchable = true, height = 240, placeholder = 'No options available' }) {
  const [q, setQ] = useState('');
  const sel = useMemo(() => new Set((value || []).map(String)), [value]);
  const filtered = q.trim() ? options.filter((o) => o.label.toLowerCase().includes(q.toLowerCase())) : options;
  const toggle = (v) => {
    const s = String(v);
    onChange(sel.has(s) ? value.filter((x) => String(x) !== s) : [...value, v]);
  };
  return (
    <div className={`nfa-checklist border rounded ${disabled ? 'opacity-50' : ''}`}>
      {searchable && (
        <div className="p-2 border-bottom d-flex gap-2 align-items-center">
          <div className="input-group input-group-sm flex-grow-1">
            <span className="input-group-text bg-white"><i className="fa-solid fa-magnifying-glass" /></span>
            <input className="form-control" placeholder="Search…" value={q} onChange={(e) => setQ(e.target.value)} disabled={disabled} aria-label="Search options" />
          </div>
          <button type="button" className="btn btn-link btn-sm p-0 text-nowrap" disabled={disabled} onClick={() => onChange(options.map((o) => o.value))}>Select all</button>
          <button type="button" className="btn btn-link btn-sm p-0 text-danger text-nowrap" disabled={disabled} onClick={() => onChange([])}>Clear</button>
        </div>
      )}
      <ul className="list-unstyled mb-0 nfa-checklist-items" style={{ maxHeight: height, overflowY: 'auto' }} role="listbox" aria-multiselectable="true">
        {filtered.length === 0 && <li className="px-3 py-2 text-body-secondary small">{q ? 'No matches' : placeholder}</li>}
        {filtered.map((o) => (
          <li key={o.value} role="option" aria-selected={sel.has(String(o.value))}>
            <label className="d-flex align-items-center gap-2 px-3 py-2 nfa-checklist-item mb-0">
              <input type="checkbox" className="form-check-input mt-0" checked={sel.has(String(o.value))} disabled={disabled} onChange={() => toggle(o.value)} />
              <span>{o.label}</span>
            </label>
          </li>
        ))}
      </ul>
      {!disabled && <div className="px-3 py-1 small text-body-secondary border-top">{(value || []).length} selected</div>}
    </div>
  );
}
