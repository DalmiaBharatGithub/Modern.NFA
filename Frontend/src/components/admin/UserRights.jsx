import { useCallback, useEffect, useState } from 'react';
import { LoadingBlock } from '../common/Loader';
import LoadingButton from '../common/LoadingButton';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { userMasterService } from '../../services/userMasterService';

const FLAGS = [
  ['smeInitiator', 'SME Initiator'], ['smeFlag', 'SME'],
  ['unitUniversalApprover', 'Unit Universal Approver'], ['universalApprover', 'Universal Approver'],
];

/** User type, Super User and approver flags of one user. onChange(key, number); types: [{ value, label }] of the active user types. */
export function UserFlagsCard({ flags, types, onChange }) {
  const { isAdmin } = useAuth();
  const known = types.some((t) => Number(t.value) === Number(flags.userType));
  const superUser = Number(flags.superUser) === 1;
  return (
    <div className="border rounded p-3 mb-3">
      <div className="fw-semibold mb-2"><i className="fa-solid fa-user-shield me-1" />User type and approver flags</div>
      <div className="row g-2">
        <div className="col-sm-6 col-lg-2">
          <label className="form-label small mb-1" htmlFor="uf-type">User Type</label>
          <select id="uf-type" className="form-select form-select-sm" value={flags.userType ?? ''} onChange={(e) => onChange('userType', e.target.value)}>
            {!known && <option value={flags.userType ?? ''}>{flags.userType ? `Type ${flags.userType} (inactive)` : 'Not set'}</option>}
            {types.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
          </select>
        </div>
        <div className="col-sm-6 col-lg-2">
          <label className="form-label small mb-1" htmlFor="uf-super">Super User (Admin)</label>
          <select id="uf-super" className="form-select form-select-sm" value={flags.superUser ?? 2} disabled={!isAdmin} title={isAdmin ? undefined : 'Only an ADMIN user can change it'} onChange={(e) => onChange('superUser', e.target.value)}>
            <option value={1}>Yes</option>
            <option value={2}>No</option>
          </select>
        </div>
        {FLAGS.map(([key, label]) => (
          <div className="col-sm-6 col-lg-2" key={key}>
            <label className="form-label small mb-1 text-nowrap" htmlFor={`uf-${key}`}>{label}</label>
            <select id={`uf-${key}`} className="form-select form-select-sm" value={flags[key]} onChange={(e) => onChange(key, e.target.value)}>
              <option value={1}>Yes</option>
              <option value={2}>No</option>
            </select>
          </div>
        ))}
      </div>
      {superUser && <p className="small text-body-secondary mt-2 mb-0"><i className="fa-solid fa-circle-info me-1" />A Super User has every menu, button and operating unit, like an Admin. The user type stays as it is.</p>}
    </div>
  );
}

/**
 * Rules that apply to the user, with their origin. Rules of the user type can be taken away from this user, other rules can be added; each change is saved at once.
 * version: change it to read the rules again (after the user type or a flag was saved). onChanged(): the permissions below have changed.
 */
export function AppliedRulesCard({ userId, version = 0, onChanged }) {
  const toast = useToast();
  const [rules, setRules] = useState(null);
  const [pick, setPick] = useState('');
  const [busy, setBusy] = useState(0);
  const load = useCallback(() => userMasterService.rules(userId).then(setRules).catch((e) => { toast.error(e); setRules([]); }), [userId, toast]);
  useEffect(() => { load(); }, [load, version]);

  const set = async (id, applied) => {
    setBusy(id);
    try { setRules(await userMasterService.setRule(userId, id, applied)); setPick(''); toast.success(applied ? 'Rule added.' : 'Rule removed.'); onChanged?.(); }
    catch (e) { toast.error(e); } finally { setBusy(0); }
  };

  const everybody = (rules || []).filter((r) => r.source === 'All users');
  const applied = (rules || []).filter((r) => r.applied && r.source !== 'All users');
  const free = (rules || []).filter((r) => !r.applied);
  const no = (r) => (r.type === 'SYSTEM' ? `Rule ${Number(r.code.slice(-2))} – ${r.name}` : r.name);
  return (
    <div className="border rounded p-3 mb-3">
      <div className="d-flex flex-wrap align-items-center gap-2 mb-2">
        <div className="fw-semibold"><i className="fa-solid fa-scale-balanced me-1" />Applied rules</div>
        {rules && <span className="badge text-bg-light border">{applied.length}</span>}
        {free.length > 0 && (
          <div className="d-flex gap-2 ms-auto">
            <select className="form-select form-select-sm" style={{ minWidth: 220 }} value={pick} onChange={(e) => setPick(e.target.value)} aria-label="Rule to add">
              <option value="">Add a rule…</option>
              {free.map((r) => <option key={r.id} value={r.id}>{no(r)}</option>)}
            </select>
            <LoadingButton className="btn btn-sm btn-primary text-nowrap" loading={busy === Number(pick) && !!pick} disabled={!pick || !!busy} icon="fa-solid fa-plus" onClick={() => set(Number(pick), true)}>Add</LoadingButton>
          </div>
        )}
      </div>
      {!rules ? <LoadingBlock rows={2} /> : (
        <>
          {applied.length === 0 && <p className="small text-body-secondary mb-2">No rule applies to this user apart from the rules for everybody.</p>}
          <ul className="list-group list-group-flush">
            {applied.map((r) => (
              <li key={r.id} className="list-group-item px-0 py-2 d-flex align-items-center gap-3">
                <div className="flex-grow-1"><div className="fw-semibold">{no(r)}</div><div className="small text-body-secondary">{r.description}</div></div>
                <span className="tag tag-accent" title={r.note || 'Origin of the rule'}>{r.source}</span>
                {r.canChange
                  ? <LoadingButton className="btn btn-sm btn-outline-danger text-nowrap" loading={busy === r.id} disabled={!!busy} icon="fa-solid fa-xmark" onClick={() => set(r.id, false)}>Remove</LoadingButton>
                  : <span className="small text-body-secondary text-end" style={{ maxWidth: 210 }}>{r.note}</span>}
              </li>
            ))}
          </ul>
          {free.filter((r) => r.note).map((r) => <p key={r.id} className="small text-body-secondary mb-0 mt-1"><i className="fa-solid fa-ban me-1" />{no(r)}: {r.note}.</p>)}
          {everybody.length > 0 && <p className="small text-body-secondary mb-0 mt-2"><i className="fa-solid fa-circle-info me-1" />For all users: {everybody.map(no).join('; ')}.</p>}
        </>
      )}
    </div>
  );
}
