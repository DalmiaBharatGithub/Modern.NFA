import { useCallback, useEffect, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import Modal from '../../components/common/Modal';
import { LoadingBlock } from '../../components/common/Loader';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { releasePlanService } from '../../services/releasePlanService';
import { userMasterService } from '../../services/userMasterService';
import { lookupService } from '../../services/lookupService';
import { routingService } from '../../services/routingService';

const EMPTY_FILTER = { businessId: '', ouId: '', prgId: '', docType: '', budget: '' };

/**
 * Release Strategy Allocation (NFA_USER_RELEASE_PLANS). Part 1 of the mandatory release-strategy validation:
 * a standard NFA uses the strategy allocated to its creator here, not the raw NFA_ROUTING combination.
 * Search strategies -> (optionally view their approvers) -> allocate to a user searched by name / e-mail.
 */
export default function ReleasePlanAllocationPage() {
  useDocumentTitle('Release Strategy Allocation');
  const toast = useToast();
  const confirm = useConfirm();

  const [lk, setLk] = useState({ businesses: [], ous: [], depts: [], docTypes: [], budgets: [] });
  const [filter, setFilter] = useState(EMPTY_FILTER);
  const [strategies, setStrategies] = useState(null);   // null = not searched yet
  const [searching, setSearching] = useState(false);
  const [allocations, setAllocations] = useState(null);

  const [approverModal, setApproverModal] = useState({ open: false, code: 0, rows: null });
  const [alloc, setAlloc] = useState({ open: false, strategy: null, search: '', users: null, selected: null, saving: false, searching: false });

  // ---- reference data -------------------------------------------------------
  useEffect(() => {
    Promise.all([userMasterService.businesses(), lookupService.departments(), lookupService.allDocumentTypes(), routingService.budgetTypes()])
      .then(([businesses, depts, docTypes, budgets]) => setLk((s) => ({ ...s, businesses, depts, docTypes, budgets })))
      .catch(() => toast.error('Could not load the reference lists.'));
  }, [toast]);

  useEffect(() => {
    if (!filter.businessId) { setLk((s) => ({ ...s, ous: [] })); return; }
    lookupService.operatingUnits({ businessId: filter.businessId })
      .then((ous) => setLk((s) => ({ ...s, ous }))).catch(() => {});
  }, [filter.businessId]);

  const loadAllocations = useCallback(async () => {
    setAllocations(null);
    try { setAllocations(await releasePlanService.allocations(0)); }
    catch (e) { toast.error(e?.message || 'Could not load allocations.'); setAllocations([]); }
  }, [toast]);

  useEffect(() => { loadAllocations(); }, [loadAllocations]);

  const setF = (k) => (v) => setFilter((x) => ({ ...x, [k]: v, ...(k === 'businessId' ? { ouId: '' } : {}) }));

  const label = (opts, v) => opts.find((o) => String(o.value) === String(v))?.label || '';

  // ---- search strategies ----------------------------------------------------
  const search = async () => {
    if (!filter.businessId || !filter.ouId) { toast.error('Please select the business and operating unit.'); return; }
    setSearching(true); setStrategies(null);
    try {
      const rows = await releasePlanService.strategies({
        businessId: Number(filter.businessId), ouId: Number(filter.ouId),
        prgId: filter.prgId ? Number(filter.prgId) : undefined,
        docType: filter.docType ? Number(filter.docType) : undefined,
        budget: filter.budget ? Number(filter.budget) : undefined,
      });
      setStrategies(rows);
      if (rows.length === 0) toast.info('No release strategy found for this combination.');
    } catch (e) { toast.error(e?.message || 'Search failed.'); setStrategies([]); }
    finally { setSearching(false); }
  };

  // ---- view approvers -------------------------------------------------------
  const viewApprovers = async (code) => {
    setApproverModal({ open: true, code, rows: null });
    try { setApproverModal({ open: true, code, rows: await releasePlanService.approvers(code) }); }
    catch (e) { toast.error(e?.message || 'Could not load approvers.'); setApproverModal({ open: true, code, rows: [] }); }
  };

  // ---- allocate -------------------------------------------------------------
  const openAllocate = (strategy) => setAlloc({ open: true, strategy, search: '', users: null, selected: null, saving: false, searching: false });

  const searchUsers = async () => {
    setAlloc((a) => ({ ...a, searching: true, users: null, selected: null }));
    try {
      const users = await releasePlanService.users(alloc.search);
      setAlloc((a) => ({ ...a, users, searching: false }));
    } catch (e) { toast.error(e?.message || 'User search failed.'); setAlloc((a) => ({ ...a, users: [], searching: false })); }
  };

  const doAllocate = async () => {
    if (!alloc.selected) { toast.error('Please select a user.'); return; }
    setAlloc((a) => ({ ...a, saving: true }));
    try {
      const msg = await releasePlanService.allocate(alloc.strategy.code, alloc.selected.userId);
      toast.success(typeof msg === 'string' ? msg : 'Allocated.');
      setAlloc({ open: false, strategy: null, search: '', users: null, selected: null, saving: false, searching: false });
      loadAllocations();
    } catch (e) { toast.error(e?.message || 'Allocation failed.'); setAlloc((a) => ({ ...a, saving: false })); }
  };

  const removeAllocation = async (row) => {
    const yes = await confirm({ title: 'Remove allocation', message: `Remove ${row.docTypeName} / ${row.budgetName} (strategy ${row.code}) from ${row.userName}?`, confirmText: 'Remove', danger: true });
    if (!yes) return;
    try { await releasePlanService.deallocate(row.id); toast.success('Allocation removed.'); loadAllocations(); }
    catch (e) { toast.error(e?.message || 'Could not remove allocation.'); }
  };

  const strategyCols = [
    { key: 'code', header: 'Strategy', render: (r) => <span className="fw-semibold">{r.code}</span> },
    { key: 'business', header: 'Business', hideOnMobile: true },
    { key: 'ou', header: 'Operating Unit' },
    { key: 'prg', header: 'PR Group', hideOnMobile: true },
    { key: 'docTypeName', header: 'Document Type' },
    { key: 'budgetName', header: 'Budget', hideOnMobile: true },
    { key: 'levels', header: 'Levels', hideOnMobile: true },
    {
      key: 'actions', header: '', sortable: false, render: (r) => (
        <div className="d-flex gap-2 justify-content-end">
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => viewApprovers(r.code)}>
            <i className="fa-solid fa-users me-1" />Approvers
          </button>
          <button type="button" className="btn btn-sm btn-primary" onClick={() => openAllocate(r)}>
            <i className="fa-solid fa-user-plus me-1" />Allocate
          </button>
        </div>
      ),
    },
  ];

  const allocationCols = [
    { key: 'userName', header: 'User', render: (r) => <span>{r.userName}{r.userCode ? <span className="text-body-secondary"> ({r.userCode})</span> : null}</span> },
    { key: 'docTypeName', header: 'Document Type' },
    { key: 'budgetName', header: 'Budget' },
    { key: 'code', header: 'Strategy', hideOnMobile: true },
    { key: 'createdOn', header: 'Allocated On', hideOnMobile: true },
    {
      key: 'actions', header: '', sortable: false, render: (r) => (
        <div className="text-end">
          <button type="button" className="btn btn-sm btn-outline-danger" onClick={() => removeAllocation(r)}>
            <i className="fa-solid fa-trash-can me-1" />Remove
          </button>
        </div>
      ),
    },
  ];

  return (
    <div>
      <PageHeader title="Release Strategy Allocation" icon="fa-solid fa-user-shield"
        subtitle="Allocate a release strategy to a user. A standard NFA uses the strategy allocated to its creator; without one it shows 'Release strategy not present'." />

      {/* --- Search strategies --- */}
      <div className="nfa-card p-3 mb-3">
        <div className="row g-2 align-items-end">
          <div className="col-12 col-sm-6 col-xl-3"><FormField label="Business" required><SelectInput value={filter.businessId} onChange={setF('businessId')} options={lk.businesses} placeholder="SELECT" /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-3"><FormField label="Operating Unit" required><SelectInput value={filter.ouId} onChange={setF('ouId')} options={lk.ous} placeholder="SELECT" disabled={!filter.businessId} /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-2"><FormField label="PR Group"><SelectInput value={filter.prgId} onChange={setF('prgId')} options={lk.depts} placeholder="ALL" /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-2"><FormField label="Document Type"><SelectInput value={filter.docType} onChange={setF('docType')} options={lk.docTypes} placeholder="ALL" /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-2"><FormField label="Budget"><SelectInput value={filter.budget} onChange={setF('budget')} options={lk.budgets} placeholder="ALL" /></FormField></div>
        </div>
        <div className="mt-3 d-flex gap-2">
          <LoadingButton loading={searching} icon="fa-solid fa-magnifying-glass" onClick={search}>Search strategies</LoadingButton>
          <button type="button" className="btn btn-outline-secondary" onClick={() => { setFilter(EMPTY_FILTER); setStrategies(null); }}>Clear</button>
        </div>
      </div>

      {strategies !== null && (
        <div className="nfa-card p-0 mb-4">
          <div className="p-3 border-bottom fw-semibold"><i className="fa-solid fa-route me-2" />Matching release strategies</div>
          {searching ? <LoadingBlock rows={4} /> : strategies.length === 0 ? (
            <div className="p-4 text-center text-body-secondary">No release strategy found for this combination.</div>
          ) : <DataTable rows={strategies} pageSize={10} rowKey={(r) => r.code} columns={strategyCols} />}
        </div>
      )}

      {/* --- Existing allocations --- */}
      <div className="nfa-card p-0">
        <div className="p-3 border-bottom fw-semibold d-flex justify-content-between align-items-center">
          <span><i className="fa-solid fa-list-check me-2" />Current allocations</span>
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={loadAllocations}><i className="fa-solid fa-rotate me-1" />Refresh</button>
        </div>
        {allocations === null ? <LoadingBlock rows={5} /> : allocations.length === 0 ? (
          <div className="p-4 text-center text-body-secondary">No allocations yet. Standard NFAs will show "Release strategy not present" until a strategy is allocated.</div>
        ) : <DataTable rows={allocations} pageSize={15} rowKey={(r) => r.id} columns={allocationCols} />}
      </div>

      {/* --- View approvers modal --- */}
      <Modal show={approverModal.open} onClose={() => setApproverModal({ open: false, code: 0, rows: null })}
        title={`Approvers · Strategy ${approverModal.code}`} icon="fa-solid fa-users" size="lg">
        {approverModal.rows === null ? <LoadingBlock rows={4} /> : approverModal.rows.length === 0 ? (
          <p className="text-body-secondary mb-0">No approvers found for this strategy.</p>
        ) : (
          <div className="table-responsive">
            <table className="table table-sm mb-0">
              <thead><tr><th>Level</th><th>Approver</th><th>Code</th><th>E-mail</th><th className="text-end">DoA Limit</th></tr></thead>
              <tbody>
                {approverModal.rows.map((a) => (
                  <tr key={`${a.level}-${a.approverId}`}>
                    <td>{a.level}</td><td>{a.name}</td><td>{a.code}</td><td className="text-break">{a.email}</td>
                    <td className="text-end">{a.doaAmount ? Number(a.doaAmount).toLocaleString() : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Modal>

      {/* --- Allocate modal --- */}
      <Modal show={alloc.open} onClose={() => setAlloc((a) => ({ ...a, open: false }))}
        title={alloc.strategy ? `Allocate strategy ${alloc.strategy.code}` : 'Allocate'} icon="fa-solid fa-user-plus" size="lg"
        footer={(
          <>
            <button type="button" className="btn btn-outline-secondary" onClick={() => setAlloc((a) => ({ ...a, open: false }))}>Cancel</button>
            <LoadingButton loading={alloc.saving} icon="fa-solid fa-check" onClick={doAllocate} disabled={!alloc.selected}>Allocate</LoadingButton>
          </>
        )}>
        {alloc.strategy && (
          <div className="alert alert-light border small mb-3">
            <div><strong>Strategy {alloc.strategy.code}</strong> · {alloc.strategy.docTypeName} · {alloc.strategy.budgetName}</div>
            <div className="text-body-secondary">{alloc.strategy.business} · {alloc.strategy.ou} · {alloc.strategy.prg}</div>
          </div>
        )}
        <div className="input-group mb-3">
          <input type="text" className="form-control" placeholder="Search user by name, e-mail or code" value={alloc.search}
            onChange={(e) => setAlloc((a) => ({ ...a, search: e.target.value }))}
            onKeyDown={(e) => { if (e.key === 'Enter') searchUsers(); }} />
          <LoadingButton loading={alloc.searching} icon="fa-solid fa-magnifying-glass" onClick={searchUsers}>Search</LoadingButton>
        </div>
        {alloc.selected && (
          <div className="alert alert-success py-2 small mb-3">
            Selected: <strong>{alloc.selected.name}</strong> ({alloc.selected.code}) · {alloc.selected.email}
          </div>
        )}
        {alloc.users === null ? null : alloc.users.length === 0 ? (
          <p className="text-body-secondary small mb-0">No active users match that search.</p>
        ) : (
          <div className="table-responsive" style={{ maxHeight: 320, overflowY: 'auto' }}>
            <table className="table table-sm table-hover mb-0">
              <thead><tr><th>Name</th><th>Code</th><th>E-mail</th><th>OU</th><th /></tr></thead>
              <tbody>
                {alloc.users.map((u) => (
                  <tr key={u.userId} className={alloc.selected?.userId === u.userId ? 'table-primary' : ''}>
                    <td>{u.name}</td><td>{u.code}</td><td className="text-break">{u.email}</td><td>{u.ou}</td>
                    <td className="text-end">
                      <button type="button" className="btn btn-sm btn-outline-primary" onClick={() => setAlloc((a) => ({ ...a, selected: u }))}>
                        {alloc.selected?.userId === u.userId ? 'Selected' : 'Select'}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Modal>
    </div>
  );
}
