import MultiSelect from '../common/MultiSelect';
import FormField from '../common/FormField';
import LoadingButton from '../common/LoadingButton';
import { MONTHS } from '../../utils/constants';

export const DATE_TYPES = [
  { value: 1, label: 'Submitted Dates' },
  { value: 2, label: 'Received For Approval' },
  { value: 3, label: 'Action Dates' },
];

/** Canonical empty filter model shared by Find NFA and the Dashboard. */
export const EMPTY_FILTERS = {
  documentNos: '', proposal: '', dateType: [], fromDate: '', toDate: '', costFrom: '', costTo: '',
  financialYears: [], months: [], nfaTypes: [], documentTypes: [], statuses: [], plants: [],
  departments: [], creators: [], approvers: [], collaborators: [], reviewers: [],
};

/**
 * The shared NFA search/filter panel (NFA description, creation/received/action dates, FY, month,
 * document group, document type, status, OU, department, creators, approvers, collaborators, reviewers).
 * Used by Find NFA and the Dashboard so both filter identically.
 */
export default function NfaSearchFilters({ f, set, opts = {}, onSearch, onReset, loading }) {
  const ms = (k, label, options, ph) => (
    <div className="col-12 col-md-6 col-xl-12"><FormField label={label}><MultiSelect options={options || []} value={f[k]} onChange={set(k)} placeholder={ph} /></FormField></div>
  );
  return (
    <div className="card nfa-card nfa-filter-side">
      <div className="card-header d-flex justify-content-between">
        <span><i className="fa-solid fa-filter me-2" />Filters</span>
        <button className="btn btn-link btn-sm p-0" onClick={onReset}>Reset</button>
      </div>
      <div className="card-body">
        <div className="row g-3">
          <div className="col-12 col-md-6 col-xl-12"><FormField label="NFA number(s)" help="Last segment, comma separated"><input className="form-control" value={f.documentNos} onChange={(e) => set('documentNos')(e.target.value)} placeholder="e.g. 00121, 00124" /></FormField></div>
          <div className="col-12 col-md-6 col-xl-12"><FormField label="NFA description" help="Minimum 5 characters"><input className="form-control" value={f.proposal} onChange={(e) => set('proposal')(e.target.value)} placeholder="NFA Description" /></FormField></div>
          {ms('dateType', 'Date type', DATE_TYPES, 'Select Date Type')}
          <div className="col-12 col-md-6 col-xl-12"><FormField label="Date range"><div className="input-group"><input type="date" className="form-control" value={f.fromDate} onChange={(e) => set('fromDate')(e.target.value)} aria-label="From date" /><input type="date" className="form-control" value={f.toDate} onChange={(e) => set('toDate')(e.target.value)} aria-label="To date" /></div></FormField></div>
          <div className="col-12 col-md-6 col-xl-12"><FormField label="Cost range (₹ Lacs)"><div className="input-group"><input type="number" min="0" className="form-control" value={f.costFrom} onChange={(e) => set('costFrom')(e.target.value)} placeholder="min" /><input type="number" min="0" className="form-control" value={f.costTo} onChange={(e) => set('costTo')(e.target.value)} placeholder="max" /></div></FormField></div>
          {ms('financialYears', 'Financial year', opts.fy, 'Select Financial Year')}
          {ms('months', 'Month', MONTHS, 'Select Month')}
          {ms('nfaTypes', 'Document group', opts.types, 'Select Document Groups')}
          {ms('documentTypes', 'Document type', opts.docTypes, 'Select Document Type')}
          {ms('statuses', 'Status', opts.statuses, 'Select Status')}
          {ms('plants', 'Operating Unit', opts.ous, 'Select Operating Unit')}
          {ms('departments', 'Department', opts.depts, 'Select Department')}
          {ms('creators', 'Creators', opts.users, 'Select Creators')}
          {ms('approvers', 'Approvers', opts.users, 'Select Approvers')}
          {ms('collaborators', 'Collaborators', opts.users, 'Select Collaborators')}
          {ms('reviewers', 'Reviewers', opts.users, 'Select Reviewers')}
        </div>
      </div>
      <div className="card-footer d-grid"><LoadingButton loading={loading} icon="fa-solid fa-magnifying-glass" onClick={onSearch}>Search</LoadingButton></div>
    </div>
  );
}
