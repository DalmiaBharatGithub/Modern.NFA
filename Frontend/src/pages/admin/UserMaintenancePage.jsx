import { useEffect, useMemo, useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import Modal from '../../components/common/Modal';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import ActiveChip from '../../components/common/ActiveChip';
import { LoadingBlock } from '../../components/common/Loader';
import MasterReviewModal from './MasterReviewModal';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { userMasterService } from '../../services/userMasterService';
import AuthorisationTable from '../../components/admin/AuthorisationTable';
import { AppliedRulesCard, UserFlagsCard } from '../../components/admin/UserRights';
import { useAuth } from '../../context/AuthContext';
import { ROUTES } from '../../routes/routePaths';
import { keepIndividual } from '../../utils/access';
import { lookupService } from '../../services/lookupService';
import { validateUserMaster, sanitizeInteger } from '../../utils/validators';
import { formatDateTime } from '../../utils/formatters';

// Flags are stored as 1 = Yes / Active and 2 = No / Inactive
const YES_NO_SELECT = [{ value: 1, label: 'Yes' }, { value: 2, label: 'No' }];
const STATUS = [{ value: 1, label: 'Active' }, { value: 2, label: 'Inactive' }];
/** Users with a value that is really missing in a master table (information-only rows do not count). */
const mustCorrect = (review) => (review?.rows || []).filter((r) => r.mismatches.some((m) => m.blocking)).length;
const EMPTY_FILTER = { businessId: '', ouId: '', prgId: '', lineId: '', userType: '', status: '' };
const EMPTY = {
  userId: '', userCode: '', userName: '', name: '', email: '', businessId: '', ouId: '', prgId: '', designation: '', lineId: '', groupIds: [], releaseStrategyId: '',
  smeInitiator: 2, smeFlag: 2, unitUniversalApprover: 2, universalApprover: 2, active: 1, userType: '', superUser: 2,
  createdOn: '', createdBy: '', changedOn: '', changedBy: '',
};

/** Replaces mentuser.aspx – user master maintenance & screen authorisation. */
export default function UserMaintenancePage({ perms = {} }) {
  useDocumentTitle('User Maintenance');
  const toast = useToast();
  const { isAdmin } = useAuth();
  const navigate = useNavigate();
  const { state } = useLocation();
  const [rows, setRows] = useState({ loading: true, data: [] });
  const [lk, setLk] = useState({ businesses: [], ous: [], depts: [], types: [], designations: [] });
  const [filterOus, setFilterOus] = useState([]);
  const [filter, setFilter] = useState(EMPTY_FILTER);
  const [editor, setEditor] = useState(null); // { mode: 'new'|'edit', form, saving }
  const [auth, setAuth] = useState(null);     // { user, rows, flags, loading, saving, version }
  const [ouLines, setOuLines] = useState([]);  // lines of the OU of the user being edited
  const [lines, setLines] = useState([]);          // every line (Line filter)
  const [review, setReview] = useState(null);      // { checked, rows } – NFA_USER_MASTER values missing in the master tables
  const [showReview, setShowReview] = useState(false);

  const loadReview = () => userMasterService.masterReview().then((r) => { setReview(r); return r; }).catch(() => null);

  const load = () => {
    setRows((r) => ({ ...r, loading: true }));
    userMasterService.list().then((data) => {
      setRows({ loading: false, data });
      if (!data.length) toast.warning('User not found or not yet registered, Please contact your administrator');
    }).catch((e) => { toast.error(e); setRows({ loading: false, data: [] }); });
  };

  useEffect(() => {
    load();
    Promise.all([userMasterService.businesses(), lookupService.operatingUnits(), lookupService.departments(), userMasterService.userTypes(), userMasterService.designations()])
      .then(([businesses, ous, depts, types, designations]) => { setLk({ businesses, ous, depts, types, designations }); setFilterOus(ous); })
      .catch((e) => toast.error(e));
    userMasterService.lines().then(setLines).catch(() => {});
    loadReview();
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // The OU filter lists only the units of the selected business (all units when no business is chosen)
  useEffect(() => {
    if (!filter.businessId) { setFilterOus(lk.ous); return undefined; }
    let current = true;
    lookupService.operatingUnits({ businessId: Number(filter.businessId) }).then((ous) => { if (current) setFilterOus(ous); }).catch(() => {});
    return () => { current = false; };
  }, [filter.businessId, lk.ous]);

  const visible = useMemo(() => {
    const same = (selected, actual) => selected === '' || Number(actual) === Number(selected);
    // Like the grid's Status column: only 1 is Active, every other value (0, 9, ...) is Inactive
    const sameStatus = (selected, actual) => selected === '' || (Number(actual) === 1) === (Number(selected) === 1);
    return rows.data.filter((u) => same(filter.businessId, u.businessId) && same(filter.ouId, u.ouId) && same(filter.prgId, u.prgId)
      && (filter.lineId === '' || (u.lineIds || []).map(Number).includes(Number(filter.lineId)))
      && same(filter.userType, u.userType) && sameStatus(filter.status, u.active));
  }, [rows.data, filter]);

  // One entry per department held by users
  const filterDepartments = useMemo(() => {
    const seen = new Map();
    rows.data.forEach((u) => { if (!seen.has(u.prgId)) seen.set(u.prgId, u.deptName || String(u.prgId)); });
    return [...seen].map(([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label));
  }, [rows.data]);
  // Lines of the chosen OU; without an OU every line, named with its OU because units use the same line names
  const filterLines = useMemo(() => lines.filter((l) => !filter.ouId || Number(l.ouId) === Number(filter.ouId)).map((l) => {
    const ou = filter.ouId ? '' : lk.ous.find((o) => Number(o.value) === Number(l.ouId))?.label;
    return { value: l.value, label: `${l.label}${ou ? ` – ${ou}` : ''}${Number(l.active) === 1 ? '' : ' (inactive)'}` };
  }), [lines, filter.ouId, lk.ous]);
  const filtered = Object.values(filter).some((v) => v !== '');
  const setFilterValue = (k) => (v) => setFilter((x) => ({ ...x, [k]: v, ...(k === 'businessId' ? { ouId: '', lineId: '' } : k === 'ouId' ? { lineId: '' } : {}) }));

  // Lines of the user's OU (refreshed when the OU of a new user changes)
  const editorOu = editor?.form?.ouId;
  useEffect(() => {
    if (!editorOu) { setOuLines([]); return undefined; }
    let live = true;
    userMasterService.lines(Number(editorOu)).then((l) => live && setOuLines(l)).catch(() => live && setOuLines([]));
    return () => { live = false; };
  }, [editorOu]);

  const openPrefilled = (r) => {
    setEditor({
      mode: 'new', saving: false, source: r,
      form: { ...EMPTY, userCode: r.userCode || '', userName: r.userName || '', name: r.name || '', email: r.email || '',
        businessId: r.businessId || '', ouId: r.ouId || '', prgId: r.prgId || '', designation: r.designationId || '', lineId: r.lineId || '',
        userType: r.userType || '', active: 1 },
    });
  };
  // Sync Data and Missing Data open this page for an employee whose values could not all be matched, or for the review of the user master.
  useEffect(() => {
    if (!state?.prefill && !state?.review) return;
    if (state.prefill) openPrefilled(state.prefill); else setShowReview(true);
    navigate(ROUTES.USERS, { replace: true });   // a reload must not open it again
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state]);
  /** Lines of the user that belong to the user's OU; one user has one line, older records can have several. */
  const ownLines = (u) => (u.lineIds || []).filter((id) => !lines.length || lines.some((l) => Number(l.value) === Number(id) && Number(l.ouId) === Number(u.ouId)));
  // Only 1 means Yes; an older record can hold 0 or nothing, which must not stop the user from being saved.
  const flagsOf = (u) => Object.fromEntries(['smeInitiator', 'smeFlag', 'unitUniversalApprover', 'universalApprover', 'superUser'].map((k) => [k, Number(u[k]) === 1 ? 1 : 2]));
  const openEdit = (u, source = null) => setEditor({
    mode: 'edit', saving: false, source,
    form: { ...EMPTY, ...u, lineId: ownLines(u).length === 1 ? ownLines(u)[0] : '', ...flagsOf(u), groupIds: u.groupIds || [], releaseStrategyId: u.releaseStrategyId ?? '' },
    original: { designation: u.designation, lineIds: u.lineIds || [], lineNames: u.lineNames, ownLines: ownLines(u).length, groupIds: u.groupIds || [] },
  });
  const setF = (k) => (v) => setEditor((e) => ({ ...e, form: { ...e.form, [k]: v, ...(k === 'ouId' ? { lineId: '' } : {}) } }));   // a line belongs to its OU

  const save = async () => {
    const err = validateUserMaster(editor.form, editor.mode);
    if (err) { toast.warning(err); return; }
    if (editor.original?.ownLines > 1 && !editor.form.lineId) { toast.warning('Only one line is allowed for a user. Please select the line.'); return; }
    const rs = String(editor.form.releaseStrategyId ?? '').trim();
    if (rs && !/^\d{1,18}$/.test(rs)) { toast.warning('Release Strategy ID must be a number.'); return; }
    const payload = { ...editor.form, releaseStrategyId: rs ? Number(rs) : null,
      lineIds: editor.form.lineId ? [Number(editor.form.lineId)] : [], groupIds: (editor.form.groupIds || []).map(Number) };
    setEditor((e) => ({ ...e, saving: true }));
    try {
      if (editor.mode === 'new') await userMasterService.create(payload);
      else await userMasterService.update(editor.form.userId, payload);
      toast.success('Record successfully saved.');
      setEditor(null); load();
    } catch (e) { toast.error(e.message || 'Error occured while saving record, please try again.'); setEditor((x) => ({ ...x, saving: false })); }
  };

  const openAuth = async (user) => {
    if (Number(user.active) !== 1) { toast.warning('Authorisation is not available for inactive users. Set the user to Active first.'); return; }
    setAuth({ user, rows: [], flags: null, loading: true, saving: false });
    try {
      const [list, flags] = await Promise.all([
        userMasterService.authorisations(user.userId),
        userMasterService.approverFlags(user.userId).catch(() => null),
      ]);
      if (!list.length) toast.error('Menus not found or not yet registered, Please contact your administrator');
      setAuth({ user, rows: list, flags, loading: false, saving: false });
    } catch (e) { toast.error(e); setAuth(null); }
  };
  const setIndividual = (forms, value) => setAuth((a) => ({ ...a, rows: a.rows.map((r) => (forms.includes(r.form) ? { ...r, individual: value } : r)) }));
  const refreshAuth = () => userMasterService.authorisations(auth.user.userId).then((list) => setAuth((a) => (a?.user.userId === auth.user.userId ? { ...a, rows: keepIndividual(list, a.rows) } : a))).catch((e) => toast.error(e));
  const setFlag = (key, value) => setAuth((a) => ({ ...a, flags: { ...a.flags, [key]: Number(value) } }));
  const saveAuth = async () => {
    setAuth((a) => ({ ...a, saving: true }));
    try {
      // User type and flags first: Rules 1 to 4 and 6 follow them, so the authorisations read back afterwards show the new result.
      const savedFlags = auth.flags ? await userMasterService.saveApproverFlags(auth.user.userId, auth.flags) : null;
      const saved = await userMasterService.saveAuthorisations(auth.user.userId, auth.rows);
      // Show the persisted values the server read back, so a save that did not stick is visible rather than hidden by closing.
      setAuth((a) => (a ? { ...a, rows: Array.isArray(saved) && saved.length ? saved : a.rows, flags: savedFlags || a.flags, saving: false, saved: true, version: (a.version || 0) + 1 } : a));
      toast.success(`Authorisations saved for ${auth.user.name}.`); load();
    } catch (e) { toast.error(e); setAuth((a) => ({ ...a, saving: false })); }
  };

  const f = editor?.form;
  const isEdit = editor?.mode === 'edit';
  const orig = editor?.original || {};
  // Inactive designations / lines are offered only when already assigned to this user
  const designationOptions = lk.designations.filter((d) => Number(d.active ?? 1) === 1 || String(d.value) === String(orig.designation))
    .map((d) => ({ value: d.value, label: Number(d.active ?? 1) === 1 ? d.label : `${d.label} (inactive)` }));
  const lineOptions = ouLines.filter((l) => Number(l.active) === 1 || (orig.lineIds || []).map(Number).includes(Number(l.value)))
    .map((l) => ({ value: l.value, label: Number(l.active) === 1 ? l.label : `${l.label} (inactive)` }));
  // An inactive user type is shown only while the user still has it
  const typeOptions = f && f.userType && !lk.types.some((t) => String(t.value) === String(f.userType)) ? [...lk.types, { value: f.userType, label: `${f.userTypeName || f.userType} (inactive)` }] : lk.types;
  const sel = (k, label, options, opts = {}) => (
    <div className={opts.col || 'col-12 col-sm-6 col-lg-3'}>
      <FormField label={label} required={opts.required} htmlFor={`um-${k}`}>
        <SelectInput id={`um-${k}`} value={f[k]} onChange={setF(k)} options={options} disabled={opts.disabled} placeholder="Select" />
      </FormField>
    </div>
  );

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-users-gear" title="User Maintenance" subtitle="Maintain NFA users, roles, approver flags and screen access"
        breadcrumb={['Administration', 'User Maintenance']} />

      {mustCorrect(review) > 0 && (
        <div className="alert alert-warning d-flex flex-wrap align-items-center gap-2 py-2">
          <span><i className="fa-solid fa-triangle-exclamation me-1" />{mustCorrect(review)} active user(s) have values that do not match the master tables.</span>
          <button type="button" className="btn btn-sm btn-outline-primary ms-auto" onClick={() => setShowReview(true)}>Review user master</button>
        </div>
      )}

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <div className="row g-2 align-items-end">
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa fa-briefcase me-1" />Business</>}><SelectInput value={filter.businessId} onChange={setFilterValue('businessId')} options={lk.businesses} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa fa-building me-1" />OU</>}><SelectInput value={filter.ouId} onChange={setFilterValue('ouId')} options={filterOus} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa-solid fa-industry me-1" />Line</>}><SelectInput value={filter.lineId} onChange={setFilterValue('lineId')} options={filterLines} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fas fa-puzzle-piece me-1" />Department</>}><SelectInput value={filter.prgId} onChange={setFilterValue('prgId')} options={filterDepartments} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa-solid fa-user-tag me-1" />User Type</>}><SelectInput value={filter.userType} onChange={setFilterValue('userType')} options={lk.types} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa-solid fa-toggle-on me-1" />Status</>}><SelectInput value={filter.status} onChange={setFilterValue('status')} options={STATUS} placeholder="All" /></FormField></div>
            <div className="col-12 col-lg-auto"><button className="btn btn-outline-secondary w-100" onClick={() => setFilter(EMPTY_FILTER)} disabled={!filtered}><i className="fa-solid fa-rotate-left me-1" />Clear</button></div>
          </div>
          {!rows.loading && <div className="small text-body-secondary mt-2">Showing {visible.length} of {rows.data.length} users</div>}
        </div>
      </div>

      <div className="card nfa-card">
        <div className="card-body p-0">
          <DataTable loading={rows.loading} rows={visible} rowKey={(r) => r.userId} pageSize={100} resetKey={JSON.stringify(filter)}
            emptyTitle="No users found" emptyMessage="Change the filters, or import the employee in Employee Sync, Sync Data." emptyIcon="fa-solid fa-users"
            columns={[
              { key: 'userCode', header: 'Code', className: 'text-nowrap' },
              { key: 'name', header: 'Name', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary">{r.userName}</div></> },
              { key: 'email', header: 'e-Mail', render: (r) => <span className="text-break">{r.email}</span> },
              { key: 'businessName', header: 'Business', hideOnMobile: true },
              { key: 'ouName', header: 'OU', render: (r) => r.ouName || <span className="text-danger">Not set</span> },
              { key: 'deptName', header: 'Department', hideOnMobile: true, render: (r) => r.deptName || <span className="text-danger">Not set</span> },
              { key: 'userTypeName', header: 'User Type', render: (r) => <><div>{r.userTypeName || <span className="text-danger">Not set</span>}{Number(r.superUser) === 1 && <span className="tag tag-accent ms-1">Super User</span>}</div></> },
              { key: 'statusText', header: 'Status', render: (r) => <ActiveChip active={r.active} /> },
              { key: 'actions', header: '', sortable: false, className: 'text-end text-nowrap', render: (r) => (
                <div className="btn-group btn-group-sm">
                  <button className="btn btn-outline-primary" title="Edit" onClick={() => openEdit(r)} disabled={perms.canModify === false}><i className="fa-regular fa-pen-to-square" /></button>
                  <button className="btn btn-outline-secondary" title={Number(r.active) === 1 ? 'Authorisations' : 'Not available for inactive users'} onClick={() => openAuth(r)}
                    disabled={perms.canModify === false || Number(r.active) !== 1}><i className="fa-solid fa-key" /></button>
                </div>
              ) },
            ]} />
        </div>
      </div>

      {/* Create / edit user */}
      <Modal show={!!editor} onClose={() => setEditor(null)} size="xl" icon="fa fa-users" title={isEdit ? `Edit User · ${f?.name}` : 'Create New User'}
        footer={editor && <>
          {isEdit && <button className="btn btn-outline-secondary me-auto" disabled={Number(rows.data.find((x) => x.userId === f.userId)?.active) !== 1}
            title={Number(rows.data.find((x) => x.userId === f.userId)?.active) === 1 ? 'Authorisations' : 'Not available for inactive users'}
            onClick={() => { const u = rows.data.find((x) => x.userId === f.userId) || f; setEditor(null); openAuth(u); }}><i className="fa-solid fa-key me-1" />Authorization</button>}
          <button className="btn btn-light" onClick={() => setEditor(null)}>Close</button>
          <LoadingButton loading={editor.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton>
        </>}>
        {f && (
          <>
            {!isEdit && editor.source && (
              <div className="alert alert-secondary small py-2">
                <i className="fa-solid fa-cloud-arrow-down me-1" />Imported from HR4U (employee {editor.source.employeeCode}). Check the values, select anything not matched and press Save.
                <div className="mt-1">
                  {[['Business', editor.source.business, editor.source.businessId], ['Unit', editor.source.operatingUnit, editor.source.ouId], ['Line', editor.source.line, editor.source.lineId],
                    ['Department', editor.source.department, editor.source.prgId], ['Designation', editor.source.designation, editor.source.designationId]].map(([k, v, id]) => (
                    <span key={k} className="me-3">{k}: <strong>{v || '-'}</strong>{v && !id && <span className="text-danger ms-1">(not matched – please select)</span>}</span>
                  ))}
                </div>
              </div>
            )}
            {isEdit && editor.source && (
              <div className="alert alert-success small py-2"><i className="fa-solid fa-circle-check me-1" />Saved in NFA from HR4U (employee {editor.source.employeeCode}). Set the line, Release Strategy ID and the role flags if needed and press Save.</div>
            )}
            {isEdit && <div className="alert alert-info small py-2"><i className="fa-solid fa-circle-info me-1" />Code, names, e-mail, business, OU and department are maintained from the employee master and cannot be changed here.</div>}
            <h6 className="text-uppercase small text-body-secondary mb-2">Identity</h6>
            <div className="row g-3 mb-3">
              <div className="col-6 col-lg-2"><FormField label="ID"><input className="form-control" readOnly value={f.userId} placeholder="Auto" /></FormField></div>
              <div className="col-6 col-lg-2"><FormField label="Code" required={!isEdit} htmlFor="um-code"><input id="um-code" className="form-control" inputMode="numeric" disabled={isEdit} value={f.userCode} onChange={(e) => setF('userCode')(sanitizeInteger(e.target.value))} /></FormField></div>
              <div className="col-12 col-sm-6 col-lg-3"><FormField label="User Name" required={!isEdit} help="Domain login without @domain" htmlFor="um-un"><input id="um-un" className="form-control" disabled={isEdit} maxLength={60} value={f.userName} onChange={(e) => setF('userName')(e.target.value)} /></FormField></div>
              <div className="col-12 col-sm-6 col-lg-5"><FormField label="Name" required={!isEdit} htmlFor="um-name"><input id="um-name" className="form-control text-uppercase" disabled={isEdit} maxLength={100} value={f.name} onChange={(e) => setF('name')(e.target.value)} /></FormField></div>
              <div className="col-12 col-lg-6"><FormField label="e-Mail" required={!isEdit} htmlFor="um-mail"><input id="um-mail" type="email" className="form-control" disabled={isEdit} maxLength={150} value={f.email} onChange={(e) => setF('email')(e.target.value)} /></FormField></div>
            </div>
            <h6 className="text-uppercase small text-body-secondary mb-2">Organisation</h6>
            <div className="row g-3 mb-3">
              {sel('businessId', 'Business', lk.businesses, { required: !isEdit, disabled: isEdit })}
              {sel('ouId', 'OU', lk.ous, { required: !isEdit, disabled: isEdit })}
              {sel('prgId', 'Department', lk.depts, { required: !isEdit, disabled: isEdit })}
              {sel('designation', 'Designation', designationOptions, { required: true })}
              <div className="col-12 col-lg-6"><FormField label="Line" htmlFor="um-line" help={!f.ouId ? 'Select the OU first' : !lineOptions.length ? 'This OU has no lines' : 'One line of the user\'s operating unit'}>
                <SelectInput id="um-line" value={f.lineId} onChange={setF('lineId')} options={lineOptions} disabled={!f.ouId || !lineOptions.length} placeholder="No line" />
                {isEdit && orig.lineIds?.length > 0 && orig.ownLines !== 1 && <div className="small text-danger mt-1">{orig.ownLines > 1 ? `This user has several lines (${orig.lineNames}). Select the one that stays.` : `The present line (${orig.lineNames || orig.lineIds.join(', ')}) belongs to another OU and is removed when you save.`}</div>}
              </FormField></div>
              <div className="col-12 col-sm-6 col-lg-3"><FormField label="Release Strategy ID" help="NFA release strategy (routing) code" htmlFor="um-rs"><input id="um-rs" className="form-control" inputMode="numeric" maxLength={18} value={f.releaseStrategyId ?? ''} onChange={(e) => setF('releaseStrategyId')(sanitizeInteger(e.target.value))} /></FormField></div>
            </div>
            <h6 className="text-uppercase small text-body-secondary mb-2">Role &amp; workflow flags</h6>
            <div className="row g-3 mb-3">
              {sel('userType', 'User Type', typeOptions, { required: true })}
              {sel('superUser', 'Super User (Admin)', YES_NO_SELECT, { required: true, disabled: !isAdmin })}
              {sel('active', 'Status', STATUS, { required: true })}
              {sel('smeInitiator', 'SME Initiator', YES_NO_SELECT, { required: true })}
              {sel('smeFlag', 'SME', YES_NO_SELECT, { required: true })}
              {sel('unitUniversalApprover', 'Unit Universal Approver', YES_NO_SELECT, { required: true })}
              {sel('universalApprover', 'Universal Approver', YES_NO_SELECT, { required: true })}
            </div>
            <p className="small text-body-secondary"><i className="fa-solid fa-circle-info me-1" />The rules of the user type apply as soon as the user is saved (an Approver gets Rule 2, NFA Approval). Rules of one user: Authorisation.</p>
            {isEdit && (
              <div className="row g-2">
                {[['Create Date', formatDateTime(f.createdOn)], ['Created By', f.createdBy], ['Change Date', formatDateTime(f.changedOn)], ['Change By', f.changedBy]].map(([k, v]) => (
                  <div className="col-6 col-lg-3" key={k}><div className="nfa-kv"><span>{k}</span><strong>{v || '-'}</strong></div></div>
                ))}
              </div>
            )}
          </>
        )}
      </Modal>

      {/* Screen authorisation: individual grant / deny over group permissions */}
      <Modal show={!!auth} onClose={() => setAuth(null)} size="xl" icon="fa-solid fa-key" title={auth && `Authorisations · ${auth.user.name}`}
        footer={auth && <>
          <button className="btn btn-light me-auto" onClick={() => setAuth((a) => ({ ...a, rows: a.rows.map((r) => ({ ...r, individual: 0 })) }))} disabled={auth.loading}>
            <i className="fa-solid fa-rotate-left me-1" />All to inherit</button>
          <button className="btn btn-light" onClick={() => setAuth(null)}>Close</button>
          <LoadingButton loading={auth.saving} icon="fa-regular fa-floppy-disk" onClick={saveAuth} disabled={auth.loading}>Save</LoadingButton>
        </>}>
        {auth && (auth.loading ? <LoadingBlock rows={6} /> : (
          <div>
            {auth.flags && <UserFlagsCard flags={auth.flags} types={lk.types} onChange={setFlag} />}
            <AppliedRulesCard key={auth.user.userId} userId={auth.user.userId} version={auth.version} onChanged={refreshAuth} />
            <AuthorisationTable key={`t${auth.user.userId}`} rows={auth.rows} onChange={setIndividual} />
          </div>
        ))}
      </Modal>

      <MasterReviewModal show={showReview} review={review} onClose={() => setShowReview(false)} lookups={{ ...lk, lines }} canEdit={perms.canModify !== false}
        onSaved={() => { load(); return loadReview(); }} />
    </div>
  );
}
