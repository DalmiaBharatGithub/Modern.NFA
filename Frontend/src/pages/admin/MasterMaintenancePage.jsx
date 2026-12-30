import { useCallback, useEffect, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import Modal from '../../components/common/Modal';
import TabNav from '../../components/common/TabNav';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { masterService } from '../../services/masterService';
import { lookupService } from '../../services/lookupService';
import ActiveChip from '../../components/common/ActiveChip';

const ACTIVE = [{ value: 1, label: 'Active' }, { value: 2, label: 'Inactive' }];

/**
 * Master Maintenance (MDM only): enable / disable designations and maintain lines per operating unit.
 * Disabling keeps existing user / release strategy assignments; inactive values are no longer offered for new assignments.
 */
export default function MasterMaintenancePage({ perms = {} }) {
  useDocumentTitle('Master Maintenance');
  const toast = useToast();
  const confirm = useConfirm();
  const [tab, setTab] = useState('designations');
  const [designations, setDesignations] = useState({ loading: true, rows: [] });
  const [lines, setLines] = useState({ loading: true, rows: [] });
  const [ous, setOus] = useState([]);
  const [ouFilter, setOuFilter] = useState('');
  const [editor, setEditor] = useState(null); // { code?, ouId, description, active, saving }
  const [busy, setBusy] = useState(null);
  const canEdit = perms.canModify !== false;

  const loadDesignations = useCallback(() => {
    setDesignations((s) => ({ ...s, loading: true }));
    masterService.designations().then((rows) => setDesignations({ loading: false, rows }))
      .catch((e) => { toast.error(e); setDesignations({ loading: false, rows: [] }); });
  }, [toast]);
  const loadLines = useCallback(() => {
    setLines((s) => ({ ...s, loading: true }));
    masterService.lines(ouFilter || null).then((rows) => setLines({ loading: false, rows }))
      .catch((e) => { toast.error(e); setLines({ loading: false, rows: [] }); });
  }, [toast, ouFilter]);

  useEffect(() => { loadDesignations(); }, [loadDesignations]);
  useEffect(() => { loadLines(); }, [loadLines]);
  useEffect(() => { lookupService.operatingUnits({}).then(setOus).catch((e) => toast.error(e)); }, [toast]);

  const toggleDesignation = async (d) => {
    const next = Number(d.active) === 1 ? 2 : 1;
    const ok = await confirm({
      title: next === 2 ? 'Disable designation' : 'Enable designation',
      message: next === 2
        ? `Disable "${d.description}"? ${d.users} user(s) keep it; it will no longer be offered when creating or changing users.`
        : `Enable "${d.description}" for new assignments?`,
      confirmText: next === 2 ? 'Disable' : 'Enable', tone: next === 2 ? 'danger' : 'primary',
    });
    if (!ok) return;
    setBusy(`d${d.code}`);
    try { await masterService.setDesignationActive(d.code, next); toast.success(next === 2 ? 'Designation disabled.' : 'Designation enabled.'); loadDesignations(); }
    catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  const saveLine = async () => {
    if (!editor.ouId) { toast.warning('Please select the operating unit.'); return; }
    if (!String(editor.description || '').trim()) { toast.warning('Please enter the line name.'); return; }
    setEditor((e) => ({ ...e, saving: true }));
    try { await masterService.saveLine(editor); toast.success('Line saved.'); setEditor(null); loadLines(); }
    catch (e) { toast.error(e); setEditor((x) => ({ ...x, saving: false })); }
  };

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-database" title="Master Maintenance" subtitle="Designations and lines used by User Maintenance and Release Strategy"
        breadcrumb={['Administration', 'Master Maintenance']}
        actions={tab === 'lines' && (
          <button className="btn btn-primary" disabled={!canEdit} onClick={() => setEditor({ ouId: ouFilter || '', description: '', active: 1, saving: false })}>
            <i className="fa-solid fa-plus me-1" />New Line
          </button>
        )} />

      <TabNav active={tab} onChange={setTab} tabs={[
        { key: 'designations', label: 'Designations', icon: 'fa-regular fa-id-badge', badge: designations.rows.filter((d) => Number(d.active) === 2).length || null },
        { key: 'lines', label: 'Lines', icon: 'fa-solid fa-industry' },
      ]} />

      <div className="card nfa-card mt-3">
        <div className="card-body p-0">
          {tab === 'designations' ? (
            <DataTable loading={designations.loading} rows={designations.rows} rowKey={(r) => r.code} defaultSort={{ key: 'code', dir: 1 }} pageSize={15}
              emptyTitle="No designations" emptyIcon="fa-regular fa-id-badge"
              columns={[
                { key: 'description', header: 'Designation', render: (r) => <span className="fw-semibold">{r.description}</span> },
                { key: 'users', header: 'Users', className: 'text-end' },
                { key: 'active', header: 'Status', render: (r) => <ActiveChip active={r.active} /> },
                { key: 'act', header: '', sortable: false, className: 'text-end', render: (r) => (
                  <LoadingButton loading={busy === `d${r.code}`} disabled={!canEdit} onClick={() => toggleDesignation(r)}
                    className={`btn btn-sm ${Number(r.active) === 1 ? 'btn-outline-danger' : 'btn-outline-success'}`}
                    icon={Number(r.active) === 1 ? 'fa-solid fa-ban' : 'fa-solid fa-check'}>
                    {Number(r.active) === 1 ? 'Disable' : 'Enable'}
                  </LoadingButton>
                ) },
              ]} />
          ) : (
            <DataTable loading={lines.loading} rows={lines.rows} rowKey={(r) => r.code} defaultSort={{ key: 'code', dir: 1 }} pageSize={15}
              emptyTitle="No lines" emptyMessage="Add the lines of each operating unit with New Line." emptyIcon="fa-solid fa-industry"
              toolbar={(
                <div style={{ minWidth: 260 }}>
                  <SelectInput value={ouFilter} onChange={setOuFilter} options={ous} placeholder="All operating units" />
                </div>
              )}
              columns={[
                { key: 'ouName', header: 'Operating Unit' },
                { key: 'description', header: 'Line', render: (r) => <span className="fw-semibold">{r.description}</span> },
                { key: 'users', header: 'Users', className: 'text-end' },
                { key: 'routings', header: 'Release strategies', className: 'text-end', hideOnMobile: true },
                { key: 'active', header: 'Status', render: (r) => <ActiveChip active={r.active} /> },
                { key: 'act', header: '', sortable: false, className: 'text-end', render: (r) => (
                  <button className="btn btn-sm btn-outline-primary" disabled={!canEdit} onClick={() => setEditor({ ...r, saving: false })}>
                    <i className="fa-regular fa-pen-to-square me-1" />Edit
                  </button>
                ) },
              ]} />
          )}
        </div>
      </div>

      <Modal show={!!editor} onClose={() => setEditor(null)} icon="fa-solid fa-industry" title={editor?.code ? `Edit Line · ${editor.description}` : 'New Line'}
        footer={editor && <>
          <button className="btn btn-light" onClick={() => setEditor(null)}>Close</button>
          <LoadingButton loading={editor.saving} icon="fa-regular fa-floppy-disk" onClick={saveLine}>Save</LoadingButton>
        </>}>
        {editor && (
          <div className="row g-3">
            {editor.code && (editor.users > 0 || editor.routings > 0) && (
              <div className="col-12"><div className="alert alert-info small py-2 mb-0">
                <i className="fa-solid fa-circle-info me-1" />Assigned to {editor.users} user(s) and {editor.routings} release strateg(ies): the operating unit cannot be changed.
              </div></div>
            )}
            <div className="col-12"><FormField label="Operating Unit" required>
              <SelectInput value={editor.ouId} onChange={(v) => setEditor((e) => ({ ...e, ouId: v }))} options={ous}
                disabled={!!editor.code && (editor.users > 0 || editor.routings > 0)} />
            </FormField></div>
            <div className="col-12 col-md-8"><FormField label="Line" required htmlFor="ln-desc">
              <input id="ln-desc" className="form-control" maxLength={150} value={editor.description}
                onChange={(e) => setEditor((x) => ({ ...x, description: e.target.value }))} />
            </FormField></div>
            <div className="col-12 col-md-4"><FormField label="Status" required>
              <SelectInput value={editor.active} onChange={(v) => setEditor((e) => ({ ...e, active: Number(v) }))} options={ACTIVE} placeholder="SELECT" />
            </FormField></div>
            {Number(editor.active) === 2 && <div className="col-12 small text-body-secondary"><i className="fa-solid fa-circle-info me-1" />Inactive lines stay on existing users and release strategies but are not offered for new ones.</div>}
          </div>
        )}
      </Modal>
    </div>
  );
}
