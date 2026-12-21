/** Label + control + help/validation text. Children is the control. */
export default function FormField({ label, htmlFor, required, help, error, children, className = '', counter }) {
  return (
    <div className={`nfa-field ${className}`}>
      {label && (
        <label htmlFor={htmlFor} className="form-label d-flex justify-content-between">
          <span>{label}{required && <span className="text-danger ms-1" aria-hidden="true">*</span>}</span>
          {counter && <span className="text-body-secondary fw-normal small">{counter}</span>}
        </label>
      )}
      {children}
      {error ? <div className="invalid-feedback d-block">{error}</div> : help && <div className="form-text">{help}</div>}
    </div>
  );
}

/** Keep the first option for each value so a dropdown never renders duplicate React keys
 *  (e.g. an approver who is both an OU approver and a universal approver). */
function dedupeByValue(options) {
  const seen = new Set();
  return options.filter((o) => {
    const key = String(o.value);
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

export function SelectInput({ id, value, onChange, options = [], placeholder = 'Select', disabled, invalid, className = '' }) {
  return (
    <select id={id} className={`form-select ${invalid ? 'is-invalid' : ''} ${className}`} value={value ?? ''} disabled={disabled}
      onChange={(e) => onChange(e.target.value)}>
      <option value="">{placeholder}</option>
      {dedupeByValue(options).map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
    </select>
  );
}
