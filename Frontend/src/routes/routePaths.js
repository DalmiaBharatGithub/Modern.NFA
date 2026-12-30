export const ROUTES = Object.freeze({
  LOGIN: '/login',
  DASHBOARD: '/dashboard',
  COMPOSE: '/nfa/compose',
  COMPOSE_OPEX: '/nfa/opex',
  COMPOSE_CUSTOM: '/nfa/custom',
  PACKING_BAG: '/commercial/packing-bag',
  FUEL: '/commercial/fuel-procurement',
  COMM_SERVICE: '/commercial/service',
  RAW_MATERIAL: '/commercial/raw-material',
  APPROVAL: '/approvals',
  PEER_REVIEW: '/peer-review',
  SME_REVIEW: '/sme-review',
  LOGS: '/find-nfa',
  REPORT_REGISTER: '/reports/register',
  REPORT_SUMMARY: '/reports/summary',
  REPORT_AGING: '/reports/aging',
  REPORT_ACTIVITY: '/reports/activity-log',
  USERS: '/admin/users',
  SYNC_USER: '/admin/sync-user',            // import from HR4U
  MISSING_EMPLOYEES: '/admin/missing-employees',   // HR4U report with import
  DISCREPANCY_REPORT: '/admin/discrepancy-report',
  SYNC_ERRORS: '/admin/sync-errors',
  AUTHORISATION: '/admin/authorisation',
  RULES: '/admin/rules',
  SCHEDULER: '/admin/scheduler',
  ROUTING: '/admin/release-strategy',
  RELEASE_PLANS: '/admin/release-allocation',
  MASTERS: '/admin/master-maintenance',
  MASTER_TABLE: '/admin/master',            // + /:key  (per-table maintenance screen)
  SEPARATION: '/admin/separation',          // approvers about to separate with pending documents
  ACCESS_DENIED: '/access-denied',
});

/** Old Web Forms URLs -> new routes, so existing bookmarks / e-mail links keep working. */
export const LEGACY_REDIRECTS = {
  'default.aspx': ROUTES.DASHBOARD,
  'nfalogin.aspx': ROUTES.LOGIN,
  'f1311461518131.aspx': ROUTES.COMPOSE,
  'packingbag.aspx': ROUTES.PACKING_BAG,
  'fuelproc.aspx': ROUTES.FUEL,
  'commercialservice.aspx': ROUTES.COMM_SERVICE,
  'commercialrawmaterial.aspx': ROUTES.RAW_MATERIAL,
  'nfaapproval.aspx': ROUTES.APPROVAL,
  'mpreview.aspx': ROUTES.PEER_REVIEW,
  'logs.aspx': ROUTES.LOGS,
  'mentuser.aspx': ROUTES.USERS,
  'routing.aspx': ROUTES.ROUTING,
};
