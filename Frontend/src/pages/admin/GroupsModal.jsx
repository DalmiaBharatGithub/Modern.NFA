import { useCallback, useEffect, useMemo, useState } from 'react';
import Modal from '../../components/common/Modal';
import DataTable from '../../components/common/DataTable';
import TabNav from '../../components/common/TabNav';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import ActiveChip from '../../components/common/ActiveChip';
import { LoadingBlock } from '../../components/common/Loader';
import { useToast } from '../../context/ToastContext';
import { groupService } from '../../services/masterService';

const ACTIVE = [{ value: 1, label: 'Active' }, { value: 2, label: 'Inactive' }];
const FORM_LABEL = { masters: 'Master Maintenance', routing: 'Release Strategy', mentuser: 'User Maintenance', mfgCapex: 'Manufacturing (Capex)', mfgOpex: 'Manufacturing (Opex)', packingBag: 'Packing Bag', fuelproc: 'Fuel & Coal' };

/**
 * User groups: create / edit, members (a user can be in several groups) and form allocation.
 * Members inherit the group's forms; an individual denial on a user (Authorisations) still wins.
 * Built-in groups (MDM) cannot be renamed or disabled; forms marked "Group only" can be opened only by members of that group.
 */
export default function GroupsModal({ show, onClose, users = [], canEdit = true, onChanged }) {
  const toast = useToast();
  const [list, setList] = useState({ loading: true, rows: [] });
  const [current, setCurrent] = useState(null); // { group, tab, form, members:Set, forms:Set, formRows, loading, saving, q }

  const load = useCallback(() => {
    setList((s) => ({ ...s, loading: true }));
    groupService.list().then((rows) => setList({ loading: false, rows })).catch((e) => { toast.error(e); setList({ loading: false, rows: [] }); });
  }, [toast]);
  useEffect(() => { if (show) { load(); setCurrent(null); } }, [show, load]);

  const open = async (group, tab = 'details') => {
    const g = group || { code: 0, name: '', description: '', active: 1, system: false };
    setCurrent({ group: g, tab, form: { name: g.name, description: g.description || '', active: g.active || 1 }, members: new Set(), forms: new Set(), formRows: [], loading: !!g.code, saving: false, q: '' });
    if (!g.code) return;
    try {
      const [members, formRows] = await Promise.all([groupService.members(g.code), groupService.forms(g.code)]);
      setCurrent((c) => c && ({ ...c, loading: false, members: new Set(members.map((m) => m.userId)), forms: new Set(formRows.filter((f) => f.granted).map((f) => f.form)), formRows }));
    } catch (e) { toast.error(e); setCurrent(null); }
  };

  const toggle = (k, v) => setCurrent((c) => { const s = new Set(c[k]); if (s.has(v)) s.delete(v); else s.add(v); return { ...c, [k]: s }; });

  const save = async () => {
    const c = current;
    if (!String(c.form.name).trim()) { toast.warning('Please enter the group name.'); return; }
    setCurrent((x) => ({ ...x, saving: true }));
    try {
      if (c.tab === 'details' || !c.group.code) {
        await groupService.save({ ...c.form, code: c.group.code || undefined });
        toast.success('Group saved.');
      } else if (c.tab === 'members') {
        await groupService.saveMembers(c.group.code, [...c.members]);
        toast.success('Members saved. They now inherit the group forms.');
      } else {
        await groupService.saveForms(c.group.code, [...c.forms]);
        toast.success('Group forms saved.');
      }
      load(); onChanged?.();
      if (!c.group.code) setCurrent(null); else setCurrent((x) => ({ ...x, saving: false }));
    } catch (e) { toast.error(e); setCurrent((x) => ({ ...x, saving: false })); }
  };

  const memberRows = useMemo(() => {
    if (!current) return [];
    const q = current.q.trim().toLowerCase();
    return users.filter((u) => !q || `${u.name} ${u.email} ${u.userCode}`.toLowerCase().includes(q))
      .sort((a, b) => Number(current.members.has(b.userId)) - Number(current.members.has(a.userId)) || a.name.localeCompare(b.name));
  }, [users, current]);

  const g = current?.group;
  return (
    <Modal show={show} onClose={onClose} size="xl" icon="fa-solid fa-people-group"
      title={current ? (g.code ? `Group · ${g.name}` : 'New Group') : 'User Groups'}
      footer={current ? <>
        <button className="btn btn-light me-auto" onClick={() => setCurrent(null)}><i className="fa-solid fa-arrow-left me-1" />All groups</button>
        <LoadingButton loading={current.saving} icon="fa-regular fa-floppy-disk" onClick={save} disabled={!canEdit || current.loading}>Save</LoadingButton>
      </> : <>
        <button className="btn btn-primary me-auto" onClick={() => open(null)} disabled={!canEdit}><i className="fa-solid fa-plus me-1" />New Group</button>
        <button className="btn btn-light" onClick={onClose}>Close</button>
      </>}>
      {!current && (
        <DataTable loading={list.loading} rows={list.rows} rowKey={(r) => r.code} pageSize={10} searchable={false}
          emptyTitle="No groups" emptyIcon="fa-solid fa-people-group"
          columns={[
            { key: 'name', header: 'Group', render: (r) => <><div className="fw-semibold">{r.name}{r.system && <span className="badge text-bg-light border ms-2">Built-in</span>}</div><div className="small text-body-secondary">{r.description}</div></> },
            { key: 'members', header: 'Members', className: 'text-end' },
            { key: 'forms', header: 'Forms', className: 'text-end' },
            { key: 'restrictedForms', header: 'Only for members', hideOnMobile: true, render: (r) => (r.restrictedForms?.length ? r.restrictedForms.map((f) => FORM_LABEL[f] || f).join(', ') : '-') },
            { key: 'active', header: 'Status', render: (r) => <ActiveChip active={r.active} /> },
            { key: 'act', header: '', sortable: false, className: 'text-end text-nowrap', render: (r) => (
              <div className="btn-group btn-group-sm">
                <button className="btn btn-outline-primary" onClick={() => open(r, 'details')} title="Edit"><i className="fa-regular fa-pen-to-square" /></button>
                <button className="btn btn-outline-secondary" onClick={() => open(r, 'members')} title="Members"><i className="fa-solid fa-users" /></button>
                <button className="btn btn-outline-secondary" onClick={() => open(r, 'forms')} title="Forms"><i className="fa-solid fa-key" /></button>
              </div>
            ) },
          ]} />
      )}

      {current && (current.loading ? <LoadingBlock rows={6} /> : (
        <>
          {g.code > 0 && (
            <TabNav active={current.tab} onChange={(tab) => setCurrent((c) => ({ ...c, tab }))} tabs={[
              { key: 'details', label: 'Details', icon: 'fa-regular fa-pen-to-square' },
              { key: 'members', label: 'Members', icon: 'fa-solid fa-users', badge: current.members.size || null },
              { key: 'forms', label: 'Forms', icon: 'fa-solid fa-key', badge: current.forms.size || null },
            ]} />
          )}
          <div className="mt-3">
            {current.tab === 'details' && (
              <div className="row g-3">
                {g.system && <div className="col-12"><div className="alert alert-info small py-2 mb-0"><i className="fa-solid fa-lock me-1" />{g.name} is a built-in group: name and status cannot be changed.</div></div>}
                <div className="col-12 col-md-6"><FormField label="Name" required htmlFor="grp-name">
                  <input id="grp-name" className="form-control" maxLength={100} value={current.form.name} disabled={g.system}
                    onChange={(e) => setCurrent((c) => ({ ...c, form: { ...c.form, name: e.target.value } }))} />
                </FormField></div>
                <div className="col-12 col-md-3"><FormField label="Status" required>
                  <SelectInput value={current.form.active} disabled={g.system} options={ACTIVE} placeholder="SELECT"
                    onChange={(v) => setCurrent((c) => ({ ...c, form: { ...c.form, active: Number(v) } }))} />
                </FormField></div>
                <div className="col-12"><FormField label="Description" htmlFor="grp-desc">
                  <input id="grp-desc" className="form-control" maxLength={250} value={current.form.description}
                    onChange={(e) => setCurrent((c) => ({ ...c, form: { ...c.form, description: e.target.value } }))} />
                </FormField></div>
              </div>
            )}

            {current.tab === 'members' && (
              <>
                <input className="form-control mb-2" placeholder="Search users by name, e-mail or code" value={current.q}
                  onChange={(e) => setCurrent((c) => ({ ...c, q: e.target.value }))} />
                <div className="border rounded" style={{ maxHeight: 380, overflowY: 'auto' }}>
                  <table className="table table-sm nfa-table align-middle mb-0">
                    <tbody>
                      {memberRows.slice(0, 300).map((u) => (
                        <tr key={u.userId}>
                          <td style={{ width: 36 }}><input className="form-check-input" type="checkbox" checked={current.members.has(u.userId)} onChange={() => toggle('members', u.userId)} aria-label={`Member ${u.name}`} /></td>
                          <td><div className="fw-semibold">{u.name}</div><div className="small text-body-secondary">{u.userCode} · {u.email}</div></td>
                          <td className="text-end"><ActiveChip active={u.active} /></td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <div className="small text-body-secondary mt-2">{current.members.size} member(s) selected{memberRows.length > 300 ? ' · showing the first 300 matches – refine the search' : ''}.</div>
              </>
            )}

            {current.tab === 'forms' && (
              <div className="table-responsive">
                <table className="table nfa-table align-middle mb-0">
                  <thead><tr><th style={{ width: 60 }} className="text-center">Grant</th><th>Form</th><th>Note</th></tr></thead>
                  <tbody>
                    {current.formRows.map((f) => (
                      <tr key={f.form}>
                        <td className="text-center"><input className="form-check-input" type="checkbox" checked={current.forms.has(f.form)} onChange={() => toggle('forms', f.form)} aria-label={`Grant ${f.menu}`} /></td>
                        <td><div className="fw-semibold">{f.menu}</div><div className="small text-body-secondary">{f.description}</div></td>
                        <td>{f.restricted && <span className="badge text-bg-warning">Only {g.name} members</span>}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </>
      ))}
    </Modal>
  );
}
