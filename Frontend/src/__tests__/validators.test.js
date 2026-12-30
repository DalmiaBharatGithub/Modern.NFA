import { describe, it, expect } from 'vitest';
import { reviewTextError } from '../utils/validators';
import { notificationTarget } from '../routes/documentLinks';
import {
  validateComposeNfa, validateCommercialNfa, editLockMessage, validateAttachment, validateCollaboration,
  validateVendorAddress, validateApprovalAction, validateProposalSearch, sanitizeNumber,
} from '../utils/validators';

const longTitle = 'Installation of waste heat recovery';

describe('validateComposeNfa (mandatoryFields)', () => {
  it('requires title longer than 15 chars', () => {
    expect(validateComposeNfa({ title: 'short', cost: '1', docType: 1 })).toMatch(/minimum 15 char/);
    expect(validateComposeNfa({ title: '123456789012345', cost: '1', docType: 1 })).toMatch(/minimum 15 char/); // exactly 15 fails (<=15)
  });
  it('requires cost > 0', () => expect(validateComposeNfa({ title: longTitle, cost: '0', docType: 1 })).toMatch(/proposal cost/));
  it('requires document type', () => expect(validateComposeNfa({ title: longTitle, cost: '5' })).toMatch(/document type/));
  it('ROI CAPEX needs gain', () => expect(validateComposeNfa({ title: longTitle, cost: '5', docType: 1 }, { docTypeName: 'ROI CAPEX' })).toMatch(/total gain/));
  it('ROI CAPEX submit needs ROI', () => expect(validateComposeNfa({ title: longTitle, cost: '5', docType: 1, totalGain: '3' }, { docTypeName: 'ROI CAPEX', capexFlag: 1, defaultGainLoss: 1 })).toMatch(/CAPEX ROI/));
  it('reversible loss needs a timeline', () => expect(validateComposeNfa({ title: longTitle, cost: '5', docType: 1, lossReversible: '1' })).toMatch(/timeline/));
  it('passes a valid form', () => expect(validateComposeNfa({ title: longTitle, cost: '5', docType: 1 })).toBe(''));
});

describe('validateCommercialNfa', () => {
  const ok = { selectedOUs: [12], subject: longTitle, cost: '10', description: '<p>desc</p>' };
  it('needs OU', () => expect(validateCommercialNfa({ ...ok, selectedOUs: [] })).toMatch(/Operating Unit/));
  it('needs description', () => expect(validateCommercialNfa({ ...ok, description: '<p></p>' })).toMatch(/description/));
  it('submit needs draft number', () => expect(validateCommercialNfa(ok, 1)).toMatch(/draft/));
  it('valid draft', () => expect(validateCommercialNfa(ok, 0)).toBe(''));
});

describe('editLockMessage', () => {
  it('locks approved, rejected, in-transit', () => {
    expect(editLockMessage(9)).toMatch(/approved/);
    expect(editLockMessage(5)).toMatch(/rejected/);
    expect(editLockMessage(2)).toMatch(/transit/);
  });
  it('allows returned docs and drafts', () => { expect(editLockMessage(2, 1)).toBe(''); expect(editLockMessage(0)).toBe(''); });
});

describe('validateAttachment', () => {
  const f = (name, size) => ({ name, size });
  it('requires description', () => expect(validateAttachment(f('a.pdf', 10), '')).toMatch(/description/));
  it('rejects bad type', () => expect(validateAttachment(f('a.exe', 10), 'x')).toMatch(/Invalid File Type/));
  it('rejects > 10MB total', () => expect(validateAttachment(f('a.pdf', 3_000_000), 'x', 8)).toMatch(/Collective/));
  it('accepts valid file', () => expect(validateAttachment(f('a.PDF', 1000), 'x')).toBe(''));
});

describe('workflow validators', () => {
  it('collaboration', () => {
    expect(validateCollaboration({ remark: '', users: [1], userId: 1, documentNo: 'x' })).toMatch(/comments/);
    expect(validateCollaboration({ remark: 'a', users: [], userId: 1, documentNo: 'x' })).toMatch(/receipent/);
  });
  it('vendor address pincode', () => expect(validateVendorAddress({ vendor: 'a', address1: 'b', city: 'c', pincode: '12', documentNo: 'x' })).toMatch(/pincode/));
  it('return requires user and remarks', () => {
    expect(validateApprovalAction('Return', '', 1)).toMatch(/Remarks/);
    expect(validateApprovalAction('Return', 'Please check the cost', '')).toMatch(/select the user/);
    expect(validateApprovalAction('Approve', '', '')).toBe('');
  });
  it('proposal search min length', () => { expect(validateProposalSearch('abc', 10)).toMatch(/10/); expect(validateProposalSearch('', 10)).toBe(''); });
  it('sanitizeNumber', () => expect(sanitizeNumber('12a.3.4')).toBe('12.34'));
});

import { validateUserMaster, validateRoutingHeader, validateRoutingSearch, validateRoutingLevel, validateRestructure } from '../utils/validators';

describe('mentuser – validateUserMaster', () => {
  // Flags: 1 = Yes / Active, 2 = No / Inactive (Module 1.2)
  const flags = { smeInitiator: 2, smeFlag: 2, unitUniversalApprover: 2, universalApprover: 1 };
  const ok = { userCode: '50999', userName: 'test.user', name: 'Test User', email: 't@x.com', businessId: 1, ouId: 11, prgId: 201, userType: 1, designation: 7, active: 1, ...flags };
  it('accepts a complete new user', () => expect(validateUserMaster(ok, 'new')).toBe(''));
  it('requires numeric code', () => expect(validateUserMaster({ ...ok, userCode: 'A1' }, 'new')).toMatch(/numeric/));
  it('rejects domain in user name', () => expect(validateUserMaster({ ...ok, userName: 'a@b.com' }, 'new')).toMatch(/without domain/));
  it('requires the designation', () => expect(validateUserMaster({ ...ok, designation: '' }, 'new')).toMatch(/designation/));
  it('Inactive is stored as 2', () => expect(validateUserMaster({ ...ok, active: 2 }, 'new')).toBe(''));
  it('rejects the old 0 / empty status', () => { expect(validateUserMaster({ ...ok, active: 0 }, 'new')).toMatch(/status/); expect(validateUserMaster({ ...ok, active: '' }, 'new')).toMatch(/status/); });
  it('flags must be 1 (Yes) or 2 (No)', () => expect(validateUserMaster({ ...ok, smeFlag: 0 }, 'new')).toMatch(/Yes or No/));
  it('edit mode only checks editable fields', () => expect(validateUserMaster({ userType: 2, designation: 7, active: 2, ...flags }, 'edit')).toBe(''));
});

describe('routing validators', () => {
  const h = { businessId: 1, ouId: 12, prgId: 210, docType: 101, budget: 1 };
  it('header needs all 5 keys', () => { expect(validateRoutingHeader(h)).toBe(''); expect(validateRoutingHeader({ ...h, budget: '' })).toMatch(/plan/); });
  it('duplicate approver', () => expect(validateRoutingLevel({ approverId: 5, amount: '1' }, [{ approverId: 5 }])).toMatch(/Duplicate/));
  it('remove needs only the present approver', () => expect(validateRestructure({ activity: 4, presentId: 5 })).toBe(''));
  it('swap needs two different people', () => { expect(validateRestructure({ activity: 1, presentId: 5 })).toMatch(/new approver/); expect(validateRestructure({ activity: 1, presentId: 5, otherId: '5' })).toMatch(/same person/); });
  it('needs an activity and a present approver', () => { expect(validateRestructure({ presentId: 5 })).toMatch(/activity/); expect(validateRestructure({ activity: 1 })).toMatch(/present approver/); });
});

describe('validateRoutingSearch', () => {
  it('needs only business and OU', () => {
    expect(validateRoutingSearch({ businessId: '', ouId: '' })).toMatch(/business/);
    expect(validateRoutingSearch({ businessId: '1', ouId: '' })).toMatch(/operating unit/);
    expect(validateRoutingSearch({ businessId: '1', ouId: '12' })).toBe('');
    expect(validateRoutingSearch({ businessId: '', ouId: '' }, '68003')).toBe('');
  });
});

describe('review text and links', () => {
  it('accepts only proper review text', () => {
    ['', 'ok', '..........', 'aaaa aaaaaa', '123 4567 890', 'Approvedddddd'].forEach((t) => expect(reviewTextError(t)).not.toBe(''));
    ['Price is fine', 'कीमत ठीक है और सही'].forEach((t) => expect(reviewTextError(t)).toBe(''));
  });
  it('opens a notification on the right page', () => {
    const n = { documentNo: 'NFA/1', questionId: 2, screen: 'custom' };
    expect(notificationTarget({ ...n, target: 'APPROVAL' })).toBe('/approvals?doc=NFA%2F1');
    expect(notificationTarget({ ...n, target: 'PEER' })).toBe('/peer-review?status=unanswered&focus=NFA%2F1%7C2');
    expect(notificationTarget({ ...n, target: 'SME', raised: true })).toBe('/sme-review?doc=NFA%2F1&q=2&raised=1');
    expect(notificationTarget({ ...n, target: 'EDIT' })).toBe('/nfa/custom?doc=NFA%2F1&mode=edit');
    expect(notificationTarget({ ...n, target: 'VIEW', screen: 'packingBag' })).toBe('/commercial/packing-bag?doc=NFA%2F1&mode=view');
  });
});
