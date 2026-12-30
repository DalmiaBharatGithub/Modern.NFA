import { useEffect, useMemo, useState } from 'react';
import Modal from '../../../components/common/Modal';
import FormField, { SelectInput } from '../../../components/common/FormField';
import LoadingButton from '../../../components/common/LoadingButton';
import { useToast } from '../../../context/ToastContext';
import { routingService } from '../../../services/routingService';
import { lookupService } from '../../../services/lookupService';
import { userMasterService } from '../../../services/userMasterService';
import { sanitizeNumber } from '../../../utils/validators';

/**
 * Copy Release Strategy (Module 4.4): the source is shown and only read. The user picks the target combination
 * (business, OU, department, document type, line, budget), reviews the copied levels and saves a NEW strategy (new routing ID).
 * The API refuses a target combination that already exists and approvers that are not valid for the target OU.
 */
export default function CopyStrategyModal({ source, lookups, onClose, onCopied }) {
  const toast = useToast();
  const [t, setT] = useState(null);
  const [ous, setOus] = useState([]);
  const [lines, setLines] = useState([]);
  const [approvers, setApprovers] = useState([]);
  const [levels, setLevels] = useState([]);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (!source) return;
    setT({ ...source.header, lineId: source.header.lineId || '' });
    setLevels(source.levels.map((l) => ({ level: l.level, approverId: l.approverId, approver: l.approver, amount: l.amount })));
  }, [source]);

  useEffect(() => {
    if (!t?.businessId) { setOus([]); return; }
    lookupService.operatingUnits({ businessId: t.businessId }).then(setOus).catch(() => setOus([]));
  }, [t?.businessId]);
  useEffect(() => {
    if (!t?.ouId) { setLines([]); setApprovers([]); return; }
    userMasterService.lines(Number(t.ouId)).then((l) => setLines(l.filter((x) => Number(x.active) === 1))).catch(() => setLines([]));
    routingService.approvers({ businessId: t.businessId, ouId: t.ouId, prgId: t.prgId || 0, docType: t.docType || 0 }).then(setApprovers).catch(() => setApprovers([]));
  }, [t?.businessId, t?.ouId, t?.prgId, t?.docType]);

  const eligible = useMemo(() => new Set(approvers.map((a) => String(a.value))), [approvers]);
  if (!source || !t) return null;

  const setHead = (k) => (v) => setT((x) => ({ ...x, [k]: v, ...(k === 'businessId' ? { ouId: '', lineId: '' } : {}), ...(k === 'ouId' ? { lineId: '' } : {}) }));
  const setLevel = (i, k, v) => setLevels((ls) => ls.map((l, x) => (x === i ? { ...l, [k]: v } : l)));
  const renumber = (ls) => ls.map((l, i) => ({ ...l, level: i + 1 }));
  const sameAsSource = ['businessId', 'ouId', 'prgId', 'docType', 'budget'].every((k) => String(t[k]) === String(source.header[k]))
    && String(t.lineId || '') === String(source.header.lineId || '');

  const save = async () => {
    if (!['businessId', 'ouId', 'prgId', 'docType', 'budget'].every((k) => Number(t[k]))) { toast.warning('Please select business, OU, department, document type and budget.'); return; }
    if (sameAsSource) { toast.warning('Choose a different target combination – this one is the source strategy.'); return; }
    if (!levels.length) { toast.warning('Please keep at least one approval level.'); return; }
    if (levels.some((l) => !Number(l.approverId))) { toast.warning('Please select an approver for every level.'); return; }
    const ids = levels.map((l) => String(l.approverId));
    if (new Set(ids).size !== ids.length) { toast.warning('The same approver is used more than once.'); return; }
    if (levels.some((l) => !eligible.has(String(l.approverId)))) { toast.warning('Some approvers are not valid for the target OU (marked in red). Please change them.'); return; }
    setSaving(true);
    try {
      const res = await routingService.copy(source.routingId, t, levels);
      toast.success(`Release strategy copied. New Routing ID : ${res.routingId}`);
      onCopied?.({ ...t }, res.routingId);
    } catch (e) { toast.error(e); setSaving(false); }
  };

  const opts = (list) => list;
  return (
    <Modal show onClose={onClose} size="xl" icon="fa-regular fa-copy" title={`Copy Release Strategy · from Routing ID ${source.routingId}`}
      footer={<>
        <button className="btn btn-light" onClick={onClose}>Cancel</button>
        <LoadingButton loading={saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save as new strategy</LoadingButton>
      </>}>
      <div className="alert alert-secondary small py-2">
        <i className="fa-solid fa-lock me-1" />Source (not changed): {source.summary}
      </div>
      <h6 className="text-uppercase small text-body-secondary mb-2">Target combination</h6>
      <div className="row g-3 mb-3">
        <div className="col-12 col-sm-6 col-xl-4"><FormField label="Business" required><SelectInput value={t.businessId} onChange={setHead('businessId')} options={opts(lookups.businesses)} placeholder="SELECT" /></FormField></div>
        <div className="col-12 col-sm-6 col-xl-4"><FormField label="OU" required><SelectInput value={t.ouId} onChange={setHead('ouId')} options={ous} placeholder="SELECT" /></FormField></div>
        <div className="col-12 col-sm-6 col-xl-4"><FormField label="Department" required><SelectInput value={t.prgId} onChange={setHead('prgId')} options={opts(lookups.depts)} placeholder="SELECT" /></FormField></div>
        <div className="col-12 col-sm-6 col-xl-4"><FormField label="Document Type" required><SelectInput value={t.docType} onChange={setHead('docType')} options={opts(lookups.docTypes)} placeholder="SELECT" /></FormField></div>
        <div className="col-12 col-sm-6 col-xl-4"><FormField label="Line"><SelectInput value={t.lineId} onChange={setHead('lineId')} options={lines} placeholder={lines.length ? 'No line' : 'No lines for this OU'} /></FormField></div>
        <div className="col-12 col-sm-6 col-xl-4"><FormField label="Budgeted / Non-Budgeted" required><SelectInput value={t.budget} onChange={setHead('budget')} options={opts(lookups.budgets)} placeholder="SELECT" /></FormField></div>
      </div>
      {sameAsSource && <div className="alert alert-warning small py-2"><i className="fa-solid fa-triangle-exclamation me-1" />The target is the same as the source. Change at least one field.</div>}

      <div className="d-flex justify-content-between align-items-center mb-2">
        <h6 className="text-uppercase small text-body-secondary mb-0">Approval levels (review before saving)</h6>
        <button className="btn btn-sm btn-outline-primary" onClick={() => setLevels((ls) => renumber([...ls, { approverId: '', approver: '', amount: '' }]))}><i className="fa-solid fa-plus me-1" />Add level</button>
      </div>
      <div className="table-responsive">
        <table className="table nfa-table align-middle mb-0">
          <thead><tr><th>Level</th><th>Approver</th><th style={{ width: 180 }}>DoA Limit (Rs. Lacs)</th><th /></tr></thead>
          <tbody>{levels.map((l, i) => {
            const ok = !l.approverId || eligible.has(String(l.approverId));
            const options = ok || !l.approverId ? approvers : [{ value: l.approverId, label: `${l.approver} – not valid for this OU` }, ...approvers];
            return (
              <tr key={i} className={ok ? '' : 'table-danger'}>
                <td><span className="nfa-level">L-{String(l.level).padStart(2, '0')}</span></td>
                <td><SelectInput value={l.approverId} onChange={(v) => setLevel(i, 'approverId', v)} options={options} placeholder="SELECT" invalid={!ok} />
                  {!ok && <div className="small text-danger mt-1">Not an OU / unit approver of the target OU or a universal approver.</div>}</td>
                <td><input className="form-control" inputMode="decimal" value={l.amount} onChange={(e) => setLevel(i, 'amount', sanitizeNumber(e.target.value))} /></td>
                <td className="text-end"><button className="btn btn-sm btn-outline-danger" title="Remove" onClick={() => setLevels((ls) => renumber(ls.filter((_, x) => x !== i)))}><i className="fa-solid fa-xmark" /></button></td>
              </tr>
            );
          })}</tbody>
        </table>
      </div>
    </Modal>
  );
}
