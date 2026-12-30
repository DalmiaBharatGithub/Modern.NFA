import { useState } from 'react';
import Modal from '../../components/common/Modal';
import EmptyState from '../../components/common/EmptyState';
import LoadingButton from '../../components/common/LoadingButton';
import Pager from '../../components/common/Pager';
import { SelectInput } from '../../components/common/FormField';
import { useToast } from '../../context/ToastContext';
import { userMasterService } from '../../services/userMasterService';

const FIELD = { business: 'Business', lines: 'Lines', ou: 'Operating unit', prg: 'Department', designation: 'Designation' };
const KEY = { business: 'businessId', ou: 'ouId', prg: 'prgId', designation: 'designation' };
const PAGE = 20;
/** The value HR4U leads to is preselected. */
/** One line per user; NO_LINE removes the line. */
const NO_LINE = 'none';

/** After an HR4U sync: users whose NUM_USER_BUSINESS / OU / PRG / DESIGNATION / LINES are not in the master tables, with the correction next to each value. */
export default function MasterReviewModal({ show, review, onClose, lookups, canEdit, onSaved }) {
  const toast = useToast();
  const [draft, setDraft] = useState({}); // userId -> { field: value }
  const [saving, setSaving] = useState(null);
  const [onlyErrors, setOnlyErrors] = useState(true);
  const [page, setPage] = useState(1);

  const all = review?.rows || [];
  const errors = all.filter((r) => r.mismatches.some((m) => m.blocking));
  const list = onlyErrors ? errors : all;
  const current = Math.min(page, Math.max(1, Math.ceil(list.length / PAGE)));
  const set = (id, field, value) => setDraft((d) => ({ ...d, [id]: { ...d[id], [field]: value } }));
  const options = { business: lookups.businesses, ou: lookups.ous, prg: lookups.depts, designation: lookups.designations.filter((d) => Number(d.active ?? 1) === 1) };

  const save = async (r) => {
    const d = draft[r.userId] || {};
    const body = {};
    r.mismatches.forEach((m) => {
      if (m.field === 'lines') { const v = d.lines || m.suggested; if (m.blocking && v) body.lineIds = v === NO_LINE ? [] : [Number(v)]; } else if (m.blocking && (d[m.field] || m.suggested)) body[KEY[m.field]] = Number(d[m.field] || m.suggested);
    });
    if (!Object.keys(body).length) { toast.warning('Please select the correct value first.'); return; }
    setSaving(r.userId);
    try {
      await userMasterService.masterCorrect(r.userId, body);
      toast.success(`${r.name} updated.`);
      setDraft((x) => { const n = { ...x }; delete n[r.userId]; return n; });
      await onSaved();
    } catch (e) { toast.error(e); } finally { setSaving(null); }
  };

  return (
    <Modal show={show} onClose={onClose} size="xl" icon="fa-solid fa-clipboard-check" title="Review user master"
      footer={<button className="btn btn-light" onClick={onClose}>Close</button>}>
      <p className="small text-body-secondary">These active users have values in NFA_USER_MASTER that do not match the master tables. Select the correct value and save each user.</p>
      <div className="form-check mb-2">
        <input id="mr-errors" type="checkbox" className="form-check-input" checked={onlyErrors} onChange={(e) => { setOnlyErrors(e.target.checked); setPage(1); }} />
        <label htmlFor="mr-errors" className="form-check-label">Only values that must be corrected ({errors.length} of {all.length} users)</label>
      </div>
      {!onlyErrors && all.length > errors.length && (
        <div className="alert alert-info small py-2">“Information” rows need no change here: the user has a valid value, but the HR4U text is not in the NFA master table (add it in Master Maintenance).</div>
      )}
      {list.length === 0 ? <EmptyState icon="fa-solid fa-circle-check" title="Nothing to correct" message="All active users match the master tables." /> : (
        <>
          <div className="table-responsive">
            <table className="table nfa-table align-middle mb-0">
              <thead><tr><th>User</th><th>Field</th><th>Current value</th><th>HR4U value</th><th style={{ minWidth: 230 }}>Correct value</th><th /></tr></thead>
              {list.slice((current - 1) * PAGE, current * PAGE).map((r) => {
                const rows = r.mismatches.filter((m) => !onlyErrors || m.blocking);
                return (
                  <tbody key={r.userId}>
                    {rows.map((m, i) => {
                      const ou = Number(draft[r.userId]?.ou || r.ouId);
                      return (
                        <tr key={m.field + m.reference}>
                          {i === 0 && <td rowSpan={rows.length} data-label="User"><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary">{r.userCode} · {r.email}</div></td>}
                          <td data-label="Field">{FIELD[m.field]}<div className="small text-body-secondary">{m.column} → {m.reference}</div></td>
                          <td data-label="Current value"><strong>{m.value || '-'}</strong><div className={`small ${m.blocking ? 'text-danger' : 'text-body-secondary'}`}>{m.blocking ? m.problem : `Information: ${m.problem}`}</div></td>
                          <td data-label="HR4U value">{m.hr4uValue || '-'}</td>
                          <td data-label="Correct value">
                            {!m.blocking ? <span className="small text-body-secondary">No change needed</span>
                              : m.field === 'lines'
                                ? <SelectInput value={draft[r.userId]?.lines || m.suggested || ''} onChange={(v) => set(r.userId, 'lines', v)} options={[...lookups.lines.filter((l) => Number(l.ouId) === ou && Number(l.active) === 1), { value: NO_LINE, label: 'No line' }]} disabled={!canEdit} placeholder="Select the line" />
                                : <SelectInput value={draft[r.userId]?.[m.field] || m.suggested || ''} onChange={(v) => set(r.userId, m.field, v)} options={options[m.field]} disabled={!canEdit} />}
                          </td>
                          {i === 0 && <td rowSpan={rows.length} className="text-end">{rows.some((x) => x.blocking) && <LoadingButton className="btn btn-sm btn-primary" loading={saving === r.userId} icon="fa-regular fa-floppy-disk" onClick={() => save(r)} disabled={!canEdit}>Save</LoadingButton>}</td>}
                        </tr>
                      );
                    })}
                  </tbody>
                );
              })}
            </table>
          </div>
          <Pager page={current} pageSize={PAGE} total={list.length} onChange={setPage} label="users" />
        </>
      )}
    </Modal>
  );
}
