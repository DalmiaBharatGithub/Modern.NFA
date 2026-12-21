import { createContext, useCallback, useContext, useState } from 'react';
import Modal from '../components/common/Modal';

const ConfirmContext = createContext(null);

/** `await confirm({ title, message, confirmText, tone })` -> true / false. Used before every destructive action. */
export function ConfirmProvider({ children }) {
  const [state, setState] = useState(null);

  const confirm = useCallback((opts) => new Promise((resolve) => setState({ tone: 'danger', confirmText: 'Yes, continue', cancelText: 'Cancel', ...opts, resolve })), []);
  const close = (v) => { state?.resolve(v); setState(null); };

  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      <Modal
        show={!!state}
        onClose={() => close(false)}
        size="sm"
        title={<><i className={`fa-solid ${state?.tone === 'danger' ? 'fa-triangle-exclamation text-danger' : 'fa-circle-question text-primary'} me-2`} />{state?.title || 'Please confirm'}</>}
        footer={<>
          <button type="button" className="btn btn-light" onClick={() => close(false)}>{state?.cancelText}</button>
          <button type="button" className={`btn btn-${state?.tone || 'danger'}`} onClick={() => close(true)} autoFocus>{state?.confirmText}</button>
        </>}
      >
        <p className="mb-0">{state?.message}</p>
      </Modal>
    </ConfirmContext.Provider>
  );
}

export const useConfirm = () => useContext(ConfirmContext);
