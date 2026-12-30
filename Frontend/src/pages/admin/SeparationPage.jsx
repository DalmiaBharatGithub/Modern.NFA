import { useCallback, useEffect, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import LoadingButton from '../../components/common/LoadingButton';
import { LoadingBlock } from '../../components/common/Loader';
import UnitLimitNote, { useUnitScope } from '../../components/admin/UnitLimitNote';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { separationService } from '../../services/separationService';

/** Approvers about to separate (last working day) who still have documents pending with them. */
export default function SeparationPage() {
  useDocumentTitle('Separation');
  const toast = useToast();
  const scope = useUnitScope();
  const [rows, setRows] = useState(null);
  const [notifying, setNotifying] = useState(false);

  const load = useCallback(async () => {
    setRows(null);
    try { setRows(await separationService.list()); }
    catch (e) { toast.error(e?.message || 'Could not load separation list.'); setRows([]); }
  }, [toast]);

  useEffect(() => { load(); }, [load]);

  const notify = async () => {
    setNotifying(true);
    try {
      const r = await separationService.notify();
      toast.success(`${r?.queued ?? 0} separation notice(s) queued.`);
    } catch (e) { toast.error(e?.message || 'Could not queue notices.'); }
    finally { setNotifying(false); }
  };

  return (
    <div>
      <PageHeader title="Separation" icon="fa-solid fa-user-clock"
        subtitle="Approvers whose last working day is set (or past) and who still have documents pending with them."
        actions={scope?.allUnits && <LoadingButton loading={notifying} icon="fa-solid fa-paper-plane" onClick={notify} disabled={!rows?.length}>Notify now</LoadingButton>} />

      <UnitLimitNote scope={scope} />
      {rows === null ? <LoadingBlock rows={6} /> : rows.length === 0 ? (
        <div className="nfa-card p-4 text-center text-body-secondary">
          <i className="fa-regular fa-circle-check fa-2x mb-2 d-block" />No approver with a pending separation and open documents.
        </div>
      ) : (
        <div className="nfa-card p-0">
          <div className="table-responsive">
            <table className="table nfa-table align-middle mb-0">
              <thead><tr><th>Approver</th><th>E-mail</th><th>Last working day</th><th>Status</th><th className="text-center">Pending</th><th>Pending documents</th></tr></thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={r.userId}>
                    <td data-label="Approver"><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary">{r.userCode}</div></td>
                    <td data-label="E-mail" className="small">{r.mail}</td>
                    <td data-label="Last working day">{r.lastWorkingDate}
                      {!r.separated && r.daysLeft >= 0 && <div className="small text-body-secondary">in {r.daysLeft} day(s)</div>}</td>
                    <td data-label="Status">
                      {r.separated
                        ? <span className="nfa-status nfa-status-danger"><i className="fa-solid fa-user-xmark" />Separated</span>
                        : <span className="nfa-status nfa-status-warning"><i className="fa-solid fa-triangle-exclamation" />Separating</span>}
                    </td>
                    <td data-label="Pending" className="text-center"><span className="badge text-bg-danger">{r.pendingCount}</span></td>
                    <td data-label="Pending documents" className="small">{r.pendingDocs?.length ? r.pendingDocs.join(', ') : <span className="text-body-secondary">-</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}
