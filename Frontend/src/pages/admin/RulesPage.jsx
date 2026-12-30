import { useCallback, useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import TabNav from '../../components/common/TabNav';
import Modal from '../../components/common/Modal';
import CheckboxList from '../../components/common/CheckboxList';
import PermissionTree, { summarise } from '../../components/admin/PermissionTree';
import RuleAllocations from '../../components/admin/RuleAllocations';
import EmptyState from '../../components/common/EmptyState';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { LoadingBlock } from '../../components/common/Loader';
import { useAuth } from '../../context/AuthContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { lookupService } from '../../services/lookupService';
import { ruleService } from '../../services/ruleService';
import { userMasterService } from '../../services/userMasterService';

// What happens while a built-in rule is inactive (OuAccess and PermissionRules on the server).
const OFF = {
  RULE_01: 'The user types get no menus automatically.',
  RULE_02: 'Approvers open NFA Approval only with an individual, group or custom rule permission.',
  RULE_03: 'The SME button is shown only through a custom rule.',
  RULE_04: 'SME Review opens only with an individual, group or custom rule permission, or when a review is addressed to the user.',
  RULE_05: 'Users see every NFA of their operating units, not only their own.',
  RULE_06: 'Universal approvers see only what other users see (Rules 5 and 7). Admin and Super Users always see everything.',
  RULE_07: 'The operating unit access table is not used. Users see their own NFAs of all units; if Rule 5 is inactive too, everybody sees every NFA.',
  RULE_08: 'Everyone who can open CAPEX NFA can open Custom NFA.',
  RULE_09: 'The Activity Log shows all operating units to everyone who can open it.',
  RULE_10: 'Master Maintenance can be given to users who are not ADMIN, by an individual or group permission.',
  RULE_11: 'Administration screens can be given to any user by an individual or group permission.',
  RULE_12: 'Unit MDM users lose Master Maintenance and Administration, and get no discrepancy report.',
  RULE_13: 'Universal MDM users lose Master Maintenance and Administration, and get no discrepancy report.',
};
// What the selection means in each rule.
const MEANING = {
  CUSTOM: 'The user types and users of this rule can open the selected submenus and see the selected buttons.',
  RULE_01: 'Every user of the selected user types has the selected entries.',
  RULE_02: 'The selected user types, and every approver of a release strategy or an NFA, can open the selected submenus and sees only the selected buttons on the NFA Approval cards. SME Review follows Rule 3.',
  RULE_03: 'Every user with SME Initiator = Yes, and the selected user types, get the selected entries.',
  RULE_04: 'Every user with SME = Yes, and the selected user types, get the selected entries.',
  RULE_05: 'This rule decides which documents are listed, so it can apply only to Find NFA and NFA Register. The Dashboard always follows it.',
  RULE_06: 'This rule decides which documents are listed, so it can apply only to Find NFA and NFA Register. The Dashboard always follows it.',
  RULE_07: 'This rule decides which documents are listed, so it can apply only to Find NFA and NFA Register. The Dashboard always follows it.',
  RULE_08: 'This rule belongs to the Custom NFA page. Its selection is fixed; the rule can be set active or inactive.',
  RULE_09: 'This rule belongs to the Activity Log page. Its selection is fixed; the rule can be set active or inactive.',
  RULE_10: 'Only ADMIN users can open the selected entries. Other users lose them unless a custom rule gives them back.',
  RULE_12: 'MDM users of one operating unit. They open the selected entries, but maintain only users, release strategies and lines of their own unit; other master tables are read-only. They get the HR4U discrepancy report of the unit by mail. Rules and Scheduler apply to all units and are not possible here.',
  RULE_13: 'MDM users of all operating units. They open the selected entries for every unit and get the HR4U discrepancy report of all units by mail.',
  RULE_11: 'Only ADMIN users, and MDM users with Administration access, can open the selected entries. Other users lose them unless a custom rule gives them back.',
};
const MDM_RULES = ['RULE_12', 'RULE_13'];   // only an ADMIN user makes somebody an MDM user
const DECISIONS = [['nfaApproval-approve', 'Approve'], ['nfaApproval-return', 'Return'], ['nfaApproval-reject', 'Reject']];
const STATUS = [{ value: 1, label: 'Active' }, { value: 2, label: 'Inactive' }];

/** Administration → Rules: built-in rules 1-13, custom rules, their user types and users, and Operating Unit access per user. */
export default function RulesPage() {
  useDocumentTitle('Rules');
  const toast = useToast();
  const [tab, setTab] = useState('rules');
  const [users, setUsers] = useState([]);
  useEffect(() => { userMasterService.list().then(setUsers).catch((e) => toast.error(e)); }, [toast]);
  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-scale-balanced" title="Rules" subtitle="Who can open which menu, and for which operating units" breadcrumb={['Administration', 'Rules']} />
      <div className="card nfa-card">
        <TabNav active={tab} onChange={setTab} tabs={[{ key: 'rules', label: 'Rules', icon: 'fa-solid fa-scale-balanced' }, { key: 'users', label: 'Users by rule', icon: 'fa-solid fa-users-viewfinder' }, { key: 'access', label: 'Operating unit access', icon: 'fa-solid fa-building-lock' }]} />
        <div className="card-body">{tab === 'rules' ? <RulesTab users={users} /> : tab === 'users' ? <RuleAllocations /> : <AccessTab users={users} />}</div>
      </div>
    </div>
  );
}

function RulesTab({ users }) {
  const { isAdmin } = useAuth();
  const toast = useToast();
  const confirm = useConfirm();
  const [rules, setRules] = useState(null);
  const [menus, setMenus] = useState([]);
  const [types, setTypes] = useState([]);
  const [editor, setEditor] = useState(null);     // rule being edited + saving
  const [assign, setAssign] = useState(null);     // { rule, ids, loading, saving }

  const load = useCallback(() => ruleService.list().then(setRules).catch((e) => { toast.error(e); setRules([]); }), [toast]);
  useEffect(() => { load(); ruleService.catalog().then((c) => setMenus(c.menus)).catch((e) => toast.error(e)); userMasterService.userTypes().then(setTypes).catch((e) => toast.error(e)); }, [load, toast]);

  const activeUsers = useMemo(() => users.filter((u) => Number(u.active) === 1).map((u) => ({ value: u.userId, label: `${u.name} (${u.userCode}) – ${u.ouName}` })), [users]);

  const save = async () => {
    if (!editor.name.trim()) { toast.warning('Please enter the rule name.'); return; }
    if (editor.itemsEditable && !editor.items.length) { toast.warning('Please select at least one submenu or button.'); return; }
    const before = rules.find((r) => r.id === editor.id);
    if (OFF[editor.code] && Number(editor.active) === 2 && Number(before?.active) === 1
      && !(await confirm({ title: `Set "${editor.name}" to inactive?`, message: OFF[editor.code], confirmText: 'Set inactive' }))) return;
    setEditor((e) => ({ ...e, saving: true }));
    try { await ruleService.save(editor); toast.success('Rule saved.'); setEditor(null); load(); }
    catch (e) { toast.error(e); setEditor((x) => ({ ...x, saving: false })); }
  };
  const openEditor = (r) => setEditor({ ...r, saving: false });
  const remove = async (r) => {
    if (!(await confirm({ title: 'Delete rule', message: `Delete "${r.name}"? Its ${r.users} user(s) lose the access given by this rule.`, confirmText: 'Delete' }))) return;
    try { await ruleService.remove(r.id); toast.success('Rule deleted.'); load(); } catch (e) { toast.error(e); }
  };
  const openAssign = async (rule) => {
    setAssign({ rule, ids: [], loading: true, saving: false });
    try { const list = await ruleService.users(rule.id); setAssign((a) => a && { ...a, ids: list.map((u) => u.userId), loading: false }); }
    catch (e) { toast.error(e); setAssign(null); }
  };
  const saveAssign = async () => {
    setAssign((a) => ({ ...a, saving: true }));
    try {
      const denied = await ruleService.saveUsers(assign.rule.id, assign.ids);
      if (denied?.length) toast.warning(`Saved. These users have an individual "Deny" that overrides the rule: ${denied.join(', ')}.`);
      else toast.success('Users of the rule saved.');
      setAssign(null); load();
    } catch (e) { toast.error(e); setAssign((a) => ({ ...a, saving: false })); }
  };

  if (!rules) return <LoadingBlock rows={6} />;
  const typeName = (c) => types.find((t) => Number(t.value) === Number(c))?.label || `Type ${c}`;
  const table = (list, custom) => (
    <div className="table-responsive">
      <table className="table nfa-table align-middle mb-0">
        <thead><tr><th>Rule</th><th>Menus and buttons</th><th>Given to</th><th>Status</th><th /></tr></thead>
        <tbody>
          {list.map((r) => (
            <tr key={r.id}>
              <td data-label="Rule"><div className="fw-semibold">{custom ? r.name : `Rule ${Number(r.code.slice(-2))} – ${r.name}`}</div><div className="small text-body-secondary">{r.description}</div></td>
              <td data-label="Menus and buttons"><div className="nfa-rule-items">{summarise(menus, r.items).map((t) => <span key={t} className="badge text-bg-light border">{t}</span>)}</div></td>
              <td data-label="Given to">{!r.assignable ? <span className="small text-body-secondary">All users</span>
                : <div className="nfa-rule-items">{(r.userTypes || []).map((c) => <span key={c} className="tag tag-accent">{typeName(c)}</span>)}{r.users > 0 && <span className="tag">{r.users} user{r.users === 1 ? '' : 's'}</span>}
                  {!(r.userTypes || []).length && !r.users && <span className="small text-body-secondary">{['RULE_02', 'RULE_03', 'RULE_04'].includes(r.code) ? 'By role or flag' : 'Nobody'}</span>}</div>}</td>
              <td data-label="Status">{Number(r.active) === 1 ? <span className="badge text-bg-success">Active</span> : <span className="badge text-bg-secondary">Inactive</span>}</td>
              <td className="text-end text-nowrap">
                {r.assignable && (isAdmin || !MDM_RULES.includes(r.code)) && <button type="button" className="btn btn-sm btn-outline-secondary me-1" onClick={() => openAssign(r)}><i className="fa-solid fa-users me-1" />Users ({r.users})</button>}
                {(!r.locked || isAdmin) && <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => openEditor(r)} aria-label={`Edit ${r.name}`} title="Edit"><i className="fa-regular fa-pen-to-square" /></button>}
                {custom && <button type="button" className="btn btn-sm btn-outline-danger ms-1" onClick={() => remove(r)} aria-label={`Delete ${r.name}`} title="Delete"><i className="fa-solid fa-trash" /></button>}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
  const custom = rules.filter((r) => r.type === 'CUSTOM');
  const e = editor;
  const targets = e ? e.items.map((i) => i.target) : [];
  const setTargets = (list) => setEditor((x) => ({ ...x, items: list.map((target) => ({ component: 'SUBMENU', target })) }));
  // Why an entry cannot be changed in the rule that is being edited.
  const blocked = (i) => {
    if (!e.itemsEditable) return 'Fixed for this rule';
    if (e.selectable && !e.selectable.includes(i.target)) return 'This rule has no effect on this entry';
    if (e.code === 'RULE_02' && i.target === 'nfaApproval-sme') return 'SME Review follows Rule 3 (SME Initiator)';
    return i.protected && !isAdmin ? 'Only an ADMIN user can select Administration and Master Maintenance' : '';
  };
  const missing = e?.code === 'RULE_02' && Number(e.active) === 1 && targets.some((t) => t.startsWith('nfaApproval-')) ? DECISIONS.filter(([t]) => !targets.includes(t)).map(([, l]) => l) : [];
  const noButton = e?.code === 'RULE_02' && !targets.some((t) => t.startsWith('nfaApproval-'));

  return (
    <>
      <div className="d-flex align-items-center mb-2">
        <h6 className="mb-0">Custom rules</h6>
        <button type="button" className="btn btn-sm btn-primary ms-auto" onClick={() => setEditor({ name: '', description: '', active: 1, items: [], userTypes: [], assignable: true, itemsEditable: true, type: 'CUSTOM', saving: false })}><i className="fa-solid fa-plus me-1" />New rule</button>
      </div>
      {custom.length ? table(custom, true) : <EmptyState icon="fa-solid fa-scale-balanced" title="No custom rules" message="Create a rule to give menus, submenus or NFA Approval buttons to user types or selected users." />}
      <h6 className="mt-4 mb-1">Built-in rules</h6>
      <p className="small text-body-secondary mb-2">Every rule can be edited and set active or inactive.{isAdmin ? '' : ' Rules 5 to 13 can be changed by an ADMIN user only.'}</p>
      {table(rules.filter((r) => r.type !== 'CUSTOM'), false)}

      <Modal show={!!e} onClose={() => setEditor(null)} size="xl" icon="fa-solid fa-scale-balanced" title={e && (e.id ? `Edit rule · ${e.name}` : 'New rule')}
        footer={e && <><button type="button" className="btn btn-light" onClick={() => setEditor(null)}>Close</button><LoadingButton loading={e.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton></>}>
        {e && (
          <>
            <div className="row g-3 mb-3">
              <div className="col-12 col-md-8"><FormField label="Name" required htmlFor="rule-name"><input id="rule-name" className="form-control" maxLength={100} value={e.name} onChange={(x) => setEditor((y) => ({ ...y, name: x.target.value }))} /></FormField></div>
              <div className="col-12 col-md-4"><FormField label="Status" htmlFor="rule-active"><SelectInput id="rule-active" value={e.active} onChange={(v) => setEditor((y) => ({ ...y, active: Number(v) || 1 }))} options={STATUS} /></FormField></div>
              <div className="col-12"><FormField label="Description" htmlFor="rule-desc"><input id="rule-desc" className="form-control" maxLength={500} value={e.description} onChange={(x) => setEditor((y) => ({ ...y, description: x.target.value }))} /></FormField></div>
            </div>
            {OFF[e.code] && Number(e.active) === 2 && <div className="alert alert-warning small py-2"><i className="fa-solid fa-triangle-exclamation me-1" />While this rule is inactive: {OFF[e.code]}</div>}
            {e.assignable && (
              <fieldset className="mb-3" disabled={!isAdmin && e.items.some((i) => i.protected)}>
                <legend className="h6 mb-1">User types</legend>
                <div className="d-flex flex-wrap gap-4">
                  {types.map((t) => {
                    const on = (e.userTypes || []).map(Number).includes(Number(t.value));
                    return (
                      <div className="form-check" key={t.value}>
                        <input id={`rt-${t.value}`} type="checkbox" className="form-check-input" checked={on}
                          onChange={() => setEditor((y) => ({ ...y, userTypes: on ? y.userTypes.filter((c) => Number(c) !== Number(t.value)) : [...(y.userTypes || []), Number(t.value)] }))} />
                        <label className="form-check-label" htmlFor={`rt-${t.value}`}>{t.label}</label>
                      </div>
                    );
                  })}
                </div>
                <p className="small text-body-secondary mb-0 mt-1">{MDM_RULES.includes(e.code) ? 'Attention: every user of a selected type becomes an MDM user. ' : ''}Every user of a selected type has the rule at once, also users who come from HR4U later. For single users: button Users in the list, or the Authorisation screen.</p>
              </fieldset>
            )}
            <h6 className="mb-1">Menus, submenus and buttons</h6>
            <p className="small text-body-secondary mb-2">{MEANING[e.type === 'CUSTOM' ? 'CUSTOM' : e.code]}{isAdmin || !e.itemsEditable || e.selectable ? '' : ' Administration and Master Maintenance can be selected by an ADMIN user only.'}</p>
            {missing.length > 0 && <div className="alert alert-warning small py-2"><i className="fa-solid fa-triangle-exclamation me-1" />Approvers will not be able to {missing.map((x) => x.toLowerCase()).join(' or ')} an NFA, unless an individual, group or custom rule permission gives them the button.</div>}
            {noButton && <div className="alert alert-info small py-2"><i className="fa-solid fa-circle-info me-1" />No button is selected: approvers keep all buttons.</div>}
            <PermissionTree menus={menus} value={targets} onChange={setTargets} blocked={blocked} />
          </>
        )}
      </Modal>

      <Modal show={!!assign} onClose={() => setAssign(null)} size="lg" icon="fa-solid fa-users" title={assign && `Users · ${assign.rule.name}`}
        footer={assign && <><button type="button" className="btn btn-light" onClick={() => setAssign(null)}>Close</button><LoadingButton loading={assign.saving} disabled={assign.loading} icon="fa-regular fa-floppy-disk" onClick={saveAssign}>Save</LoadingButton></>}>
        {assign && (assign.loading ? <LoadingBlock rows={4} /> : <CheckboxList options={activeUsers} value={assign.ids} onChange={(ids) => setAssign((a) => ({ ...a, ids }))} height={360} placeholder="No users available" />)}
      </Modal>
    </>
  );
}

const COLS = [['dashboard', 'Dashboard'], ['findNfa', 'Find NFA'], ['report', 'Report'], ['activityLog', 'Activity Log']];
const NEW_ENTRY = { scope: 1, dashboard: 1, findNfa: 1, report: 1, activityLog: 1, adminAccess: 2, active: 1 };

function AccessTab({ users }) {
  const { isAdmin } = useAuth();
  const toast = useToast();
  const [search, setSearch] = useState('');
  const [ous, setOus] = useState([]);
  const [access, setAccess] = useState(null);     // UserAccessDto + loading / saving
  useEffect(() => { lookupService.operatingUnits().then(setOus).catch((e) => toast.error(e)); }, [toast]);

  const matches = useMemo(() => {
    const t = search.trim().toLowerCase();
    return t.length < 2 ? [] : users.filter((u) => [u.name, u.email, u.userName, String(u.userCode ?? '')].some((v) => String(v || '').toLowerCase().includes(t))).slice(0, 20);
  }, [search, users]);
  const open = async (u) => {
    setSearch(''); setAccess({ userId: u.userId, name: u.name, loading: true, entries: [] });
    try { setAccess(await ruleService.access(u.userId)); } catch (e) { toast.error(e); setAccess(null); }
  };
  const setEntry = (ouId, k, v) => setAccess((a) => ({ ...a, entries: a.entries.map((e) => (e.ouId === ouId ? { ...e, [k]: v } : e)) }));
  const add = (ouId) => { if (ouId) setAccess((a) => ({ ...a, entries: [...a.entries, { ...NEW_ENTRY, ouId: Number(ouId), ouName: ous.find((o) => String(o.value) === String(ouId))?.label }] })); };
  const save = async () => {
    setAccess((a) => ({ ...a, saving: true }));
    try { setAccess(await ruleService.saveAccess(access.userId, access.entries)); toast.success(`Operating unit access of ${access.name} saved.`); }
    catch (e) { toast.error(e); setAccess((a) => ({ ...a, saving: false })); }
  };
  const box = (e, k, label, disabled) => <input type="checkbox" className="form-check-input" checked={Number(e[k]) === 1} disabled={disabled} onChange={(x) => setEntry(e.ouId, k, x.target.checked ? 1 : 2)} aria-label={`${label} – ${e.ouName}`} />;

  return (
    <>
      <FormField label="User" htmlFor="acc-user" help="Type a name, e-mail or employee code"><input id="acc-user" className="form-control" value={search} onChange={(e) => setSearch(e.target.value)} autoComplete="off" /></FormField>
      {search.trim().length >= 2 && (
        <div className="list-group mt-2" style={{ maxHeight: 260, overflowY: 'auto' }}>
          {matches.length === 0 ? <div className="small text-body-secondary p-2">No users match that search.</div>
            : matches.map((u) => <button type="button" key={u.userId} className="list-group-item list-group-item-action" onClick={() => open(u)}><span className="fw-semibold">{u.name}</span> <span className="text-body-secondary">· {u.userCode} · {u.ouName}</span></button>)}
        </div>
      )}
      {!access ? <EmptyState icon="fa-solid fa-building-lock" title="Select a user" message="The operating units the user may see in Dashboard, Find NFA and the reports are shown here." />
        : access.loading ? <LoadingBlock rows={4} /> : (
          <div className="mt-3">
            <div className="d-flex flex-wrap align-items-center gap-2 mb-2">
              <h6 className="mb-0">{access.name}{access.unitName ? <span className="text-body-secondary fw-normal"> · {access.unitName}</span> : null}</h6>
              <LoadingButton className="btn btn-sm btn-primary ms-auto" loading={access.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton>
            </div>
            {access.allUnits && <div className="alert alert-info small py-2">Admin, Super Users and universal approvers (Rule 6) see all operating units. The entries below apply when that role ends.</div>}
            <div className="table-responsive">
              <table className="table nfa-table nfa-access-table mb-2">
                <thead><tr><th>Operating unit</th><th style={{ minWidth: 210 }}>Documents</th>{COLS.map(([k, l]) => <th key={k}>{l}</th>)}<th title="Rule 11: only for members of the MDM group">Administration</th><th>Active</th><th /></tr></thead>
                <tbody>
                  {access.entries.map((e) => (
                    <tr key={e.ouId}>
                      <td data-label="Operating unit" className="fw-semibold">{e.ouName}</td>
                      <td data-label="Documents"><select className="form-select form-select-sm" value={e.scope} onChange={(x) => setEntry(e.ouId, 'scope', Number(x.target.value))} aria-label={`Documents – ${e.ouName}`}><option value={1}>Own documents</option><option value={2}>All of the unit</option></select></td>
                      {COLS.map(([k, l]) => <td key={k} data-label={l}>{box(e, k, l)}</td>)}
                      <td data-label="Administration">{box(e, 'adminAccess', 'Administration', !isAdmin || (!access.mdm && Number(e.adminAccess) !== 1))}</td>
                      <td data-label="Active">{box(e, 'active', 'Active')}</td>
                      <td><button type="button" className="btn btn-sm btn-outline-danger" title="Remove" aria-label={`Remove ${e.ouName}`} onClick={() => setAccess((a) => ({ ...a, entries: a.entries.filter((x) => x.ouId !== e.ouId) }))}><i className="fa-solid fa-trash" /></button></td>
                    </tr>
                  ))}
                  {access.entries.length === 0 && <tr><td colSpan={9} className="text-body-secondary">No operating unit assigned: the user sees no documents in Dashboard, Find NFA and the reports.</td></tr>}
                </tbody>
              </table>
            </div>
            <div style={{ maxWidth: 320 }}><SelectInput value="" onChange={add} options={ous.filter((o) => !access.entries.some((e) => String(e.ouId) === String(o.value)))} placeholder="Add an operating unit…" /></div>
            <p className="small text-body-secondary mt-3 mb-0"><strong>Own documents</strong>: created by the user, or with the user as approver or reviewer. <strong>All of the unit</strong>: every document of the operating unit.{access.mdm ? '' : ' Administration can be given only to members of the MDM group.'}</p>
          </div>
        )}
    </>
  );
}
