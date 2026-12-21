// Business constants carried over from the legacy application.

/** NFA_FOR_APPROVAL.NFA_ACTION_FLAG / document status codes (F1311461518131.aspx.vb docGrid_RowDataBound). */
export const DOC_STATUS = Object.freeze({
  DRAFT: 0,
  SUBMITTED: 1,      // in transit (first level)
  UNDER_APPROVAL: 2,
  REJECTED: 5,       // "Document Deleted (in Bin)" / rejected
  RETURNED: 7,       // logs: NFA_CHANGE_MODE > 0
  APPROVED: 9,
});

export const STATUS_META = {
  [DOC_STATUS.DRAFT]: { label: 'Draft', icon: 'fa-regular fa-pen-to-square', tone: 'secondary' },
  [DOC_STATUS.SUBMITTED]: { label: 'Submitted', icon: 'fa-solid fa-paper-plane', tone: 'info' },
  [DOC_STATUS.UNDER_APPROVAL]: { label: 'Under Approval', icon: 'fa-solid fa-hourglass-half', tone: 'warning' },
  [DOC_STATUS.REJECTED]: { label: 'Rejected', icon: 'fa-solid fa-trash-can', tone: 'danger' },
  [DOC_STATUS.RETURNED]: { label: 'Returned', icon: 'fa-solid fa-rotate-left', tone: 'orange' },
  [DOC_STATUS.APPROVED]: { label: 'Approved', icon: 'fa-solid fa-square-check', tone: 'success' },
};

/**
 * Status to use for the "My NFA" list. A document returned to the initiator keeps its highest NFA_ACTION_FLAG
 * (0/1/2) and carries RETURN_STATUS (NFA_CHANGE_MODE) = 1 – show it as "Returned" unless it is final.
 */
export const effectiveStatus = (status, returnStatus) => {
  const s = Number(status);
  return Number(returnStatus) > 0 && s !== DOC_STATUS.APPROVED && s !== DOC_STATUS.REJECTED ? DOC_STATUS.RETURNED : s;
};

/** Draft/submit action codes used by createNFA_Master (JS/commercialService.js). */
export const SAVE_ACTION = Object.freeze({ DRAFT: 0, SUBMIT: 1, RESUBMIT: 2 });

export const BUDGET_PLAN = [
  { value: 1, label: 'Budgeted' },
  { value: 2, label: 'Non-Budgeted' },
];
export const GAIN_TYPES = [
  { value: 1, label: 'Recurring' },
  { value: 2, label: 'Onetime' },
];
export const TERMS = [
  { value: 1, label: 'Long Term' },
  { value: 2, label: 'Short Term' },
];
export const YES_NO = [
  { value: 1, label: 'Yes' },
  { value: 2, label: 'No' },
];

/** Attachment rules (btnUpload_Click). */
export const ATTACHMENT_RULES = Object.freeze({
  allowedExtensions: ['pdf', 'xls', 'xlsx', 'doc', 'docx', 'ppt', 'pptx', 'jpg', 'jpeg', 'png', 'zip', 'rar'],
  maxFileMb: 10,
  maxTotalMb: 10,
  maxDescriptionLength: 200,
});

/** Legacy authorisation: user type 4 bypasses NFA_USER_AUTHORISATION checks. */
export const ADMIN_USER_TYPE = 4;

export const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']
  .map((label, i) => ({ value: i + 1, label }));
