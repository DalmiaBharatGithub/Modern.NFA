// Side navigation — authoritative menu structure (order, grouping, icons).
// Sub-items are gated by the form ids the signed-in user is allowed to open (authService.forms()).
import { ROUTES } from '../routes/routePaths';
import { MASTER_TABLE_LIST } from './masterTables';

// Master-table maintenance screens, each its own sub-menu (form 'master-<key>'; it follows 'masters' while it has no setting of its own).
const masterTableMenu = MASTER_TABLE_LIST.map((t) => ({
  key: `mt-${t.key}`, label: t.title, icon: t.icon, path: `${ROUTES.MASTER_TABLE}/${t.key}`, formId: `master-${t.key}`,
}));

export const menuConfig = [
  { key: 'home', label: 'Dashboard', icon: 'fa-solid fa-gauge-high', path: ROUTES.DASHBOARD },
  {
    key: 'general', label: 'General NFA', icon: 'fa-solid fa-file-pen',
    children: [
      { key: 'nfa-capex', label: 'CAPEX NFA', icon: 'fa-regular fa-file-lines', path: ROUTES.COMPOSE, formId: 'mfgCapex' },
      { key: 'nfa-opex', label: 'OPEX NFA', icon: 'fa-solid fa-file-invoice', path: ROUTES.COMPOSE_OPEX, formId: 'mfgOpex' },
    ],
  },
  {
    key: 'commercial', label: 'Commercial NFA', icon: 'fa-solid fa-briefcase',
    children: [
      { key: 'packing-bag', label: 'Packing Bag', icon: 'fa-solid fa-bag-shopping', path: ROUTES.PACKING_BAG, formId: 'packingBag' },
      { key: 'fuel', label: 'Fuel & Coal', icon: 'fa-solid fa-gas-pump', path: ROUTES.FUEL, formId: 'fuelproc' },
      { key: 'service', label: 'Commercial Service', icon: 'fa-solid fa-screwdriver-wrench', path: ROUTES.COMM_SERVICE, formId: 'commercialService' },
      { key: 'raw-material', label: 'Raw Material', icon: 'fa-solid fa-cubes', path: ROUTES.RAW_MATERIAL, formId: 'CommercialRawMaterial' },
    ],
  },
  { key: 'custom', label: 'Custom NFA', icon: 'fa-solid fa-sliders', path: ROUTES.COMPOSE_CUSTOM, formId: 'customDocument' },
  { key: 'approval', label: 'NFA Approval', icon: 'fa-solid fa-square-check', path: ROUTES.APPROVAL, formId: 'nfaApproval', badge: 'pending' },
  { key: 'review', label: 'Peer Review', icon: 'fa-solid fa-handshake-angle', path: ROUTES.PEER_REVIEW, formId: 'mpReview', badge: 'reviews' },
  { key: 'sme-review', label: 'SME Review', icon: 'fa-solid fa-user-secret', path: ROUTES.SME_REVIEW, formId: 'smeReview', badge: 'smeReviews' },
  {
    key: 'reports', label: 'Reports', icon: 'fa-solid fa-chart-column',
    children: [
      { key: 'rpt-register', label: 'NFA Register', icon: 'fa-solid fa-table-list', path: ROUTES.REPORT_REGISTER, formId: 'reports' },
      { key: 'rpt-activity', label: 'Activity Log', icon: 'fa-solid fa-clock-rotate-left', path: ROUTES.REPORT_ACTIVITY, formId: 'activityLog' },
    ],
  },
  { key: 'find', label: 'Find NFA', icon: 'fa-solid fa-magnifying-glass', path: ROUTES.LOGS, formId: 'logs' },
  {
    key: 'master-maintenance', label: 'Master Maintenance', icon: 'fa-solid fa-database',
    children: masterTableMenu,
  },
  {
    // Same access as Administration (MenuCatalog.cs: the pages follow User Maintenance).
    key: 'employee-sync', label: 'Employee Sync', icon: 'fa-solid fa-arrows-rotate',
    children: [
      { key: 'sync-user', label: 'Sync Data', icon: 'fa-solid fa-cloud-arrow-down', path: ROUTES.SYNC_USER, formId: 'syncUser' },
      { key: 'missing-employees', label: 'Missing Data', icon: 'fa-solid fa-user-plus', path: ROUTES.MISSING_EMPLOYEES, formId: 'missingEmployees' },
      { key: 'discrepancy-report', label: 'Discrepancy Data', icon: 'fa-solid fa-triangle-exclamation', path: ROUTES.DISCREPANCY_REPORT, formId: 'discrepancyReport' },
      { key: 'sync-errors', label: 'Sync Error', icon: 'fa-solid fa-file-circle-exclamation', path: ROUTES.SYNC_ERRORS, formId: 'syncErrors' },
    ],
  },
  {
    key: 'admin', label: 'Administration', icon: 'fa-solid fa-user-shield',
    children: [
      { key: 'users', label: 'User Maintenance', icon: 'fa-solid fa-users-gear', path: ROUTES.USERS, formId: 'mentuser' },
      { key: 'authorisation', label: 'Authorisation', icon: 'fa-solid fa-key', path: ROUTES.AUTHORISATION, formId: 'authorisation' },
      { key: 'rules', label: 'Rules', icon: 'fa-solid fa-scale-balanced', path: ROUTES.RULES, formId: 'rules' },
      { key: 'scheduler', label: 'Scheduler', icon: 'fa-solid fa-clock', path: ROUTES.SCHEDULER, formId: 'scheduler' },
      { key: 'routing', label: 'Release Strategy', icon: 'fa-solid fa-route', path: ROUTES.ROUTING, formId: 'routing' },
      { key: 'release-allocation', label: 'Release Allocation', icon: 'fa-solid fa-user-shield', path: ROUTES.RELEASE_PLANS, formId: 'releaseAllocation' },
      { key: 'separation', label: 'Separation', icon: 'fa-solid fa-user-clock', path: ROUTES.SEPARATION, formId: 'separation' },
    ],
  },
];
