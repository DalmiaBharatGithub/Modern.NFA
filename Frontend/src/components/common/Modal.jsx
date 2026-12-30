import { useEffect, useRef } from 'react';
import { createPortal } from 'react-dom';

/** tall: uses the height of the page. React-controlled Bootstrap 5 modal (no jQuery). Esc closes; focus moves into the dialog. */
export default function Modal({ show, onClose, title, children, footer, size, scrollable = true, staticBackdrop = false, fullscreenSm = true, icon, tall = false }) {
  const ref = useRef(null);
  // Keep the latest callbacks in refs so the open/focus effect does NOT depend on them.
  // Previously `onClose` (an inline arrow passed by every caller) was in the deps, so each keystroke
  // re-ran this effect and re-focused the first field — the cursor jumped out of textareas on every key.
  const onCloseRef = useRef(onClose);
  const staticRef = useRef(staticBackdrop);
  onCloseRef.current = onClose;
  staticRef.current = staticBackdrop;
  useEffect(() => {
    if (!show) return undefined;
    const prev = document.activeElement;
    document.body.classList.add('modal-open');
    const onKey = (e) => { if (e.key === 'Escape' && !staticRef.current) onCloseRef.current?.(); };
    document.addEventListener('keydown', onKey);
    const t = setTimeout(() => ref.current?.querySelector('[autofocus],input,select,textarea,button.btn-primary')?.focus(), 30);
    return () => { clearTimeout(t); document.removeEventListener('keydown', onKey); document.body.classList.remove('modal-open'); prev?.focus?.(); };
  }, [show]);

  if (!show) return null;
  const dialogCls = ['modal-dialog', 'modal-dialog-centered', scrollable && 'modal-dialog-scrollable', size && `modal-${size}`, tall && 'nfa-modal-tall', fullscreenSm && 'modal-fullscreen-sm-down'].filter(Boolean).join(' ');
  return createPortal(
    <>
      <div className="modal fade show d-block nfa-modal" tabIndex={-1} role="dialog" aria-modal="true"
        onMouseDown={(e) => { if (e.target === e.currentTarget && !staticBackdrop) onClose?.(); }}>
        <div className={dialogCls} ref={ref}>
          <div className="modal-content">
            <div className="modal-header">
              <h5 className="modal-title d-flex align-items-center gap-2">{icon && <i className={icon} />}{title}</h5>
              <button type="button" className="btn-close" aria-label="Close" onClick={onClose} />
            </div>
            <div className="modal-body">{children}</div>
            {footer && <div className="modal-footer">{footer}</div>}
          </div>
        </div>
      </div>
      <div className="modal-backdrop fade show" />
    </>,
    document.body,
  );
}
