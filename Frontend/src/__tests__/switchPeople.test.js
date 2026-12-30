import { describe, expect, it } from 'vitest';
import { switchPeople } from '../pages/admin/routing/SwitchPersonList';

const p = (value, o) => ({ value, ouId: 11, kind: 'OU approver', active: true, pending: false, strategyOus: [], ...o });
const people = [p(1), p(2, { ouId: 12 }), p(3, { ouId: 12, kind: 'Universal approver' }), p(4, { active: false, strategyOus: [11] }), p(5, { kind: '', pending: true }), p(6, { ouId: 12, strategyOus: [11, 12] })];
const ids = (ou, present) => switchPeople(people, ou, present).map((x) => x.value).join(',');

describe('list boxes of Switch Approver', () => {
  it('offers active approvers of the unit and universal approvers as new approver', () => { expect(ids(11, false)).toBe('1,3'); expect(ids(0, false)).toBe('1,2,3,6'); });
  it('offers people of the release strategies as present approver, also when they have left', () => { expect(ids(11, true)).toBe('4,5,6'); expect(ids(12, true)).toBe('6'); });
});
