import { Fragment, useCallback, useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import LoadingButton from '../../components/common/LoadingButton';
import { LoadingBlock } from '../../components/common/Loader';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { userMasterService } from '../../services/userMasterService';

const FLAGS = [
  ['smeInitiator', 'SME Initiator'], ['smeFlag', 'SME'],
  ['unitUniversalApprover', 'Unit Universal Approver'], ['universalApprover', 'Universal Approver'],
];

/**
 * Authorisation (Administration) — search a user by name / e-mail / code, then grant or withdraw access
 * against Master Menu / Sub Menu & Forms and the approver flags. Same engine as Edit User's Authorisations,
 * as a dedicated searchable screen. 0 = inherit from groups, 1 = grant, 2 = deny.
 */
export default function AuthorisationPage() {
  useDocumentTitle('Authorisation');
  const toast = useToast();

  const [users, setUsers] = useState({ loading: true, list: [] });
  const [search, setSearch] = useState('');
  const [auth, setAuth] = useState(null); // { user, rows, flags, loading, saving }

  useEffect(() => {
    userMasterService.list()
      .then((list) => setUsers({ loading: false, list: Array.isArray(list) ? list : [] }))
      .catch((e) => { toast.error(e); setUsers({ loading: false, list: [] }); });
  }, [toast]);

  const matches = useMemo(() => {
    const t = search.trim().toLowerCase();
    if (!t) return [];
    return users.list.filter((u) =>
      [u.name, u.email, u.userName, String(u.userCode ?? '')].some((v) => String(v || '').toLowerCase().includes(t))
    ).slice(0, 30);
  }, [search, users.list]);

  const openAuth = useCallback(async (user) => {
    if (Number(user.active) !== 1) { toast.warning('Authorisation is not available for inactive users. Set the user to Active first.'); return; }
    setAuth({ user, rows: [], flags: null, loading: true, saving: false });
    try {
      const [list, flags] = await Promise.all([
        userMasterService.authorisations(user.userId),
        userMasterService.approverFlags(user.userId).catch(() => null),
      ]);
      if (!list.length) toast.error('Menus not found or not yet registered. Please contact your administrator.');
      setAuth({ user, rows: list, flags, loading: false, saving: false });
    } catch (e) { toast.error(e); setAuth(null); }
  }, [toast]);

  const setIndividual = (form, value) => setAuth((a) => ({ ...a, rows: a.rows.map((r) => (r.form === form ? { ...r, individual: Number(value) } : r)) }));
  const setFlag = (key, value) => setAuth((a) => ({ ...a, flags: { ...a.flags, [key]: Number(value) } }));

  const effectiveOf = (r) => {
    if (r.reason === 'Group restricted (not a member)' || r.reason === 'User inactive') return { on: false, why: r.reason };
    if (r.reason === 'Administrator') return { on: true, why: 'Administrator' };
    if (Number(r.individual) === 2) return { on: false, why: 'Individually denied' };
    if (Number(r.individual) === 1) return { on: true, why: 'Individually granted' };
    return r.fromGroups?.length ? { on: true, why: `From group: ${r.fromGroups.join(', ')}` } : { on: false, why: 'No access' };
  };

  const saveAuth = async () => {
    setAuth((a) => ({ ...a, saving: true }));
    try {
      const [saved, savedFlags] = await Promise.all([
        userMasterService.saveAuthorisations(auth.user.userId, auth.rows),
        auth.flags ? userMasterService.saveApproverFlags(auth.user.userId, auth.flags).catch(() => auth.flags) : Promise.resolve(null),
      ]);
      setAuth((a) => (a ? { ...a, rows: Array.isArray(saved) && saved.length ? saved : a.rows, flags: savedFlags || a.flags, saving: false } : a));
      toast.success(`Authorisations saved for ${auth.user.name}.`);
    } catch (e) { toast.error(e); setAuth((a) => ({ ...a, saving: false })); }
  };

  // Group the per-form rows under their menu label (Master Menu → Sub Menu & Forms).
  const grouped = useMemo(() => {
    const m = new Map();
    (auth?.rows || []).forEach((r) => { const k = r.menu || 'Other'; if (!m.has(k)) m.set(k, []); m.get(k).push(r); });
    return [...m.entries()];
  }, [auth?.rows]);

  return (
    <div className="container-fluid py-3">
      <PageHeader title="Authorisation" icon="fa-solid fa-key"
        subtitle="Search a user, then grant or withdraw access against Master Menu / Sub Menu & Forms and approver flags." />

      <div className="nfa-card p-3 mb-3">
        <label className="form-label small fw-semibold">Search user (name, e-mail or code)</label>
        <input type="text" className="form-control" placeholder="Start typing a name, e-mail or employee code…"
          value={search} onChange={(e) => setSearch(e.target.value)} autoFocus />
        {users.loading ? <div className="small text-body-secondary mt-2">Loading users…</div> : search.trim() && (
          <div className="list-group mt-2" style={{ maxHeight: 260, overflowY: 'auto' }}>
            {matches.length === 0 ? <div className="small text-body-secondary p-2">No active users match that search.</div>
              : matches.map((u) => (
                <button type="button" key={u.userId} className={`list-group-item list-group-item-action d-flex justify-content-between align-items-center ${auth?.user.userId === u.userId ? 'active' : ''}`}
                  onClick={() => openAuth(u)}>
                  <span><span className="fw-semibold">{u.name}</span>{u.userCode ? <span className="text-body-secondary"> · {u.userCode}</span> : null}
                    {u.email ? <span className="text-body-secondary"> · {u.email}</span> : null}</span>
                  {Number(u.active) !== 1 && <span className="badge text-bg-secondary">Inactive</span>}
                </button>
              ))}
          </div>
        )}
      </div>

      {auth && (
        <div className="nfa-card p-3">
          <div className="d-flex justify-content-between align-items-center mb-3">
            <h5 className="mb-0"><i className="fa-solid fa-user me-2" />{auth.user.name}</h5>
            <div className="d-flex gap-2">
              <button className="btn btn-light btn-sm" disabled={auth.loading} onClick={() => setAuth((a) => ({ ...a, rows: a.rows.map((r) => ({ ...r, individual: 0 })) }))}>
                <i className="fa-solid fa-rotate-left me-1" />All to inherit</button>
              <LoadingButton loading={auth.saving} icon="fa-regular fa-floppy-disk" onClick={saveAuth} disabled={auth.loading}>Save</LoadingButton>
            </div>
          </div>

          {auth.loading ? <LoadingBlock rows={6} /> : (
            <>
              {auth.flags && (
                <div className="border rounded p-3 mb-3">
                  <div className="fw-semibold mb-2"><i className="fa-solid fa-user-shield me-1" />Approver flags</div>
                  <div className="row g-2">
                    {FLAGS.map(([key, label]) => (
                      <div className="col-sm-6 col-lg-3" key={key}>
                        <label className="form-label small mb-1">{label}</label>
                        <select className="form-select form-select-sm" value={auth.flags[key]} onChange={(e) => setFlag(key, e.target.value)} aria-label={label}>
                          <option value={1}>Yes</option>
                          <option value={2}>No</option>
                        </select>
                      </div>
                    ))}
                  </div>
                </div>
              )}

              <div className="table-responsive">
                <table className="table nfa-table align-middle mb-0">
                  <thead><tr><th>Master Menu / Sub Menu &amp; Form</th><th>From groups</th><th style={{ minWidth: 190 }}>Individual setting</th><th>Result</th></tr></thead>
                  <tbody>
                    {grouped.map(([menu, rows]) => (
                      <Fragment key={`g-${menu}`}>
                        <tr className="table-light"><td colSpan={4} className="fw-semibold"><i className="fa-solid fa-bars me-2" />{menu}</td></tr>
                        {rows.map((r) => {
                          const eff = effectiveOf(r);
                          return (
                            <tr key={r.form}>
                              <td data-label="Form"><span className="ms-3">{r.form}</span>
                                {r.restrictedTo && <span className="badge text-bg-warning ms-2">Only {r.restrictedTo} members</span>}</td>
                              <td data-label="From groups" className="small">{r.fromGroups?.length ? r.fromGroups.join(', ') : <span className="text-body-secondary">-</span>}</td>
                              <td data-label="Individual setting">
                                <select className="form-select form-select-sm" value={r.individual} onChange={(e) => setIndividual(r.form, e.target.value)} aria-label={`Individual setting for ${r.form}`}>
                                  <option value={0}>Inherit from groups</option>
                                  <option value={1}>Grant</option>
                                  <option value={2}>Deny (overrides groups)</option>
                                </select>
                              </td>
                              <td data-label="Result">
                                {eff.on ? <span className="nfa-status nfa-status-success"><i className="fa-solid fa-check" />Access</span>
                                  : <span className="nfa-status nfa-status-danger"><i className="fa-solid fa-xmark" />No access</span>}
                                <div className="small text-body-secondary mt-1">{eff.why}</div>
                              </td>
                            </tr>
                          );
                        })}
                      </Fragment>
                    ))}
                  </tbody>
                </table>
                <p className="small text-body-secondary mt-2 mb-0"><i className="fa-solid fa-circle-info me-1" />
                  Order applied: user must be Active → group-only screens need membership → an individual <strong>Deny</strong> overrides every group → an individual Grant or any group grants access.</p>
              </div>
            </>
          )}
        </div>
      )}
    </div>
  );
}
