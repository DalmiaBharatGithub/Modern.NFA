// Client-side validation that mirrors the legacy server-side rules. The backend re-validates everything.
import { ATTACHMENT_RULES, DOC_STATUS } from './constants';

const val = (v) => { const n = parseFloat(String(v ?? '').trim()); return Number.isNaN(n) ? 0 : n; };
const len = (v) => String(v ?? '').trim().length;

/** F1311461518131.aspx.vb -> mandatoryFields(capexFlag). Returns '' when valid. */
export function validateComposeNfa(f, { docTypeName = '', capexFlag = 0, defaultGainLoss = 0 } = {}) {
  if (len(f.title) <= 15) return 'Please provide proposal title (minimum 15 char) & try again.';
  if (val(f.cost) <= 0) return 'Please provide proposal cost (Lacs (₹)) & try again.';
  if (!f.docType || Number(f.docType) <= 0) return 'Please select a document type and try again';

  if (docTypeName === 'ROI CAPEX') {
    // Legacy condition: the checks fire only when all three gain inputs are empty.
    if (val(f.totalGain) <= 0 && !Number(f.gainType) && !Number(f.gainTerm)) {
      if (val(f.totalGain) <= 0) return 'Please fill total gain and try again.';
    }
    if (capexFlag === 1 && Number(defaultGainLoss) === 1 && val(f.capexRoiGain) <= 0) {
      return 'Please fill CAPEX ROI (Gain) and try again.';
    }
  }
  if (Number(f.lossReversible) === 1 && !len(f.timelineYear) && !len(f.timelineMonth) && !len(f.timelineDays)) {
    return 'Please fill at least one parameter for timeline and try again.';
  }
  return '';
}

/** packingBag / fuelproc / commercialService / CommercialRawMaterial -> mandatoryFields + createMaster_NFA checks. */
export function validateCommercialNfa(f, submitFlag = 0) {
  if (!f.selectedOUs || f.selectedOUs.length === 0) return 'Please select at least one Operating Unit and try again.';
  if (len(f.subject) <= 15) return 'Please provide proposal title (minimum 15 char) & try again.';
  if (val(f.cost) <= 0) return 'Please provide proposal cost (Lacs (₹)) & try again.';
  if (len(String(f.description ?? '').replace(/<[^>]*>/g, '')) <= 0) return 'Please provide detail description and try again.';
  if (len(f.description) > 4000) return 'Description is too long.';
  if (submitFlag > 0 && !len(f.documentNo)) return 'Please save the NFA as draft first. NFA number is required to submit.';
  return '';
}

/** Modification lock rules shared by every compose screen. Returns '' when editable. */
export function editLockMessage(status, returnFlag = 0) {
  const s = Number(status);
  if (s === DOC_STATUS.APPROVED) return 'Document has been approved, no further modification allowed.';
  if (s === DOC_STATUS.REJECTED) return 'Document had been rejected, no further modification allowed.';
  if ((s === DOC_STATUS.SUBMITTED || s === DOC_STATUS.UNDER_APPROVAL) && Number(returnFlag) === 0)
    return 'Document is in transit, no further modification allowed.';
  return '';
}

/** btnUpload_Click rules. existingMb = size already attached to this NFA. */
export function validateAttachment(file, description, existingMb = 0) {
  if (!len(description)) return 'Please provide a description and try again.';
  if (len(description) > ATTACHMENT_RULES.maxDescriptionLength) return `Description must be at most ${ATTACHMENT_RULES.maxDescriptionLength} characters.`;
  if (!file || file.size <= 0) return 'Please select above stated file type and try again';
  const mb = file.size / 1000000;
  if (existingMb + mb > ATTACHMENT_RULES.maxTotalMb) return 'Collective file size exeeding the limit (max 10MB)';
  if (mb > ATTACHMENT_RULES.maxFileMb) return 'Maximum File Size (10 MB) Exceeded.';
  const ext = String(file.name).split('.').pop().toLowerCase();
  if (!ATTACHMENT_RULES.allowedExtensions.includes(ext)) return 'Invalid File Type. Allowed types stated above.';
  return '';
}

/** js_nfaApproval.js -> generatePeer() */
export function validateCollaboration({ remark, users, userId, documentNo }) {
  if (!len(remark)) return 'Please put your comments and try again.';
  if (!users || users.length === 0) return 'Please select one/more receipent(s) and try again.';
  if (!userId) return 'User code error, please contact the administrator.';
  if (!len(documentNo)) return 'Please check NFA number, try again.';
  return '';
}

/** js_nfaApproval.js -> updateVendor_Address() */
export function validateVendorAddress(v) {
  if (!len(v.vendor)) return 'Please check vendor name and try again.';
  if (!len(v.address1)) return 'Please check vendor address and try again.';
  if (!len(v.city)) return 'Please check vendor city and try again.';
  if (!/^\d{6}$/.test(String(v.pincode ?? '').trim())) return 'Please check pincode and try again.';
  if (v.email && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v.email)) return 'Please check e-mail address and try again.';
  if (v.mobile && !/^\d{10}$/.test(v.mobile)) return 'Please check mobile number and try again.';
  if (!len(v.documentNo)) return 'Please check document no. and try again.';
  return '';
}

/**
 * Text of a peer / SME review, a return and the reply to a return: at least 10 characters and two words, made of letters.
 * Same rule as Backend/Services/ReviewText.cs.
 */
export function reviewTextError(text, what = 'review text') {
  const t = String(text ?? '').trim();
  const letters = (t.toLowerCase().match(/\p{L}/gu) || []);
  const ok = t.length >= 10 && t.split(/\s+/).length >= 2 && letters.length >= 5 && new Set(letters).size >= 3;
  return ok ? '' : `Please enter a proper ${what} (at least 10 characters and two words).`;
}

/** Approve / Return / Reject modal */
export function validateApprovalAction(action, remarks, returnTo) {
  if (action === 'Return' && len(remarks) && reviewTextError(remarks)) return reviewTextError(remarks, 'return text');
  if ((action === 'Return' || action === 'Reject') && !len(remarks)) return `Remarks are mandatory to ${action.toLowerCase()} an NFA.`;
  if (action === 'Return' && !returnTo) return 'Please select the user to whom the NFA is returned.';
  return '';
}

/** Filter panel text rules (nfaApproval / mpReview / logs) */
export function validateProposalSearch(text, min) {
  return len(text) > 0 && len(text) < min ? `Type at least ${min} characters to search by NFA description.` : '';
}

/** Allows only numeric input with one decimal point (legacy isNumberKey). */
export const sanitizeNumber = (v, maxLen = 10) => String(v ?? '').replace(/[^0-9.]/g, '').replace(/(\..*)\./g, '$1').slice(0, maxLen);
export const sanitizeInteger = (v, maxLen = 10) => String(v ?? '').replace(/\D/g, '').slice(0, maxLen);

/** mentuser.aspx – user master. mode 'new' validates everything; 'edit' only the fields the legacy UPDATE changes. */
export function validateUserMaster(u, mode = 'new') {
  if (mode === 'new') {
    if (!/^\d{1,10}$/.test(String(u.userCode ?? '').trim())) return 'Please enter a numeric employee code and try again.';
    if (!len(u.userName) || /[@\\\s]/.test(u.userName)) return 'Please enter the domain user name (without domain) and try again.';
    if (len(u.name) < 3) return 'Please enter the employee name and try again.';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(String(u.email ?? '').trim())) return 'Please enter a valid e-mail address and try again.';
    if (!Number(u.businessId)) return 'Please select business and try again.';
    if (!Number(u.ouId)) return 'Please select operating unit and try again.';
    if (!Number(u.prgId)) return 'Please select department and try again.';
  }
  if (!Number(u.userType)) return 'Please select user type and try again.';
  if (!Number(u.designation)) return 'Please select the designation and try again.';
  // Flags: 1 = Yes / Active, 2 = No / Inactive
  if (![1, 2].includes(Number(u.active))) return 'Please select user status (Active / Inactive) and try again.';
  if (['smeInitiator', 'smeFlag', 'unitUniversalApprover', 'universalApprover'].some((k) => ![1, 2].includes(Number(u[k])))) return 'Please select Yes or No for every flag and try again.';
  return '';
}

/** routing.aspx – header must be complete before adding levels (getGrid_Data_From_Service guard). */
export function validateRoutingHeader(h) {
  if (!Number(h.businessId)) return 'Please select business and try again.';
  if (!Number(h.ouId)) return 'Please select operating unit and try again.';
  if (!Number(h.prgId)) return 'Please select department and try again.';
  if (!Number(h.docType)) return 'Please select document type and try again.';
  if (!Number(h.budget)) return 'Please select the plan and try again.';
  return '';
}

/** Release strategy search: only Business and OU are mandatory (the other fields narrow the list). */
export function validateRoutingSearch(h, routingId = '') {
  if (Number(routingId)) return '';   // a Routing ID alone is enough
  if (!Number(h.businessId)) return 'Please select business and try again.';
  if (!Number(h.ouId)) return 'Please select operating unit and try again.';
  return '';
}

/** AddGridRow(): approver mandatory, no duplicate approver, amount (DoA limit in Lacs) not negative. */
export function validateRoutingLevel({ approverId, amount }, levels = []) {
  if (!Number(approverId)) return 'Please select an approver and try again.';
  if (levels.some((l) => Number(l.approverId) === Number(approverId))) return 'Duplicate approver selected, try again';
  if (String(amount ?? '').trim() !== '' && (Number.isNaN(Number(amount)) || Number(amount) < 0)) return 'Please enter a valid amount (Rs. Lacs) and try again.';
  return '';
}

/** Switch Approver: activity, and the one or two people of the list boxes. */
export function validateRestructure(r) {
  const act = Number(r.activity);
  if (!act) return 'Please select an activity and try again';
  if (!Number(r.presentId)) return act === 2 || act === 3 ? 'Please select the approver to be added' : 'Please select the present approver';
  if (act !== 4 && !Number(r.otherId)) return act === 1 ? 'Please select the new approver' : 'Please select the reference approver';
  if (act !== 4 && Number(r.presentId) === Number(r.otherId)) return 'Both approvers are the same person, please check and try again';
  return '';
}
