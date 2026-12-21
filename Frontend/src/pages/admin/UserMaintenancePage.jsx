import { useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import Modal from '../../components/common/Modal';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import MultiSelect from '../../components/common/MultiSelect';
import ActiveChip from '../../components/common/ActiveChip';
import { LoadingBlock } from '../../components/common/Loader';
import GroupsModal from './GroupsModal';
import { groupService } from '../../services/masterService';
import { exportTable } from '../../utils/excel';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { userMasterService } from '../../services/userMasterService';
import { lookupService } from '../../services/lookupService';
import { validateUserMaster, sanitizeInteger } from '../../utils/validators';
import { formatDateTime } from '../../utils/formatters';

// Flags are stored as 1 = Yes / Active and 2 = No / Inactive
const YES_NO_SELECT = [{ value: 1, label: 'Yes' }, { value: 2, label: 'No' }];
const STATUS = [{ value: 1, label: 'Active' }, { value: 2, label: 'Inactive' }];
const EMPTY_FILTER = { businessId: '', ouId: '', prgId: '', userType: '', status: '' };
const EMPTY = {
  userId: '', userCode: '', userName: '', name: '', email: '', businessId: '', ouId: '', prgId: '', designation: '', lineIds: [], groupIds: [], releaseStrategyId: '',
  smeInitiator: 2, smeFlag: 2, unitUniversalApprover: 2, universalApprover: 2, active: 1, userType: '',
  createdOn: '', createdBy: '', changedOn: '', changedBy: '',
};

/** Replaces mentuser.aspx – user master maintenance & screen authorisation. */
export default function UserMaintenancePage({ perms = {} }) {
  useDocumentTitle('User Maintenance');
  const toast = useToast();
  const [rows, setRows] = useState({ loading: true, data: [] });
  const [lk, setLk] = useState({ businesses: [], ous: [], depts: [], types: [], designations: [] });
  const [filterOus, setFilterOus] = useState([]);
  const [filter, setFilter] = useState(EMPTY_FILTER);
  const [editor, setEditor] = useState(null); // { mode: 'new'|'edit', form, saving }
  const [auth, setAuth] = useState(null);     // { user, rows, loading, saving }
  const [hr4u, setHr4u] = useState(null);     // { search, loading, searched, rows, message, syncing } – Import from HR4U
  const [groups, setGroups] = useState([]);    // all groups (user form)
  const [ouLines, setOuLines] = useState([]);  // lines of the OU of the user being edited
  const [showGroups, setShowGroups] = useState(false);
  const [exporting, setExporting] = useState('');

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
    loadGroups();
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
      && same(filter.userType, u.userType) && sameStatus(filter.status, u.active));
  }, [rows.data, filter]);

  // One entry per function code actually held by users (the lookup repeats a code once per function group)
  const filterFunctions = useMemo(() => {
    const seen = new Map();
    rows.data.forEach((u) => { if (!seen.has(u.prgId)) seen.set(u.prgId, u.deptName || String(u.prgId)); });
    return [...seen].map(([value, label]) => ({ value, label })).sort((a, b) => a.label.localeCompare(b.label));
  }, [rows.data]);
  const filtered = Object.values(filter).some((v) => v !== '');
  const setFilterValue = (k) => (v) => setFilter((x) => ({ ...x, [k]: v, ...(k === 'businessId' ? { ouId: '' } : {}) }));

  const openNew = () => setEditor({ mode: 'new', form: { ...EMPTY }, saving: false });
  const loadGroups = () => groupService.list().then(setGroups).catch(() => setGroups([]));

  // Lines of the user's OU (refreshed when the OU of a new user changes)
  const editorOu = editor?.form?.ouId;
  useEffect(() => {
    if (!editorOu) { setOuLines([]); return undefined; }
    let live = true;
    userMasterService.lines(Number(editorOu)).then((l) => live && setOuLines(l)).catch(() => live && setOuLines([]));
    return () => { live = false; };
  }, [editorOu]);

  // ---- HR4U Excel export: all records, the search results, or one employee
  const exportHr4u = async (scope, codes) => {
    setExporting(scope);
    try {
      const r = await userMasterService.hr4uExport(codes || null);
      if (!r.rows?.length) { toast.warning('No employees to export.'); return; }
      await exportTable({ fileName: scope === 'all' ? 'HR4U_All_Employees' : scope === 'one' ? `HR4U_Employee_${codes[0]}` : 'HR4U_Search_Results', sheetName: 'HR4U', columns: r.columns, rows: r.rows });
      if (r.fromLocalCopy) toast.warning(r.message); else toast.success(r.message || `${r.rows.length} employee(s) exported.`);
    } catch (e) { toast.error(e); } finally { setExporting(''); }
  };

  // ---- Import from HR4U: search is read-only; Download copies rows to MSSQL employee_master; Import also saves NFA_USER_MASTER ----
  const openHr4u = () => setHr4u({ search: '', loading: false, searched: false, rows: [], message: '', syncing: false, downloading: false, importing: '' });
  const searchHr4u = async () => {
    const term = hr4u.search.trim();
    if (term.length < 3) { toast.warning('Enter at least 3 characters of the employee code, name or e-mail.'); return; }
    setHr4u((h) => ({ ...h, loading: true }));
    try {
      const { items, message } = await userMasterService.hr4uSearch(term);
      if (message) toast.warning(message);
      setHr4u((h) => ({ ...h, loading: false, searched: true, rows: items, message }));
    } catch (e) { toast.error(e); setHr4u((h) => ({ ...h, loading: false })); }
  };
  const syncHr4u = async () => {
    setHr4u((h) => ({ ...h, syncing: true }));
    try { const r = await userMasterService.hr4uSync(); toast.success(r.message || 'HR4U sync done.'); }
    catch (e) { toast.error(e); }
    finally { setHr4u((h) => h && ({ ...h, syncing: false })); }
  };
  const downloadHr4u = async () => {
    setHr4u((h) => ({ ...h, downloading: true }));
    try { const r = await userMasterService.hr4uDownload(hr4u.rows.map((x) => x.employeeCode)); toast.success(r.message || 'Search results downloaded.'); }
    catch (e) { toast.error(e); }
    finally { setHr4u((h) => h && ({ ...h, downloading: false })); }
  };
  // Import = employee -> MSSQL employee_master and NFA_USER_MASTER (insert or update); the saved record opens in the edit form.
  // When mandatory NFA values could not be matched nothing is saved and the New User form opens pre-filled instead.
  const importHr4u = async (r) => {
    setHr4u((h) => ({ ...h, importing: r.employeeCode }));
    try {
      const res = await userMasterService.hr4uImport(r);
      if (res.action === 'NeedsInput') {
        toast.warning(res.message || 'Please complete the missing values.');
        setHr4u(null); openPrefilled(res.employee || r);
        return;
      }
      toast.success(res.message || 'User saved in NFA.');
      setHr4u(null); load();
      openEdit(res.user, r);
    } catch (e) { toast.error(e); setHr4u((h) => h && ({ ...h, importing: '' })); }
  };
  const openPrefilled = (r) => {
    setEditor({
      mode: 'new', saving: false, source: r,
      form: { ...EMPTY, userCode: r.userCode || '', userName: r.userName || '', name: r.name || '', email: r.email || '',
        businessId: r.businessId || '', ouId: r.ouId || '', prgId: r.prgId || '', designation: r.designationId || '',
        userType: r.userType || '', active: 1 },
    });
  };
  const openEdit = (u, source = null) => setEditor({
    mode: 'edit', saving: false, source,
    form: { ...EMPTY, ...u, lineIds: u.lineIds || [], groupIds: u.groupIds || [], releaseStrategyId: u.releaseStrategyId ?? '' },
    original: { designation: u.designation, lineIds: u.lineIds || [], groupIds: u.groupIds || [] },
  });
  const setF = (k) => (v) => setEditor((e) => ({ ...e, form: { ...e.form, [k]: v } }));

  const save = async () => {
    const err = validateUserMaster(editor.form, editor.mode);
    if (err) { toast.warning(err); return; }
    const rs = String(editor.form.releaseStrategyId ?? '').trim();
    if (rs && !/^\d{1,18}$/.test(rs)) { toast.warning('Release Strategy ID must be a number.'); return; }
    const payload = { ...editor.form, releaseStrategyId: rs ? Number(rs) : null,
      lineIds: (editor.form.lineIds || []).map(Number), groupIds: (editor.form.groupIds || []).map(Number) };
    setEditor((e) => ({ ...e, saving: true }));
    try {
      if (editor.mode === 'new') await userMasterService.create(payload);
      else await userMasterService.update(editor.form.userId, payload);
      toast.success('Record successfully saved.');
      setEditor(null); load(); loadGroups();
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
  const setIndividual = (form, value) => setAuth((a) => ({ ...a, rows: a.rows.map((r) => (r.form === form ? { ...r, individual: Number(value) } : r)) }));
  const setFlag = (key, value) => setAuth((a) => ({ ...a, flags: { ...a.flags, [key]: Number(value) } }));
  // Preview of the result (the server decides on save): group restriction → individual denial → individual grant → groups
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
      // Show the persisted values the server read back, so a save that did not stick is visible rather than hidden by closing.
      setAuth((a) => (a ? { ...a, rows: Array.isArray(saved) && saved.length ? saved : a.rows, flags: savedFlags || a.flags, saving: false, saved: true } : a));
      toast.success(`Authorisations saved for ${auth.user.name}.`);
    } catch (e) { toast.error(e); setAuth((a) => ({ ...a, saving: false })); }
  };

  const f = editor?.form;
  const isEdit = editor?.mode === 'edit';
  const orig = editor?.original || {};
  // Inactive designations / lines / groups are offered only when already assigned to this user
  const designationOptions = lk.designations.filter((d) => Number(d.active ?? 1) === 1 || String(d.value) === String(orig.designation))
    .map((d) => ({ value: d.value, label: Number(d.active ?? 1) === 1 ? d.label : `${d.label} (inactive)` }));
  const lineOptions = ouLines.filter((l) => Number(l.active) === 1 || (orig.lineIds || []).includes(l.value))
    .map((l) => ({ value: l.value, label: Number(l.active) === 1 ? l.label : `${l.label} (inactive)` }));
  const groupOptions = groups.filter((g) => Number(g.active) === 1 || (orig.groupIds || []).includes(g.code))
    .map((g) => ({ value: g.code, label: Number(g.active) === 1 ? g.name : `${g.name} (inactive)` }));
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

        breadcrumb={['Administration', 'User Maintenance']}
        actions={<>
          <button className="btn btn-outline-secondary me-2" onClick={() => setShowGroups(true)} disabled={perms.canModify === false}><i className="fa-solid fa-people-group me-1" />Groups</button>
          <button className="btn btn-outline-primary me-2" onClick={openHr4u} disabled={perms.canCreate === false}><i className="fa-solid fa-cloud-arrow-down me-1" />Import from HR4U</button>
          <button className="btn btn-primary" onClick={openNew} disabled={perms.canCreate === false}><i className="fa-solid fa-user-plus me-1" />New User</button>
        </>} />

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <div className="row g-2 align-items-end">
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa fa-briefcase me-1" />Business</>}><SelectInput value={filter.businessId} onChange={setFilterValue('businessId')} options={lk.businesses} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa fa-building me-1" />OU</>}><SelectInput value={filter.ouId} onChange={setFilterValue('ouId')} options={filterOus} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fas fa-puzzle-piece me-1" />Function</>}><SelectInput value={filter.prgId} onChange={setFilterValue('prgId')} options={filterFunctions} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa-solid fa-user-tag me-1" />User Type</>}><SelectInput value={filter.userType} onChange={setFilterValue('userType')} options={lk.types} placeholder="All" /></FormField></div>
            <div className="col-12 col-sm-6 col-lg"><FormField label={<><i className="fa-solid fa-toggle-on me-1" />Status</>}><SelectInput value={filter.status} onChange={setFilterValue('status')} options={STATUS} placeholder="All" /></FormField></div>
            <div className="col-12 col-lg-auto"><button className="btn btn-outline-secondary w-100" onClick={() => setFilter(EMPTY_FILTER)} disabled={!filtered}><i className="fa-solid fa-rotate-left me-1" />Clear</button></div>
          </div>
          {!rows.loading && <div className="small text-body-secondary mt-2">Showing {visible.length} of {rows.data.length} users</div>}
        </div>
      </div>

      <div className="card nfa-card">
        <div className="card-body p-0">
          <DataTable loading={rows.loading} rows={visible} rowKey={(r) => r.userId} pageSize={12}
            emptyTitle="No users found" emptyMessage="Change the filters or create a new user." emptyIcon="fa-solid fa-users"
            columns={[
              { key: 'userCode', header: 'Code', className: 'text-nowrap' },
              { key: 'name', header: 'Name', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary">{r.userName}</div></> },
              { key: 'email', header: 'e-Mail', render: (r) => <span className="text-break">{r.email}</span> },
              { key: 'businessName', header: 'Business', hideOnMobile: true },
              { key: 'ouName', header: 'OU' },
              { key: 'deptName', header: 'Function', hideOnMobile: true },
              { key: 'userTypeName', header: 'User Type', render: (r) => <><div>{r.userTypeName}</div>{r.groupNames && <div className="small text-body-secondary"><i className="fa-solid fa-people-group me-1" />{r.groupNames}</div>}</> },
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
                  {[['Business', editor.source.business, editor.source.businessId], ['Unit', editor.source.operatingUnit, editor.source.ouId],
                    ['Department', editor.source.department, editor.source.prgId], ['Designation', editor.source.designation, editor.source.designationId]].map(([k, v, id]) => (
                    <span key={k} className="me-3">{k}: <strong>{v || '-'}</strong>{v && !id && <span className="text-danger ms-1">(not matched – please select)</span>}</span>
                  ))}
                </div>
              </div>
            )}
            {isEdit && editor.source && (
              <div className="alert alert-success small py-2"><i className="fa-solid fa-circle-check me-1" />Saved in NFA from HR4U (employee {editor.source.employeeCode}). Set Lines, Release Strategy ID and the role flags if needed and press Save.</div>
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
              {sel('prgId', 'Function', lk.depts, { required: !isEdit, disabled: isEdit })}
              {sel('designation', 'Designation', designationOptions, { required: true })}
              <div className="col-12 col-lg-6"><FormField label="Lines" help={f.ouId ? 'Lines of the user\'s operating unit (several allowed)' : 'Select the OU first'}>
                <MultiSelect options={lineOptions} value={f.lineIds || []} onChange={(v) => setF('lineIds')(v.map(Number))} disabled={!f.ouId} placeholder={lineOptions.length ? 'Select lines…' : 'No lines for this OU'} />
              </FormField></div>
              <div className="col-12 col-lg-6"><FormField label="Groups" help="Members inherit the group's screen access">
                <MultiSelect options={groupOptions} value={f.groupIds || []} onChange={(v) => setF('groupIds')(v.map(Number))} placeholder="Select groups…" />
              </FormField></div>
              <div className="col-12 col-sm-6 col-lg-3"><FormField label="Release Strategy ID" help="NFA release strategy (routing) code" htmlFor="um-rs"><input id="um-rs" className="form-control" inputMode="numeric" maxLength={18} value={f.releaseStrategyId ?? ''} onChange={(e) => setF('releaseStrategyId')(sanitizeInteger(e.target.value))} /></FormField></div>
            </div>
            <h6 className="text-uppercase small text-body-secondary mb-2">Role &amp; workflow flags</h6>
            <div className="row g-3 mb-3">
              {sel('userType', 'User Type', lk.types, { required: true })}
              {sel('active', 'Status', STATUS, { required: true })}
              {sel('smeInitiator', 'SME Initiator', YES_NO_SELECT, { required: true })}
              {sel('smeFlag', 'SME', YES_NO_SELECT, { required: true })}
              {sel('unitUniversalApprover', 'Unit Universal Approver', YES_NO_SELECT, { required: true })}
              {sel('universalApprover', 'Universal Approver', YES_NO_SELECT, { required: true })}
            </div>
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

      {/* Import from HR4U */}
      <Modal show={!!hr4u} onClose={() => setHr4u(null)} size="xl" icon="fa-solid fa-cloud-arrow-down" title="Import from HR4U"
        footer={hr4u && <>
          <LoadingButton className="btn btn-outline-secondary" loading={hr4u.syncing} icon="fa-solid fa-arrows-rotate" onClick={syncHr4u}>Sync all from HR4U</LoadingButton>
          {hr4u.rows.length > 1 && (
            <LoadingButton className="btn btn-outline-primary" loading={hr4u.downloading} icon="fa-solid fa-download" onClick={downloadHr4u}>
              Download Search Results ({hr4u.rows.length})</LoadingButton>
          )}
          <div className="btn-group">
            <LoadingButton className="btn btn-outline-success" loading={exporting === 'all'} icon="fa-regular fa-file-excel" onClick={() => exportHr4u('all')}>Excel: all HR4U</LoadingButton>
            {hr4u.rows.length > 0 && (
              <LoadingButton className="btn btn-outline-success" loading={exporting === 'results'} icon="fa-regular fa-file-excel"
                onClick={() => exportHr4u('results', hr4u.rows.map((x) => x.employeeCode))}>Excel: results ({hr4u.rows.length})</LoadingButton>
            )}
          </div>
          <span className="me-auto" />
          <button className="btn btn-light" onClick={() => setHr4u(null)}>Close</button>
        </>}>
        {hr4u && (
          <>
            <div className="row g-2 align-items-end mb-3">
              <div className="col">
                <FormField label="Employee code, name or e-mail" htmlFor="hr4u-search">
                  <input id="hr4u-search" className="form-control" autoFocus maxLength={100} value={hr4u.search}
                    onChange={(e) => setHr4u((h) => ({ ...h, search: e.target.value }))}
                    onKeyDown={(e) => { if (e.key === 'Enter') searchHr4u(); }} placeholder="e.g. 50231, Santosh, santosh.dash@" />
                </FormField>
              </div>
              <div className="col-auto"><LoadingButton loading={hr4u.loading} icon="fa-solid fa-magnifying-glass" onClick={searchHr4u}>Search</LoadingButton></div>
            </div>
            {hr4u.message && <div className="alert alert-warning small py-2"><i className="fa-solid fa-triangle-exclamation me-1" />{hr4u.message}</div>}
            {(hr4u.searched || hr4u.loading) && (
              <DataTable loading={hr4u.loading} rows={hr4u.rows} rowKey={(r) => r.employeeCode} pageSize={8} searchable={false} dense
                emptyTitle="No employee found" emptyMessage="Try another code, name or e-mail." emptyIcon="fa-solid fa-user-slash"
                columns={[
                  { key: 'employeeCode', header: 'Code', className: 'text-nowrap' },
                  { key: 'name', header: 'Name', render: (r) => <><div className="fw-semibold">{r.name}</div><div className="small text-body-secondary">{r.userName}</div></> },
                  { key: 'email', header: 'e-Mail', render: (r) => <span className="text-break">{r.email}</span> },
                  { key: 'business', header: 'Business / Unit', hideOnMobile: true, render: (r) => <><div>{r.business || '-'}</div><div className="small text-body-secondary">{r.operatingUnit}</div></> },
                  { key: 'department', header: 'Department / Designation', hideOnMobile: true, render: (r) => <><div>{r.department || '-'}</div><div className="small text-body-secondary">{r.designation}</div></> },
                  { key: 'existingStatus', header: 'NFA', className: 'text-nowrap', render: (r) => (r.existingUserId
                    ? <span className={`badge ${r.existingStatus === 'Active' ? 'text-bg-success' : 'text-bg-secondary'}`}>{r.existingStatus}</span>
                    : <span className="badge text-bg-light border">New</span>) },
                  { key: 'actions', header: '', sortable: false, className: 'text-end text-nowrap', render: (r) => (<>
                    <button className="btn btn-sm btn-outline-success me-1" title="Download this record (Excel)" disabled={!!exporting}
                      onClick={() => exportHr4u('one', [r.employeeCode])}><i className="fa-regular fa-file-excel" /></button>
                    <LoadingButton className="btn btn-sm btn-primary" loading={hr4u.importing === r.employeeCode} disabled={!!hr4u.importing && hr4u.importing !== r.employeeCode}
                      icon="fa-solid fa-file-import" title={r.existingUserId ? 'Update the NFA user from HR4U' : 'Create the NFA user from HR4U'}
                      onClick={() => importHr4u(r)}>{r.existingUserId ? 'Import (update)' : 'Import'}</LoadingButton></>) },
                ]} />
            )}
            {!hr4u.searched && !hr4u.loading && <p className="small text-body-secondary mb-0"><i className="fa-solid fa-circle-info me-1" />Searches HR4U (employee master) live – nothing is saved by the search. Import saves the employee in NFA (new or update) and opens it; Download Search Results copies all listed employees to the employee master.</p>}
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
            {auth.flags && (
              <div className="nfa-card p-3 mb-3">
                <div className="fw-semibold mb-2"><i className="fa-solid fa-user-shield me-1" />Approver flags</div>
                <div className="row g-2">
                  {[
                    ['smeInitiator', 'SME Initiator'], ['smeFlag', 'SME'],
                    ['unitUniversalApprover', 'Unit Universal Approver'], ['universalApprover', 'Universal Approver'],
                  ].map(([key, label]) => (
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
              <thead><tr><th>Screen</th><th>From groups</th><th style={{ minWidth: 170 }}>Individual setting</th><th>Result</th></tr></thead>
              <tbody>
                {auth.rows.map((r) => {
                  const eff = effectiveOf(r);
                  return (
                    <tr key={r.form}>
                      <td data-label="Screen"><div className="fw-semibold">{r.menu}</div>
                        {r.restrictedTo && <span className="badge text-bg-warning mt-1">Only {r.restrictedTo} members</span>}</td>
                      <td data-label="From groups" className="small">{r.fromGroups?.length ? r.fromGroups.join(', ') : <span className="text-body-secondary">-</span>}</td>
                      <td data-label="Individual setting">
                        <select className="form-select form-select-sm" value={r.individual} onChange={(e) => setIndividual(r.form, e.target.value)} aria-label={`Individual setting for ${r.menu}`}>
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
              </tbody>
            </table>
            <p className="small text-body-secondary mt-2 mb-0"><i className="fa-solid fa-circle-info me-1" />
              Order applied: user must be Active → group-only screens need membership of that group → an individual <strong>Deny</strong> overrides every group → an individual Grant or any group grants access.</p>
          </div>
          </div>
        ))}
      </Modal>

      <GroupsModal show={showGroups} onClose={() => setShowGroups(false)} users={rows.data} canEdit={perms.canModify !== false} onChanged={() => { load(); loadGroups(); }} />
    </div>
  );
}
