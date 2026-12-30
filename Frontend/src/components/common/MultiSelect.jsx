import { useEffect, useMemo, useRef, useState } from 'react';

/** Searchable multi-select with chips (replaces jQuery Select2; fully offline). allText: shown instead of the chips while every option is checked. */
export default function MultiSelect({ id, options = [], value = [], onChange, placeholder = 'Select…', disabled, single = false, maxChips = 3, allText, checkAllText = 'Select all', clearText = 'Clear' }) {
  const [open, setOpen] = useState(false);
  const [q, setQ] = useState('');
  const ref = useRef(null);

  useEffect(() => {
    const h = (e) => { if (!ref.current?.contains(e.target)) setOpen(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, []);

  const sel = useMemo(() => new Set((value || []).map(String)), [value]);
  const filtered = options.filter((o) => o.label.toLowerCase().includes(q.toLowerCase()));
  const toggle = (v) => {
    const s = String(v);
    if (single) { onChange(sel.has(s) ? [] : [v]); setOpen(false); return; }
    onChange(sel.has(s) ? value.filter((x) => String(x) !== s) : [...value, v]);
  };
  const chosen = options.filter((o) => sel.has(String(o.value)));
  const all = !!allText && chosen.length === options.length;

  return (
    <div className={`nfa-multiselect ${disabled ? 'disabled' : ''}`} ref={ref}>
      <button type="button" id={id} className="form-select text-start nfa-ms-toggle" disabled={disabled} aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        {all && <span>{allText}</span>}
        {!all && chosen.length === 0 && <span className="text-body-secondary">{placeholder}</span>}
        {!all && chosen.slice(0, maxChips).map((c) => (
          <span key={c.value} className="nfa-chip">{c.label}
            {!disabled && <i role="button" aria-label={`Remove ${c.label}`} className="fa-solid fa-xmark ms-1" onClick={(e) => { e.stopPropagation(); toggle(c.value); }} />}
          </span>
        ))}
        {!all && chosen.length > maxChips && <span className="nfa-chip nfa-chip-more">+{chosen.length - maxChips}</span>}
      </button>
      {open && !disabled && (
        <div className="nfa-ms-menu shadow">
          <div className="p-2 border-bottom">
            <input className="form-control form-control-sm" placeholder="Search…" value={q} onChange={(e) => setQ(e.target.value)} autoFocus />
          </div>
          {!single && (
            <div className="d-flex justify-content-between px-3 py-1 small border-bottom">
              <button type="button" className="btn btn-link btn-sm p-0" onClick={() => onChange(options.map((o) => o.value))}>{checkAllText}</button>
              <button type="button" className="btn btn-link btn-sm p-0 text-danger" onClick={() => onChange([])}>{clearText}</button>
            </div>
          )}
          <ul className="list-unstyled mb-0 nfa-ms-list" role="listbox" aria-multiselectable={!single}>
            {filtered.length === 0 && <li className="px-3 py-2 text-body-secondary small">No matches</li>}
            {filtered.map((o) => (
              <li key={o.value} role="option" aria-selected={sel.has(String(o.value))}>
                <label className="nfa-ms-item">
                  <input type={single ? 'radio' : 'checkbox'} className="form-check-input me-2" checked={sel.has(String(o.value))} onChange={() => toggle(o.value)} />
                  {o.label}
                </label>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}
