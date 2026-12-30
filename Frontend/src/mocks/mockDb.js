// In-memory demo data used while VITE_USE_MOCK_API=true. Shapes match the planned API DTOs.
// Data is illustrative only – it is NOT production data.
import { DOC_STATUS } from '../utils/constants';

const d = (offsetDays) => { const x = new Date(); x.setDate(x.getDate() - offsetDays); return x.toISOString(); };

export const users = [
  { id: 1001, code: 50231, name: 'Santosh Dash', email: 'santosh.dash@example.com' },
  { id: 1002, code: 50412, name: 'Anita Rao', email: 'anita.rao@example.com' },
  { id: 1003, code: 50518, name: 'Rakesh Mehta', email: 'rakesh.mehta@example.com' },
  { id: 1004, code: 50620, name: 'Priya Nair', email: 'priya.nair@example.com' },
  { id: 1005, code: 50777, name: 'Vikram Singh', email: 'vikram.singh@example.com' },
  { id: 1006, code: 50812, name: 'Meera Iyer', email: 'meera.iyer@example.com' },
  { id: 1007, code: 50901, name: 'Arun Kumar', email: 'arun.kumar@example.com' },
  { id: 1008, code: 51003, name: 'Neha Gupta', email: 'neha.gupta@example.com' },
];

export const demoUser = {
  userId: 1001, userCode: 50231, userName: 'Santosh Dash', email: 'santosh.dash@example.com',
  businessId: 1, businessName: 'Cement', ouId: 11, ouName: 'Corporate Office', prgId: 201, deptName: 'Information Technology', prgName: 'IT',
  userType: 4, userTypeName: 'Admin', roles: ['NFA.User', 'NFA.Approver', 'NFA.Admin'],
  job: 'Senior Manager - IT Applications',
};

export const operatingUnits = [
  { code: 11, desc: 'Corporate Office' }, { code: 12, desc: 'Dalmiapuram' }, { code: 13, desc: 'Ariyalur' },
  { code: 14, desc: 'Kadapa' }, { code: 15, desc: 'Belgaum' }, { code: 16, desc: 'Rajgangpur' },
  { code: 17, desc: 'Bokaro' }, { code: 18, desc: 'Umrangso' },
];

export const departments = [
  { code: 201, desc: 'Information Technology' }, { code: 210, desc: 'Manufacturing' }, { code: 220, desc: 'Finance & Accounts' },
  { code: 242, desc: 'Commercial - Packing & Services' }, { code: 243, desc: 'Commercial - Fuel' }, { code: 247, desc: 'Commercial - Raw Material' },
  { code: 260, desc: 'Logistics' }, { code: 270, desc: 'Projects' },
];

export const nfaTypes = [
  { code: 1, desc: 'Capex' }, { code: 2, desc: 'Opex' }, { code: 3, desc: 'Commercial' }, { code: 4, desc: 'Policy' },
];

export const documentTypes = [
  { code: 101, desc: 'ROI CAPEX', group: 1, isCustom: false },
  { code: 102, desc: 'NON ROI CAPEX', group: 1, isCustom: false },
  { code: 103, desc: 'REVENUE EXPENDITURE', group: 2, isCustom: false },
  { code: 104, desc: 'CUSTOM NFA', group: 2, isCustom: true },
  { code: 301, desc: 'PACKING BAG RATE', group: 3, screen: 'packingBag' },
  { code: 302, desc: 'FUEL PROCUREMENT', group: 3, screen: 'fuelproc' },
  { code: 303, desc: 'COMMERCIAL SERVICE CONTRACT', group: 3, screen: 'commercialService' },
  { code: 304, desc: 'RAW MATERIAL PROCUREMENT', group: 3, screen: 'CommercialRawMaterial' },
  { code: 401, desc: 'POLICY APPROVAL', group: 4, isCustom: false },
];

export const financialYears = ['2026-27', '2025-26', '2024-25', '2023-24'];

const ou = (c) => operatingUnits.find((o) => o.code === c)?.desc;
const dp = (c) => departments.find((o) => o.code === c)?.desc;
const dt = (c) => documentTypes.find((o) => o.code === c);

let seq = 120;
const mk = (n, docType, status, cost, title, ouCode, deptCode, days, owner = 'SANTOSH DASH', extra = {}) => {
  const t = dt(docType);
  return {
    documentNo: `NFA/${t.group === 3 ? 'COM' : 'GEN'}/2026-27/${String(n).padStart(5, '0')}`,
    nfaId: 7000 + n, docType, docTypeName: t.desc, nfaTypeCode: t.group, nfaTypeName: nfaTypes.find((x) => x.code === t.group).desc,
    status, returnStatus: 0, cost, title, budget: 1, budgetName: 'BUDGETED', financialYear: '2026-27',
    createdOn: d(days), receivedOn: d(Math.max(days - 1, 0)), owner, business: 'Cement',
    ouCode, ouName: ou(ouCode), deptCode, deptName: dp(deptCode), withYouDays: Math.max(days - 1, 0),
    attachments: (n % 3) !== 0 ? 2 : 0, pendingWith: status === 2 ? 'ANITA RAO' : '', screen: t.screen || 'F1311461518131', ...extra,
  };
};

export const documents = [
  mk(++seq, 101, DOC_STATUS.UNDER_APPROVAL, 245.5, 'Installation of waste heat recovery system at kiln line 2', 12, 210, 6),
  mk(++seq, 102, DOC_STATUS.APPROVED, 38.75, 'Replacement of plant-wide CCTV surveillance network cameras', 11, 201, 21),
  mk(++seq, 103, DOC_STATUS.DRAFT, 12.4, 'Annual maintenance contract for ERP infrastructure servers', 11, 201, 2),
  mk(++seq, 301, DOC_STATUS.UNDER_APPROVAL, 86.2, 'Packing bag rate revision for Q4 FY 2026-27 (PP woven bags)', 13, 242, 4),
  mk(++seq, 302, DOC_STATUS.APPROVED, 540.0, 'Imported pet coke procurement for Ariyalur and Dalmiapuram', 13, 243, 30),
  mk(++seq, 303, DOC_STATUS.DRAFT, 18.9, 'Housekeeping and canteen service contract renewal 2027', 14, 242, 1),
  mk(++seq, 304, DOC_STATUS.REJECTED, 120.0, 'Gypsum procurement from alternate supplier - long term', 15, 247, 40),
  mk(++seq, 101, DOC_STATUS.DRAFT, 75.0, 'Upgrade of cement mill separator to improve throughput', 16, 210, 3, 'SANTOSH DASH', { returnStatus: 1 }),
  mk(++seq, 103, DOC_STATUS.UNDER_APPROVAL, 9.8, 'Procurement of safety PPE kits for contract workforce', 17, 210, 8),
  mk(++seq, 401, DOC_STATUS.APPROVED, 0.5, 'Revised travel and conveyance policy for field sales team', 11, 220, 55),
  mk(++seq, 301, DOC_STATUS.APPROVED, 64.3, 'HDPE laminated bag supply for premium cement brand', 14, 242, 70),
  mk(++seq, 302, DOC_STATUS.UNDER_APPROVAL, 310.0, 'Domestic coal linkage - additional rake allocation', 17, 243, 5),
];

/** Approval inbox rows (getDoc_Approvals). bucket: PENDING / APPROVED / REJECTED */
export const approvalInbox = documents.filter((x) => x.status !== DOC_STATUS.DRAFT).map((x, i) => ({
  ...x,
  bucket: x.status === DOC_STATUS.UNDER_APPROVAL ? 'PENDING' : x.status === DOC_STATUS.APPROVED ? 'APPROVED' : 'REJECTED',
  owner: ['ANITA RAO', 'RAKESH MEHTA', 'PRIYA NAIR', 'VIKRAM SINGH'][i % 4],
  hrRepresentation: i === 2, // shows "Forward" (NUM_HR_REPRESENTATION > 0)
  smeInitiator: i % 2 === 0,
  tsmEnabled: x.docType === 301,
  changeMode: x.status === DOC_STATUS.UNDER_APPROVAL && i % 3 === 0 ? 1 : 0,
  proposalText: `${x.title}. The proposal has been evaluated by the department and is recommended for approval as per DOA.`,
}));

export const approvalLevels = (docNo) => [
  { level: 1, id: 1002, code: 50412, approver: 'ANITA RAO', doaAmount: 50, createdOn: d(6), status: 'Approved', receivedOn: d(6), actionOn: d(5) },
  { level: 2, id: 1003, code: 50518, approver: 'RAKESH MEHTA', doaAmount: 200, createdOn: d(6), status: 'Pending', receivedOn: d(5), actionOn: null },
  { level: 3, id: 1005, code: 50777, approver: 'VIKRAM SINGH', doaAmount: 1000, createdOn: d(6), status: 'Waiting', receivedOn: null, actionOn: null },
].map((r) => ({ ...r, documentNo: docNo }));

export const clarifications = [
  { initiatedOn: d(4), initiatedBy: 'ANITA RAO', comment: 'Please share vendor comparison sheet for the three shortlisted bidders.', repliedOn: d(3), repliedBy: 'SANTOSH DASH', reply: 'Comparison sheet uploaded under Attachments (file 2).' },
];
/** NFA_RETURN_LOG: D returned to C, C returned to the creator, the creator resubmitted directly to D. */
export const returnLog = [
  { id: 1, cycle: 1, action: 'RETURN', by: 'DEEPAK NAIR', byLevel: 3, to: 'CHITRA IYER', remark: 'Please confirm the vendor comparison.', initialApprover: 'DEEPAK NAIR', skipped: null, date: d(6) },
  { id: 2, cycle: 1, action: 'RETURN', by: 'CHITRA IYER', byLevel: 2, to: 'SANTOSH DASH', remark: 'Attach the third quotation.', initialApprover: 'DEEPAK NAIR', skipped: null, date: d(5) },
  { id: 3, cycle: 1, action: 'RESUBMIT', by: 'SANTOSH DASH', byLevel: 0, to: 'DEEPAK NAIR', remark: 'Third quotation attached, comparison updated.', initialApprover: 'DEEPAK NAIR', skipped: 'CHITRA IYER', date: d(4) },
];
/** Open returns of a document (reply / re-approve window). */
export const returnChain = { returnedBy: 'CHITRA IYER', question: 'Attach the third quotation.', steps: [
  { approverId: 1007, name: 'DEEPAK NAIR', level: 3, returnedTo: 'CHITRA IYER', remark: 'Please confirm the vendor comparison.', date: d(6), isDefault: true },
  { approverId: 1006, name: 'CHITRA IYER', level: 2, returnedTo: 'SANTOSH DASH', remark: 'Attach the third quotation.', date: d(5), isDefault: false },
] };
export const isCustomType = (code) => !!documentTypes.find((t) => t.code === Number(code))?.isCustom;
export const collaborations = [
  { initiatedOn: d(5), initiatedBy: 'RAKESH MEHTA', comment: 'Finance view on payback assumptions?', repliedOn: d(4), repliedBy: 'PRIYA NAIR', reply: 'Payback of 26 months is reasonable at current fuel prices.' },
];

export let attachments = [
  { id: 9001, documentNo: documents[0].documentNo, serial: 1, description: 'Technical specification', fileName: 'WHR_Spec.pdf', createdBy: 'SANTOSH DASH', createdOn: d(6), sizeMb: 1.24 },
  { id: 9002, documentNo: documents[0].documentNo, serial: 2, description: 'Vendor comparison sheet', fileName: 'Comparison.xlsx', createdBy: 'SANTOSH DASH', createdOn: d(3), sizeMb: 0.31 },
];

export const peerReviews = [
  { code: 1, documentNo: documents[0].documentNo, questionId: 1, kind: 0, proposal: documents[0].title, initiator: 'RAKESH MEHTA', initiatedOn: d(3), initiatorComment: 'Please validate the steam generation numbers used for the gain computation.', reviewer: 'SANTOSH DASH', reviewedOn: null, reviewerComment: '', taskStatus: 0, docStatus: 2, createdOn: documents[0].createdOn, createdBy: 'SANTOSH DASH' },
  { code: 2, documentNo: documents[3].documentNo, questionId: 1, kind: 0, proposal: documents[3].title, initiator: 'ANITA RAO', initiatedOn: d(6), initiatorComment: 'Is the 4.5% price increase in line with the market index?', reviewer: 'SANTOSH DASH', reviewedOn: d(5), reviewerComment: 'Yes, aligned with the polymer price index for the quarter.', taskStatus: 1, docStatus: 2, createdOn: documents[3].createdOn, createdBy: 'ANITA RAO' },
  { code: 3, documentNo: documents[6].documentNo, questionId: 2, kind: 0, proposal: documents[6].title, initiator: 'VIKRAM SINGH', initiatedOn: d(35), initiatorComment: 'Quality track record of alternate supplier?', reviewer: 'SANTOSH DASH', reviewedOn: d(33), reviewerComment: 'Review pre-closure occurred !!', taskStatus: 2, docStatus: 5, createdOn: documents[6].createdOn, createdBy: 'PRIYA NAIR' },
  { code: 4, documentNo: documents[1].documentNo, questionId: 3, kind: 1, proposal: documents[1].title, initiator: 'RAKESH MEHTA', initiatedOn: d(1), initiatorComment: 'Please confirm the motor rating as subject matter expert.', reviewer: 'SANTOSH DASH', reviewedOn: null, reviewerComment: '', taskStatus: 0, docStatus: 2, createdOn: documents[1].createdOn, createdBy: 'ANITA RAO' },
  { code: 5, documentNo: documents[1].documentNo, questionId: 4, kind: 0, raised: true, proposal: documents[1].title, initiator: 'SANTOSH DASH', initiatedOn: d(2), initiatorComment: 'Is the delivery period acceptable?', reviewer: 'PRIYA NAIR', reviewedOn: d(1), reviewerComment: 'Yes, twelve weeks is normal for this item.', taskStatus: 1, docStatus: 2, createdOn: documents[1].createdOn, createdBy: 'ANITA RAO' },
];

export const customApproverCandidates = users.filter((u) => u.id !== 1001).map((u, i) => ({ ...u, designation: ['Plant Head', 'CFO', 'Unit Head', 'GM Commercial', 'Director', 'Head IT', 'CEO'][i] }));

// ---------------------------------------------------------------------------
// Administration: user master (mentuser.aspx) and release strategy (routing.aspx)
// ---------------------------------------------------------------------------
export const businesses = [{ code: 1, desc: 'Cement' }, { code: 2, desc: 'Refractory' }, { code: 3, desc: 'Sugar' }];
export const userTypes = [{ code: 7, desc: 'Regular User' }, { code: 2, desc: 'Approver' }, { code: 4, desc: 'Admin' }];
export const designations = [
  { code: 1, desc: 'Executive' }, { code: 2, desc: 'Manager' }, { code: 3, desc: 'Senior Manager' }, { code: 4, desc: 'General Manager' },
  { code: 5, desc: 'Unit Head' }, { code: 6, desc: 'Chief Financial Officer' }, { code: 7, desc: 'Director' },
];
export const budgetMaster = [{ code: 1, desc: 'Budgeted' }, { code: 2, desc: 'Non-Budgeted' }];

/** NFA_FORMS – screens that can be authorised per user (mentuser authorisation dialog). */
export const nfaForms = [
  { form: 'F1311461518131', menu: 'General NFA - CAPEX / OPEX', description: 'Compose document' },
  { form: 'packingBag', menu: 'Commercial - Packing Bag', description: 'Packing bag NFA' },
  { form: 'fuelproc', menu: 'Commercial - Fuel Procurement', description: 'Fuel procurement NFA' },
  { form: 'commercialService', menu: 'Commercial - Commercial Service', description: 'Service contract NFA' },
  { form: 'CommercialRawMaterial', menu: 'Commercial - Raw Material', description: 'Raw material NFA' },
  { form: 'nfaApproval', menu: 'Approvals - NFA Approval', description: 'Approval inbox' },
  { form: 'mpReview', menu: 'Approvals - Peer Review', description: 'Peer review' },
  { form: 'logs', menu: 'Reports - NFA Logs', description: 'NFA logs' },
  { form: 'mentuser', menu: 'Administration - User Maintenance', description: 'User master' },
  { form: 'routing', menu: 'Administration - Release Strategy', description: 'Routing / release strategy' },
];

const desc = (arr, c) => arr.find((x) => x.code === Number(c))?.desc || '';
const mkUser = (u, i) => ({
  userId: u.id, userCode: u.code, userName: u.email.split('@')[0], name: u.name.toUpperCase(), email: u.email,
  businessId: 1, ouId: operatingUnits[i % operatingUnits.length].code, prgId: departments[i % departments.length].code,
  userType: i === 0 ? 4 : [7, 2, 7][i % 3], superUser: 2, active: i === 7 ? 0 : 1, smeInitiator: i % 2 === 0 ? 1 : 0, smeFlag: i % 3 === 0 ? 1 : 0,
  unitUniversalApprover: i === 2 ? 1 : 0, universalApprover: i === 4 ? 1 : 0, designation: (i % 7) + 1,
  createdOn: d(400 - i * 20), createdBy: 'SYSTEM', changedOn: d(30 - i), changedBy: 'SANTOSH DASH',
});
export const userMaster = users.map(mkUser);
export const userMasterView = (u) => ({
  ...u, businessName: desc(businesses, u.businessId), ouName: desc(operatingUnits, u.ouId), deptName: desc(departments, u.prgId),
  userTypeName: desc(userTypes, u.userType), designationName: desc(designations, u.designation), statusText: Number(u.active) === 1 ? 'Active' : 'Inactive',
});

/** NUA_ACCESS per user & form */
export const userAuthorisations = { 1001: Object.fromEntries(nfaForms.map((f) => [f.form, 1])) };

/** NFA_ROUTING – one routing id (NR_CODE) per Business+OU+PRG+DocType+Budget with ordered levels. */
export let routings = [
  { routingId: 3101, businessId: 1, ouId: 12, prgId: 210, docType: 101, budget: 1, active: 1,
    levels: [{ level: 1, approverId: 1002, amount: 50 }, { level: 2, approverId: 1003, amount: 200 }, { level: 3, approverId: 1005, amount: 1000 }] },
  { routingId: 3102, businessId: 1, ouId: 13, prgId: 242, docType: 301, budget: 1, active: 1,
    levels: [{ level: 1, approverId: 1004, amount: 100 }, { level: 2, approverId: 1006, amount: 500 }] },
  { routingId: 3103, businessId: 1, ouId: 12, prgId: 242, docType: 301, budget: 2, active: 1,
    levels: [{ level: 1, approverId: 1004, amount: 25 }, { level: 2, approverId: 1002, amount: 150 }] },
];

/** NFA_FOR_APPROVAL – per document approver levels. action: null = not reached yet, 1 = pending, 2 = approved. */
export const forApproval = [
  { nfaId: 7121, documentNo: 'NFA/GEN/2026-27/00121', approverId: 1002, level: 1, action: 1, receivedOn: d(2) },
  { nfaId: 7121, documentNo: 'NFA/GEN/2026-27/00121', approverId: 1003, level: 2, action: null, receivedOn: null },
  { nfaId: 7121, documentNo: 'NFA/GEN/2026-27/00121', approverId: 1005, level: 3, action: null, receivedOn: null },
  { nfaId: 7124, documentNo: 'NFA/COM/2026-27/00124', approverId: 1004, level: 1, action: 2, receivedOn: d(9) },
  { nfaId: 7124, documentNo: 'NFA/COM/2026-27/00124', approverId: 1006, level: 2, action: 1, receivedOn: d(4) },
  { nfaId: 7129, documentNo: 'NFA/GEN/2026-27/00129', approverId: 1002, level: 1, action: 2, receivedOn: d(12) },
  { nfaId: 7129, documentNo: 'NFA/GEN/2026-27/00129', approverId: 1003, level: 2, action: 1, receivedOn: d(1) },
  { nfaId: 7129, documentNo: 'NFA/GEN/2026-27/00129', approverId: 1005, level: 3, action: null, receivedOn: null },
];
