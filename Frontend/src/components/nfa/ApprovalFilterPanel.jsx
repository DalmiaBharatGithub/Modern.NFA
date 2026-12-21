import { useEffect, useState } from 'react';
import { lookupService } from '../../services/lookupService';
import { SelectInput } from '../common/FormField';
import { MONTHS } from '../../utils/constants';

export const emptyApprovalFilters = { financialYear: '', month: '', nfaType: '', operatingUnit: '', department: '', documentType: '', documentNo: '', proposal: '' };

/** Advance filter used by nfaApproval.aspx and mpReview.aspx (FY, month, NFA type, OU, department, doc type, number, text). */
export default function ApprovalFilterPanel({ show, value, onChange, onApply, onClose, proposalMin = 10 }) {
  const [opts, setOpts] = useState({ fy: [], types: [], ous: [], depts: [], docTypes: [] });
  useEffect(() => {
    Promise.all([lookupService.financialYears(), lookupService.nfaTypes(), lookupService.operatingUnits(), lookupService.departments(), lookupService.allDocumentTypes()])
      .then(([fy, types, ous, depts, docTypes]) => setOpts({ fy, types, ous, depts, docTypes })).catch(() => {});
  }, []);
  if (!show) return null;
  const set = (k) => (v) => onChange({ ...value, [k]: v, ...(k === 'nfaType' ? { documentType: '' } : {}) });

  return (
    <div className="card nfa-filter-card mb-3">
      <div className="card-header d-flex justify-content-between align-items-center">
        <span><i className="fa-solid fa-filter me-2" />Advance filter</span>
        <button type="button" className="btn-close" aria-label="Close filter" onClick={onClose} />
      </div>
      <div className="card-body">
        <div className="row g-2">
          <div className="col-6 col-md-4 col-xl-2"><SelectInput value={value.financialYear} onChange={set('financialYear')} options={opts.fy} placeholder="Financial Year" /></div>
          <div className="col-6 col-md-4 col-xl-2">
            {/* Legacy chkFY(): month needs a financial year */}
            <SelectInput value={value.month} onChange={set('month')} options={MONTHS} placeholder="Month" disabled={!value.financialYear} />
          </div>
          <div className="col-6 col-md-4 col-xl-2"><SelectInput value={value.nfaType} onChange={set('nfaType')} options={opts.types} placeholder="NFA Type" /></div>
          <div className="col-6 col-md-4 col-xl-2"><SelectInput value={value.operatingUnit} onChange={set('operatingUnit')} options={opts.ous} placeholder="Operating Unit" /></div>
          <div className="col-6 col-md-4 col-xl-2"><SelectInput value={value.department} onChange={set('department')} options={opts.depts} placeholder="Department" /></div>
          <div className="col-6 col-md-4 col-xl-2"><SelectInput value={value.documentType} onChange={set('documentType')} options={opts.docTypes} placeholder="Document Type" /></div>
          <div className="col-12 col-md-4"><input className="form-control" placeholder="Fill the last segment of the document no." value={value.documentNo} onChange={(e) => set('documentNo')(e.target.value)} /></div>
          <div className="col-12 col-md-8"><input className="form-control" placeholder={`Type & search using NFA description (minimum ${proposalMin} characters)`} value={value.proposal} onChange={(e) => set('proposal')(e.target.value)} /></div>
        </div>
        <div className="d-flex gap-2 justify-content-end mt-3">
          <button type="button" className="btn btn-light" onClick={() => onChange(emptyApprovalFilters)}><i className="fa-solid fa-rotate-left me-1" />Reset</button>
          <button type="button" className="btn btn-primary" onClick={onApply}><i className="fa-solid fa-magnifying-glass me-1" />Search</button>
        </div>
      </div>
    </div>
  );
}
