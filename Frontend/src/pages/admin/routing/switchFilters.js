/** Filters of Switch Approver. null = everything is checked (also rows whose code is no longer in a master); [] = nothing is checked. */
export const EMPTY_SWITCH_FILTER = { ous: null, departments: null, lines: null, docTypes: null, plans: null, statuses: null };
const FIELD = { ous: 'ouId', departments: 'prgCode', lines: 'lineId', docTypes: 'docType', plans: 'budgetFlag' };

export const filterOptions = (o) => ({
  ous: o?.ous || [], departments: o?.departments || [], lines: [{ value: 0, label: 'No line' }, ...(o?.lines || [])], docTypes: o?.docTypes || [], plans: o?.plans || [],
  statuses: [{ value: 'PENDING', label: 'Pending with the approver' }, { value: 'NOT_REACHED', label: 'Not reached yet' }],
});

/** Rows that match every filter; the status applies to approval documents only. */
export function applySwitchFilter(rows, filter, lists, documents = false) {
  const has = (key, value) => filter[key] === null || (lists[key].length > 0 && filter[key].some((v) => String(v) === String(value)));
  return rows.filter((r) => Object.entries(FIELD).every(([key, field]) => has(key, r[field] || 0)) && (!documents || has('statuses', r.pending ? 'PENDING' : 'NOT_REACHED')));
}
