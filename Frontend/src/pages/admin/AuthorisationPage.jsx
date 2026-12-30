import { useCallback, useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import LoadingButton from '../../components/common/LoadingButton';
import { LoadingBlock } from '../../components/common/Loader';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { userMasterService } from '../../services/userMasterService';
import AuthorisationTable from '../../components/admin/AuthorisationTable';
import { AppliedRulesCard, UserFlagsCard } from '../../components/admin/UserRights';
import { keepIndividual } from '../../utils/access';

/**
 * Authorisation (Administration) — search a user by name / e-mail / code, then grant or withdraw access
 * per menu, submenu and button of NFA Approval, change the applied rules, the user type and the approver flags. Same engine as Edit User's Authorisations,
 * as a dedicated searchable screen. 0 = inherit from groups, 1 = grant, 2 = deny.
 */
export default function AuthorisationPage() {
  useDocumentTitle('Authorisation');
  const toast = useToast();

  const [users, setUsers] = useState({ loading: true, list: [] });
  const [search, setSearch] = useState('');
  const [auth, setAuth] = useState(null); // { user, rows, flags, loading, saving, version }
  const [types, setTypes] = useState([]);

  useEffect(() => {
    userMasterService.list()
      .then((list) => setUsers({ loading: false, list: Array.isArray(list) ? list : [] }))
      .catch((e) => { toast.error(e); setUsers({ loading: false, list: [] }); });
    userMasterService.userTypes().then(setTypes).catch((e) => toast.error(e));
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

  const setIndividual = (forms, value) => setAuth((a) => ({ ...a, rows: a.rows.map((r) => (forms.includes(r.form) ? { ...r, individual: value } : r)) }));
  const setFlag = (key, value) => setAuth((a) => ({ ...a, flags: { ...a.flags, [key]: Number(value) } }));
  // A rule was added or removed: read the result again and keep the settings that are not saved yet.
  const refresh = () => userMasterService.authorisations(auth.user.userId).then((list) => setAuth((a) => (a?.user.userId === auth.user.userId ? { ...a, rows: keepIndividual(list, a.rows) } : a))).catch((e) => toast.error(e));

  const saveAuth = async () => {
    setAuth((a) => ({ ...a, saving: true }));
    try {
      // User type and flags first: Rules 1 to 4 and 6 follow them, so the authorisations read back afterwards show the new result.
      const savedFlags = auth.flags ? await userMasterService.saveApproverFlags(auth.user.userId, auth.flags) : null;
      const saved = await userMasterService.saveAuthorisations(auth.user.userId, auth.rows);
      setAuth((a) => (a ? { ...a, rows: Array.isArray(saved) && saved.length ? saved : a.rows, flags: savedFlags || a.flags, saving: false, version: (a.version || 0) + 1 } : a));
      toast.success(`Authorisations saved for ${auth.user.name}.`);
    } catch (e) { toast.error(e); setAuth((a) => ({ ...a, saving: false })); }
  };

  return (
    <div className="container-fluid py-3">
      <PageHeader title="Authorisation" icon="fa-solid fa-key"
        subtitle="Search a user, then grant or withdraw access per menu, submenu and NFA Approval button, and set the user type, the rules and the approver flags." />

      <div className="nfa-card p-3 mb-3">
        <label className="form-label small fw-semibold">Search user (name, e-mail or code)</label>
        <input type="text" className="form-control" placeholder="Start typing a name, e-mail or employee code…"
          value={search} onChange={(e) => setSearch(e.target.value)} autoFocus />
        {users.loading ? <div className="small text-body-secondary mt-2">Loading users…</div> : search.trim() && (
          <div className="list-group mt-2" style={{ maxHeight: 260, overflowY: 'auto' }}>
            {matches.length === 0 ? <div className="small text-body-secondary p-2">No active users match that search.</div>
              : matches.map((u) => (
                <button type="button" key={u.userId} className={`list-group-item list-group-item-action d-flex justify-content-between align-items-center ${auth?.user.userId === u.userId ? 'fw-semibold bg-body-secondary' : ''}`}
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
              {auth.flags && <UserFlagsCard flags={auth.flags} types={types} onChange={setFlag} />}
              <AppliedRulesCard key={auth.user.userId} userId={auth.user.userId} version={auth.version} onChanged={refresh} />
              <AuthorisationTable key={`t${auth.user.userId}`} rows={auth.rows} onChange={setIndividual} />
            </>
          )}
        </div>
      )}
    </div>
  );
}
