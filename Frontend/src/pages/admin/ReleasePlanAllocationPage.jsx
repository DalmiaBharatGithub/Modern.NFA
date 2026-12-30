import { useCallback, useEffect, useRef, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import Modal from '../../components/common/Modal';
import TabNav from '../../components/common/TabNav';
import EmptyState from '../../components/common/EmptyState';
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
 * Search strategies -> Search Result (one line per NR_CODE) -> click a line -> Members (users who have it, remove) and
 * Available Users (users of the operating unit who do not have it, allocate).
 */
export default function ReleasePlanAllocationPage() {
  useDocumentTitle('Release Strategy Allocation');
  const toast = useToast();
  const confirm = useConfirm();

  const [lk, setLk] = useState({ businesses: [], ous: [], depts: [], docTypes: [], budgets: [] });
  const [filter, setFilter] = useState(EMPTY_FILTER);
  const [strategies, setStrategies] = useState(null);   // null = not searched yet
  const [searching, setSearching] = useState(false);
  const [tab, setTab] = useState('result');
  const [strategy, setStrategy] = useState(null);       // the line clicked in Search Result
  const [members, setMembers] = useState(null);         // null = loading
  const [candidates, setCandidates] = useState(null);
  const [busyUser, setBusyUser] = useState(0);
  const request = useRef(0);                            // only the answer of the last click is shown

  const [approverModal, setApproverModal] = useState({ open: false, code: 0, rows: null });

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

  const loadUsers = useCallback(async (code) => {
    const mine = ++request.current;
    const [m, c] = await Promise.allSettled([releasePlanService.members(code), releasePlanService.candidates(code)]);
    if (mine !== request.current) return;
    if (m.status === 'rejected' || c.status === 'rejected') toast.error((m.reason || c.reason)?.message || 'Could not load the users of this release strategy.');
    setMembers(m.status === 'fulfilled' ? m.value : []);
    setCandidates(c.status === 'fulfilled' ? c.value : []);
  }, [toast]);

  const openStrategy = (row) => {
    setTab('members');
    if (strategy?.code === row.code) return;
    setStrategy(row); setMembers(null); setCandidates(null);
    loadUsers(row.code);
  };
  const reset = () => { request.current += 1; setStrategy(null); setMembers(null); setCandidates(null); setTab('result'); };

  const setF = (k) => (v) => setFilter((x) => ({ ...x, [k]: v, ...(k === 'businessId' ? { ouId: '' } : {}) }));

  // ---- search strategies ----------------------------------------------------
  const search = async () => {
    if (!filter.businessId || !filter.ouId) { toast.error('Please select the business and operating unit.'); return; }
    setSearching(true); setStrategies(null); reset();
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

  // ---- members --------------------------------------------------------------
  const allocate = async (u) => {
    if (u.presentCode && !(await confirm({ title: 'Replace release strategy', tone: 'primary', confirmText: 'Replace',
      message: `${u.name} has release strategy ${u.presentCode} for ${strategy.docTypeName} / ${strategy.budgetName}. Replace it by ${strategy.code}?` }))) return;
    setBusyUser(u.userId);
    try {
      const msg = await releasePlanService.allocate(strategy.code, u.userId);
      if (typeof msg === 'string' && msg.includes('not used')) toast.warning(msg); else toast.success(typeof msg === 'string' ? msg : 'Allocated.');
      await loadUsers(strategy.code);
    } catch (e) { toast.error(e?.message || 'Allocation failed.'); } finally { setBusyUser(0); }
  };

  const removeMember = async (u) => {
    const yes = await confirm({ title: 'Remove member', confirmText: 'Remove', danger: true,
      message: `Remove release strategy ${strategy.code} from ${u.name}?${u.fromUserMaster ? ' The Release Strategy ID in User Maintenance is cleared too.' : ''} NFAs submitted already are not changed.` });
    if (!yes) return;
    setBusyUser(u.userId);
    try { await releasePlanService.removeMember(strategy.code, u.userId); toast.success(`${u.name} was removed from release strategy ${strategy.code}.`); await loadUsers(strategy.code); }
    catch (e) { toast.error(e?.message || 'Could not remove the member.'); } finally { setBusyUser(0); }
  };

  const strategyCols = [
    { key: 'code', header: 'Strategy', render: (r) => <button type="button" className="btn btn-link btn-sm p-0 fw-semibold" title="Show the members">{r.code}</button> },
    { key: 'business', header: 'Business', hideOnMobile: true },
    { key: 'ou', header: 'Operating Unit' },
    { key: 'prg', header: 'Department', hideOnMobile: true },
    { key: 'docTypeName', header: 'Document Type' },
    { key: 'budgetName', header: 'Budget', hideOnMobile: true },
    { key: 'levels', header: 'Levels', hideOnMobile: true },
    {
      key: 'actions', header: '', sortable: false, render: (r) => (
        <div className="text-end">
          <button type="button" className="btn btn-sm btn-outline-secondary" onClick={(e) => { e.stopPropagation(); viewApprovers(r.code); }}>
            <i className="fa-solid fa-users me-1" />View approvers
          </button>
        </div>
      ),
    },
  ];

  const person = { key: 'name', header: 'Name / e-Mail', sortValue: (r) => `${r.name} ${r.email} ${r.code}`, render: (r) => <><div className="fw-semibold">{r.name}{r.active === false && <span className="badge text-bg-secondary ms-2">Inactive</span>}</div><div className="small text-break">{r.email || '-'}</div></> };
  const code = { key: 'code', header: 'Code', className: 'text-nowrap' };

  const memberCols = [
    code, person,
    { key: 'ou', header: 'OU / Department', sortValue: (r) => `${r.ou} ${r.prg}`, render: (r) => <><div>{r.ou || '-'}</div><div className="small text-body-secondary">{r.prg}</div></> },
    { key: 'allocatedOn', header: 'Allocated', sortValue: (r) => `${r.allocatedOn} ${r.allocatedBy}`, render: (r) => (r.fromAllocation ? <><div className="text-nowrap">{r.allocatedOn || '-'}</div><div className="small text-body-secondary">{r.allocatedBy}</div></> : <span className="small">Release Strategy ID in User Maintenance</span>) },
    { key: 'problem', header: 'Status', sortValue: (r) => r.problem || r.note || '', render: (r) => (r.problem ? <span className="small text-danger">Not used: {r.problem}</span> : <><span className="badge text-bg-success">Used</span>{r.note && <div className="small text-body-secondary">{r.note}</div>}</>) },
    { key: 'actions', header: '', sortable: false, className: 'text-end', render: (r) => <button type="button" className="btn btn-sm btn-outline-danger" disabled={!!busyUser} onClick={() => removeMember(r)}><i className="fa-solid fa-trash-can me-1" />Remove</button> },
  ];

  const candidateCols = [
    code, person,
    { key: 'ou', header: 'OU / Department', sortValue: (r) => `${r.ou} ${r.prg}`, render: (r) => <><div>{r.ou || '-'}</div><div className="small text-body-secondary">{r.prg}</div></> },
    { key: 'ownUnit', header: 'Unit of the user', sortValue: (r) => (r.ownUnit ? 'Own unit' : 'Unit access'), render: (r) => (r.ownUnit ? 'Own unit' : <><div>Unit access</div><div className="small text-danger">Not used for NFAs, because the own unit is another one</div></>) },
    { key: 'presentCode', header: 'Present strategy', render: (r) => r.presentCode || '-' },
    { key: 'actions', header: '', sortable: false, className: 'text-end', render: (r) => <button type="button" className="btn btn-sm btn-primary" disabled={!!busyUser} onClick={() => allocate(r)}><i className="fa-solid fa-user-plus me-1" />Allocate</button> },
  ];

  const selectedInfo = strategy && (
    <div className="px-3 py-2 border-bottom small"><strong>Strategy {strategy.code}</strong> · {strategy.docTypeName} · {strategy.budgetName} · {strategy.business} · {strategy.ou} · {strategy.prg}</div>
  );
  const users = (rows, columns, empty) => (!strategy
    ? <EmptyState title="No release strategy selected" message="Click a line in Search Result." icon="fa-solid fa-hand-pointer" />
    : <>{selectedInfo}<DataTable key={`${tab}-${strategy.code}`} rows={rows || []} loading={rows === null} pageSize={15} rowKey={(r) => r.userId} columns={columns} emptyTitle={empty} /></>);

  return (
    <div>
      <PageHeader title="Release Strategy Allocation" icon="fa-solid fa-user-shield"
        subtitle="Allocate a release strategy to a user. A standard NFA uses the strategy allocated to its creator, when it is for the unit of the creator. The department may be another one." />

      {/* --- Search strategies --- */}
      <div className="nfa-card p-3 mb-3">
        <div className="row g-2 align-items-end">
          <div className="col-12 col-sm-6 col-xl-3"><FormField label="Business" required><SelectInput value={filter.businessId} onChange={setF('businessId')} options={lk.businesses} placeholder="SELECT" /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-3"><FormField label="Operating Unit" required><SelectInput value={filter.ouId} onChange={setF('ouId')} options={lk.ous} placeholder="SELECT" disabled={!filter.businessId} /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-2"><FormField label="Department"><SelectInput value={filter.prgId} onChange={setF('prgId')} options={lk.depts} placeholder="ALL" /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-2"><FormField label="Document Type"><SelectInput value={filter.docType} onChange={setF('docType')} options={lk.docTypes} placeholder="ALL" /></FormField></div>
          <div className="col-12 col-sm-6 col-xl-2"><FormField label="Budget"><SelectInput value={filter.budget} onChange={setF('budget')} options={lk.budgets} placeholder="ALL" /></FormField></div>
        </div>
        <div className="mt-3 d-flex gap-2">
          <LoadingButton loading={searching} icon="fa-solid fa-magnifying-glass" onClick={search}>Search strategies</LoadingButton>
          <button type="button" className="btn btn-outline-secondary" onClick={() => { setFilter(EMPTY_FILTER); setStrategies(null); reset(); }}>Clear</button>
        </div>
      </div>

      {/* --- Search result, members, available users --- */}
      <div className="nfa-card p-0">
        <TabNav active={tab} onChange={setTab} tabs={[
          { key: 'result', label: 'Search Result', icon: 'fa-solid fa-route', badge: strategies?.length },
          { key: 'members', label: 'Members', icon: 'fa-solid fa-user-check', badge: members?.length },
          { key: 'available', label: 'Available Users', icon: 'fa-solid fa-user-plus', badge: candidates?.length },
        ]} />
        <div hidden={tab !== 'result'}>{searching ? <LoadingBlock rows={4} /> : strategies === null
          ? <EmptyState title="No search yet" message="Select the business and operating unit above and click Search strategies." icon="fa-solid fa-magnifying-glass" />
          : <DataTable rows={strategies} pageSize={10} rowKey={(r) => r.code} columns={strategyCols} onRowClick={openStrategy} rowClass={(r) => `nfa-clickable ${r.code === strategy?.code ? 'nfa-selected' : ''}`} emptyTitle="No release strategy found for this combination." />}</div>
        {tab === 'members' && users(members, memberCols, 'No user has this release strategy')}
        {tab === 'available' && users(candidates, candidateCols, 'No other user of this operating unit')}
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
    </div>
  );
}
