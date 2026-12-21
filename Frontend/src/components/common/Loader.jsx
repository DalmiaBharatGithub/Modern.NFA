export function Spinner({ size = 'sm', className = '' }) {
  return <span className={`spinner-border spinner-border-${size} ${className}`} role="status" aria-hidden="true" />;
}

export function LoadingBlock({ text = 'Loading…', rows = 3 }) {
  return (
    <div className="nfa-loading" aria-busy="true">
      <div className="d-flex align-items-center gap-2 text-body-secondary mb-3"><Spinner /> <span>{text}</span></div>
      {Array.from({ length: rows }).map((_, i) => <div key={i} className="placeholder-glow mb-2"><span className="placeholder col-12 rounded" style={{ height: '1.6rem' }} /></div>)}
    </div>
  );
}

export function LoadingOverlay({ show, text = 'Please wait…' }) {
  if (!show) return null;
  return (
    <div className="nfa-overlay" role="alert" aria-live="assertive">
      <div className="nfa-overlay-box"><Spinner size="md" /><span>{text}</span></div>
    </div>
  );
}
