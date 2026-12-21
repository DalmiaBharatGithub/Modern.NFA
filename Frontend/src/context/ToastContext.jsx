import { createContext, useCallback, useContext, useMemo, useRef, useState } from 'react';

const ToastContext = createContext(null);
const ICONS = { success: 'fa-circle-check', danger: 'fa-circle-xmark', warning: 'fa-triangle-exclamation', info: 'fa-circle-info' };
const TITLES = { success: 'Success', danger: 'Error', warning: 'Warning', info: 'Information' };

/** Centralised notifications (Bootstrap 5 toast markup, React-controlled). */
export function ToastProvider({ children }) {
  const [toasts, setToasts] = useState([]);
  const idRef = useRef(0);

  const dismiss = useCallback((id) => setToasts((t) => t.filter((x) => x.id !== id)), []);
  const push = useCallback((type, message, opts = {}) => {
    const id = ++idRef.current;
    setToasts((t) => [...t.slice(-4), { id, type, message, title: opts.title || TITLES[type] }]);
    const ttl = opts.duration ?? (type === 'danger' ? 7000 : 4500);
    if (ttl > 0) setTimeout(() => dismiss(id), ttl);
    return id;
  }, [dismiss]);

  const api = useMemo(() => ({
    success: (m, o) => push('success', m, o),
    error: (m, o) => push('danger', typeof m === 'string' ? m : m?.message || 'Something went wrong.', o),
    warning: (m, o) => push('warning', m, o),
    info: (m, o) => push('info', m, o),
    dismiss,
  }), [push, dismiss]);

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="nfa-toasts" aria-live="polite" aria-atomic="true">
        {toasts.map((t) => (
          <div key={t.id} className={`toast show nfa-toast nfa-toast-${t.type}`} role={t.type === 'danger' ? 'alert' : 'status'}>
            <div className="d-flex align-items-start gap-2 p-3">
              <i className={`fa-solid ${ICONS[t.type]} nfa-toast-icon`} aria-hidden="true" />
              <div className="flex-grow-1">
                <div className="fw-semibold">{t.title}</div>
                <div className="small text-body-secondary text-break">{t.message}</div>
              </div>
              <button type="button" className="btn-close btn-sm" aria-label="Close" onClick={() => dismiss(t.id)} />
            </div>
            <div className="nfa-toast-bar" />
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

export const useToast = () => useContext(ToastContext);
