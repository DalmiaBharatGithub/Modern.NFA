import { useEffect, useState } from 'react';
import Modal from '../common/Modal';
import { LoadingBlock } from '../common/Loader';
import { nfaService } from '../../services/nfaService';

/**
 * Compose "Comm" tab — the mail communication (NFA_COMMUNICATION) queued/sent for this NFA.
 * Read-only; each row's HTML body can be viewed in a dialog.
 */
export default function CommTab({ documentNo }) {
  const [rows, setRows] = useState(null);
  const [body, setBody] = useState(null); // { subject, html }

  useEffect(() => {
    if (!documentNo) { setRows([]); return undefined; }
    let live = true;
    setRows(null);
    nfaService.communications(documentNo)
      .then((r) => { if (live) setRows(r || []); })
      .catch(() => { if (live) setRows([]); });
    return () => { live = false; };
  }, [documentNo]);

  if (!documentNo) {
    return <p className="small text-body-secondary"><i className="fa-solid fa-circle-info me-1" />Mail communication appears here once the NFA is saved.</p>;
  }
  if (rows === null) return <LoadingBlock rows={4} />;
  if (rows.length === 0) {
    return (
      <div className="text-center text-body-secondary py-4">
        <i className="fa-solid fa-paper-plane fa-lg mb-2 d-block" />No mail communication for this NFA yet.
      </div>
    );
  }

  return (
    <>
      <div className="table-responsive">
        <table className="table table-sm align-middle mb-0">
          <thead>
            <tr><th>Action</th><th>Recipient</th><th>To/CC</th><th>Subject</th><th>Status</th><th className="text-end">Body</th></tr>
          </thead>
          <tbody>
            {rows.map((m) => (
              <tr key={m.code}>
                <td className="fw-semibold">{m.action}</td>
                <td className="text-break">{m.recipient}</td>
                <td>{m.toCcBcc}</td>
                <td className="text-break">{m.subject}</td>
                <td>
                  {m.sent
                    ? <span className="badge bg-success-subtle text-success-emphasis"><i className="fa-solid fa-check me-1" />Sent</span>
                    : <span className="badge bg-warning-subtle text-warning-emphasis"><i className="fa-solid fa-clock me-1" />Queued</span>}
                </td>
                <td className="text-end">
                  <button type="button" className="btn btn-sm btn-outline-secondary" title="View mail body" onClick={() => setBody({ subject: m.subject, html: m.body })}>
                    <i className="fa-solid fa-eye" />
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <Modal show={!!body} onClose={() => setBody(null)} title={body?.subject || 'Mail'} icon="fa-solid fa-envelope-open-text" size="lg">
        {/* Body is admin-authored template HTML from NFA_MAIL_TEMPLATES. */}
        <div className="border rounded p-3 bg-body-tertiary" style={{ maxHeight: 420, overflowY: 'auto' }}
          dangerouslySetInnerHTML={{ __html: body?.html || '' }} />
      </Modal>
    </>
  );
}
