import { describe, expect, it } from 'vitest';
import { EMPTY_SWITCH_FILTER, applySwitchFilter, filterOptions } from '../pages/admin/routing/switchFilters';

const lists = filterOptions({ ous: [{ value: 11 }, { value: 12 }], departments: [{ value: 201 }], lines: [{ value: 5 }], docTypes: [{ value: 103 }], plans: [{ value: 1 }, { value: 2 }] });
const rows = [
  { id: 1, ouId: 11, prgCode: 201, lineId: 0, docType: 103, budgetFlag: 1, pending: true },
  { id: 2, ouId: 12, prgCode: 201, lineId: 5, docType: 103, budgetFlag: 2, pending: false },
  { id: 3, ouId: 11, prgCode: 999, lineId: 0, docType: 103, budgetFlag: 1, pending: false },
];
const ids = (f, documents) => applySwitchFilter(rows, { ...EMPTY_SWITCH_FILTER, ...f }, lists, documents).map((r) => r.id).join(',');

describe('filters of Switch Approver', () => {
  it('shows everything at first, also a department that is no longer in the master', () => expect(ids({}, true)).toBe('1,2,3'));
  it('combines the checked values of several filters', () => { expect(ids({ ous: [11], plans: ['1'] })).toBe('1,3'); expect(ids({ ous: [11, 12], departments: [201] })).toBe('1,2'); });
  it('finds rows without a line', () => { expect(ids({ lines: [0] })).toBe('1,3'); expect(ids({ lines: [5] })).toBe('2'); });
  it('shows nothing when nothing is checked', () => expect(ids({ docTypes: [] })).toBe(''));
  it('uses the status for approval documents only', () => { expect(ids({ statuses: ['PENDING'] }, true)).toBe('1'); expect(ids({ statuses: ['PENDING'] })).toBe('1,2,3'); });
});
