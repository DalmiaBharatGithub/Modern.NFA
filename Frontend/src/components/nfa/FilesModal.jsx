import { useEffect, useState } from 'react';
import Modal from '../common/Modal';
import DataTable from '../common/DataTable';
import { attachmentService } from '../../services/attachmentService';
import { useToast } from '../../context/ToastContext';
import { formatDate } from '../../utils/formatters';

/** "Files & Attachments" modal (modalAttachments / createAttachmentDIV). Read-only download list. */
export default function FilesModal({ documentNo, onClose }) {
  const toast = useToast();
  const [rows, setRows] = useState([]);
  const [loading, setLoading] = useState(false);
  useEffect(() => {
    if (!documentNo) return;
    setLoading(true);
    attachmentService.list(documentNo).then(setRows).catch((e) => toast.error(e)).finally(() => setLoading(false));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [documentNo]);
  return (
    <Modal show={!!documentNo} onClose={onClose} size="lg" icon="fa-solid fa-paperclip" title={`Files & Attachments · ${documentNo || ''}`}>
      <DataTable loading={loading} rows={rows} searchable={false} rowKey={(r) => r.id} emptyTitle="No attachments" emptyIcon="fa-solid fa-paperclip"
        columns={[
          { key: 'serial', header: 'SLN' }, { key: 'description', header: 'Description' }, { key: 'fileName', header: 'File' },
          { key: 'createdOn', header: 'Date', render: (r) => formatDate(r.createdOn) },
          { key: 'dl', header: '', sortable: false, className: 'text-end', render: (r) => <button className="btn btn-sm btn-outline-primary" aria-label={`Download ${r.fileName}`} onClick={() => attachmentService.download(r).catch((e) => toast.error(e))}><i className="fa-solid fa-download" /></button> },
        ]} />
    </Modal>
  );
}
