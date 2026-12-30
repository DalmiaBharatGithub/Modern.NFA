// Single source of truth for every REST endpoint the UI calls.
// One endpoint per function (requirement: no combined "do-everything" APIs).
// Legacy WebMethod / code-behind handlers are noted for the migration mapping.
export const API = Object.freeze({
  version: '/version',                        // GET   version and environment of the API (top bar)
  auth: {
    ldapLogin: '/auth/ldap/login',            // POST  nfaLogin.aspx btnLogin_Click (DirectoryEntry)
    ssoExchange: '/auth/sso/exchange',        // POST  Azure ID token -> NFA user profile
    ssoConfig: '/auth/sso/config',            // GET   public Azure settings of the website and the Android app
    refresh: '/auth/refresh',                 // POST
    logout: '/auth/logout',                   // POST  Site.Master Log_Out
    me: '/auth/me',                           // GET   cookie nfa_userInfo
    permissions: (formId) => `/auth/permissions/${encodeURIComponent(formId)}`, // GET mstrSQL.getAuthorisation
    forms: '/auth/forms',                     // GET   menu form ids the user can open (MDM, groups, individual denial)
  },
  menu: '/menu',                              // GET   Site.Master Create_Main_Menu
  dashboard: {
    summary: '/dashboard/summary',            // GET
    pendingByType: '/dashboard/pending-by-type', // GET Site.Master getApprover_Pending
    pendingTasks: '/dashboard/pending-tasks', // GET consolidated pending actions (Requirement 3)
    recent: '/dashboard/recent-documents',    // GET
  },
  notifications: {
    feed: '/notifications',                   // GET ?take=&unreadOnly= (Requirement 5)
    unreadCount: '/notifications/unread-count',// GET
    stream: '/notifications/stream',          // GET  text/event-stream: signal when the bell changes
    read: '/notifications/read',              // POST { ids?: [], all?: bool }
  },
  lookups: {
    documentTypes: '/lookups/document-types',          // GET ?groupCode=&categoryCode=  mstrSQL.getDocumentType
    budgetPlans: '/lookups/budget-plans',              // GET   getPlan
    operatingUnits: '/lookups/operating-units',        // GET ?businessId=  mstrSQL.getOU
    operatingUnitsByRule: '/lookups/operating-units/by-release-strategy', // GET mstrSQL.getOU_BYVAL
    departments: '/lookups/departments',               // GET   mstrSQL.getPRGroup
    financialYears: '/lookups/financial-years',        // GET   getFilterDDN
    nfaTypes: '/lookups/nfa-types',                    // GET   getFilterDDN
    statuses: '/lookups/document-statuses',            // GET
    approvedProposals: '/lookups/approved-proposals',  // GET ?ou=  Linked Proposal picker
    users: '/lookups/users',                           // GET ?search=  (collaboration recipients)
    lines: '/lookups/lines',                           // GET ?ouId=  lines of an OU with status (1 active / 2 inactive)
  },
  nfa: {
    myDocuments: '/nfa/documents/mine',                // GET   docGrid / createDocument_Menu
    details: (no) => `/nfa/documents/${encodeURIComponent(no)}`,              // GET getSavedDocmst + getSavedDoctrn
    create: '/nfa/documents',                          // POST  createNFA_Master (draft)
    update: (no) => `/nfa/documents/${encodeURIComponent(no)}`,               // PUT   createNFA_Master (draft update)
    submit: (no) => `/nfa/documents/${encodeURIComponent(no)}/submit`,        // POST  createNFA_Master actionFlag=1
    resubmit: (no) => `/nfa/documents/${encodeURIComponent(no)}/resubmit`,    // POST  rtnProcess_Approval
    remove: (no) => `/nfa/documents/${encodeURIComponent(no)}`,               // DELETE removeDraftNFA
    shortClose: (no) => `/nfa/documents/${encodeURIComponent(no)}/short-close`, // POST shortClose
    routingInfo: '/nfa/routing/info',
    routing: '/nfa/routing/preview', // GET   getRouting / gsrou / gsrou_capex
    approvals: (no) => `/nfa/documents/${encodeURIComponent(no)}/approvals`,  // GET gridRS
    returnLog: (no) => `/nfa/documents/${encodeURIComponent(no)}/return-log`, // GET NFA_RETURN_LOG (Clarification tab)
    returnChain: (no) => `/nfa/documents/${encodeURIComponent(no)}/return-chain`, // GET open returns (reply / re-approve window)
    clarifications: (no) => `/nfa/documents/${encodeURIComponent(no)}/clarifications`, // GET getClarification_Data
    validateClarification: (no) => `/nfa/documents/${encodeURIComponent(no)}/validate-clarification`, // POST AI/heuristic check
    collaborations: (no) => `/nfa/documents/${encodeURIComponent(no)}/collaborations`, // GET getCollaboration_Data
    activity: (no) => `/nfa/documents/${encodeURIComponent(no)}/activity`,   // GET workflow audit + return history
    communications: (no) => `/nfa/documents/${encodeURIComponent(no)}/communications`, // GET NFA_COMMUNICATION mail log (Comm tab)
    requestAllocation: '/nfa/routing/request-allocation', // POST envelope: request release-strategy allocation (present but not allocated)
    remind: (no) => `/nfa/documents/${encodeURIComponent(no)}/remind`,       // POST reminder mail to the pending approver
    customApprovers: '/nfa/custom-approvers',          // GET   customApprovers
    saveCustomApprovers: (no) => `/nfa/documents/${encodeURIComponent(no)}/custom-approvers`, // POST btnCreate_Custome_Apvr
    report: (no) => `/nfa/documents/${encodeURIComponent(no)}/report`,        // GET genReport (print preview)
  },
  attachments: {
    list: (no) => `/nfa/documents/${encodeURIComponent(no)}/attachments`,    // GET getFiles_avl
    listTemp: '/attachments/temp',                     // GET   uploads before NFA number exists
    upload: '/attachments',                            // POST  multipart  UPLOAD_FILE sproc
    download: (id) => `/attachments/${id}/download`,   // GET   genDownloadFile
    remove: (id) => `/attachments/${id}`,              // DELETE removeAttachment / delAttachment
    discardPending: '/attachments/pending',            // DELETE clear staged uploads (new-NFA clean state)
    totalSize: '/attachments/total-size',              // GET   mstrSQL.gettotalFile_Size
  },
  approval: {
    search: '/approvals',                              // GET ?bucket=PENDING|APPROVED|REJECTED&... getDoc_Approvals
    buttons: '/approvals/buttons',                     // GET  buttons the user may use on the cards
    returnUsers: (nfaId) => `/approvals/${nfaId}/return-users`, // GET fillModal
    reApprove: (nfaId) => `/approvals/${nfaId}/re-approve`, // POST reply text + changes + receiver
    approve: (nfaId) => `/approvals/${nfaId}/approve`, // POST Process_Approval
    return: (nfaId) => `/approvals/${nfaId}/return`,   // POST Process_Return
    reject: (nfaId) => `/approvals/${nfaId}/reject`,   // POST Process_Reject
    forward: (nfaId) => `/approvals/${nfaId}/forward`, // POST AddAdditional_Approver
    forwardCandidates: '/approvals/forward-candidates',// GET customApproversCC
    collaborate: '/collaborations',                    // POST generatePeer_Click
    collaborators: '/collaborations/candidates',       // GET  getDocumentApprover
    vendorAddress: (no) => `/approvals/tsm/${encodeURIComponent(no)}/vendor-address`, // GET getVendorAddress / PUT TSMAddressUpdate
  },
  review: {
    mine: '/peer-reviews',                             // GET ?status=9|1|0|2  mpReview getReviews
    canReply: (no, qid) => `/peer-reviews/${encodeURIComponent(no)}/${qid}/can-reply`, // GET checkComments_Submit
    reply: (no, qid) => `/peer-reviews/${encodeURIComponent(no)}/${qid}/reply`,          // POST submitComments_Click
  },
  users: {                                       // mentuser.aspx
    list: '/admin/users',                             // GET   getUser_List
    details: (id) => `/admin/users/${id}`,            // GET
    create: '/admin/users',                           // POST  btnEdit_User (dataEntry_Mode = 0, INSERT)
    update: (id) => `/admin/users/${id}`,             // PUT   btnEdit_User (dataEntry_Mode = 1, UPDATE)
    authorisations: (id) => `/admin/users/${id}/authorisations`, // GET getAuthorisation_Menu / PUT save access
    approverFlags: (id) => `/admin/users/${id}/approver-flags`,  // GET / PUT SME & universal-approver flags (NFA_USER_MASTER)
    rules: (id) => `/admin/users/${id}/rules`,                   // GET applied rules
    rule: (id, ruleId) => `/admin/users/${id}/rules/${ruleId}`,  // PUT { applied }
    hr4uTrace: '/admin/users/hr4u/trace',             // GET ?email=  why is an employee missing?
    hr4uDiscrepancies: '/admin/users/hr4u/discrepancies', // GET Excel file of the last sync
    scope: '/admin/users/scope',                      // GET { allUnits, ouId, ouName } limit of an MDM user of one unit (Rule 12)
    hr4uDiscrepancyRows: '/admin/users/hr4u/discrepancies/rows', // GET ?notSaved=true
    hr4uMissing: '/admin/users/hr4u/missing',         // GET ?from&to&basis=created|modified|both
    hr4uImportList: '/admin/users/hr4u/import-list',  // POST { employeeCodes } (max 50)
    hr4uSearch: '/admin/users/hr4u',                  // GET ?search=  HR4U employee_master (MySQL) -> NFA_HR4U_EMPLOYEE
    hr4uSync: '/admin/users/hr4u/sync',               // POST  full HR4U sync now: employee_master, then NFA_USER_MASTER
    hr4uSyncErrors: '/admin/users/hr4u/sync-errors',  // GET   error files of the sync
    hr4uSyncErrorFile: (name) => `/admin/users/hr4u/sync-errors/${encodeURIComponent(name)}`,
    hr4uDownload: '/admin/users/hr4u/download',       // POST { employeeCodes } -> MSSQL employee_master
    hr4uImport: '/admin/users/hr4u/import',           // POST { employeeCode } -> employee_master + NFA_USER_MASTER insert/update
    hr4uExport: '/admin/users/hr4u/export',           // GET all / POST { employeeCodes } -> rows for the Excel export
    masterReview: '/admin/users/master-review',       // GET  NFA_USER_MASTER values missing in the master tables
    masterCorrect: (id) => `/admin/users/${id}/master-review`, // PUT corrected values
    businesses: '/lookups/businesses',                // GET   mstrSQL.getBusiness
    userTypes: '/lookups/user-types',                 // GET   mstrSQL.getUser_Type
    designations: '/lookups/designations',            // GET   mstrSQL.getDesignation
  },
  masters: {                                     // Master Maintenance (MDM only)
    designations: '/admin/masters/designations',      // GET
    designationActive: (code) => `/admin/masters/designations/${code}/active`, // PUT { active: 1 | 2 }
    lines: '/admin/masters/lines',                    // GET ?ouId= / POST { ouId, description, active }
    line: (code) => `/admin/masters/lines/${code}`,   // PUT
    // Generic master-table maintenance (Add/Edit/Active/Inactive)
    table: (key) => `/admin/masters/tables/${key}`,            // GET rows / POST { values }
    tableRow: (key, id) => `/admin/masters/tables/${key}/${id}`,         // PUT { values }
    tableActive: (key, id) => `/admin/masters/tables/${key}/${id}/active`, // PUT { active: 1 | 2 }
  },
  groups: {                                      // user groups (User Maintenance)
    list: '/admin/groups',                            // GET / POST
    item: (code) => `/admin/groups/${code}`,          // PUT
    members: (code) => `/admin/groups/${code}/members`, // GET / PUT { userIds }
    forms: (code) => `/admin/groups/${code}/forms`,   // GET / PUT { forms }
  },
  routing: {                                     // routing.aspx + JS/js_Routing.js
    search: '/admin/routings',                        // GET ?businessId&ouId&prgId&docType&budget  getSaved_Routing_Grid
    create: '/admin/routings',                        // POST  saveRouting (all levels in one transaction)
    remove: (id) => `/admin/routings/${id}`,          // DELETE deleteRouting (NR_ACTIVE = 2)
    update: (id) => `/admin/routings/${id}`,          // PUT { levels } edit levels of an existing strategy
    copy: '/admin/routings/copy',                     // POST target combination + levels -> new routing ID
    history: (id) => `/admin/routings/${id}/history`, // GET Present (NFA_ROUTING) + Logs (NFA_ROUTING_LOGS)
    list: '/admin/routings/list',                     // GET ?businessId&ouId[&prgId&docType&budget&lineId] all strategies, one row per level
    templateData: '/admin/routings/template-data',    // GET reference lists for the Excel template
    uploadValidate: '/admin/routings/upload/validate', // POST { rows }
    uploadCommit: '/admin/routings/upload/commit',    // POST { rows } (all or nothing)
    approvers: '/admin/routings/approver-candidates', // GET   fillDropdown 'fillAPVR' / 'fillAPVR_DOC'
    approverByEmail: '/admin/routings/approver-by-email', // GET ?ouId&email -> eligible approver (change-approver popup)
    restructurePreview: '/admin/routings/restructure/preview', // POST { activity, presentEmail, otherEmail } -> { routings[], documents[] }
    restructureApply: '/admin/routings/restructure/apply',     // POST preview request + selected routings[] / documents[]
    restructureApprovers: '/admin/routings/restructure/approvers', // GET people for the list boxes of Switch Approver
    restructureOptions: '/admin/routings/restructure/options', // GET filters of Switch Approver, document types with DoA, administrator yes / no
    nfaApprovers: '/admin/routings/nfa-approvers',    // GET ?documentNo= approvers of one NFA / PUT change one of them
    budgetTypes: '/lookups/budget-types',             // GET   mstrSQL.getBudgetMST
  },
  separation: {
    list: '/admin/separation',                        // GET   approvers about to separate with pending docs
    notify: '/admin/separation/notify',               // POST  queue SEPARATION OF APPROVER mails now
  },
  releasePlans: {                                // Release Strategy Allocation (NFA_USER_RELEASE_PLANS)
    strategies: '/admin/release-plans/strategies',    // GET ?businessId&ouId&prgId&docType&budget  one row per NR_CODE
    approvers: (code) => `/admin/release-plans/strategies/${code}/approvers`, // GET  view approvers of a strategy
    members: (code) => `/admin/release-plans/strategies/${code}/members`,       // GET  users who have the strategy
    candidates: (code) => `/admin/release-plans/strategies/${code}/candidates`, // GET  users of the unit without the strategy
    member: (code, userId) => `/admin/release-plans/strategies/${code}/members/${userId}`, // DELETE  take the strategy away
    users: '/admin/release-plans/users',              // GET ?search=  active users by name/mail/code
    allocations: '/admin/release-plans/allocations',  // GET ?userId=  active allocations
    allocate: '/admin/release-plans/allocate',        // POST { code, userId }
    deallocate: (id) => `/admin/release-plans/allocations/${id}`, // DELETE  deactivate allocation
  },
  scheduler: {                                        // In-app scheduler (NFA_SCHEDULED_JOBS)
    tasks: '/admin/scheduler/tasks',                  // GET  task catalogue
    jobs: '/admin/scheduler/jobs',                    // GET list / POST create
    job: (id) => `/admin/scheduler/jobs/${id}`,       // PUT update / DELETE
    jobActive: (id) => `/admin/scheduler/jobs/${id}/active`, // PUT ?active=
    jobRun: (id) => `/admin/scheduler/jobs/${id}/run`,       // POST start now (runs in the background)
    jobProgress: (id) => `/admin/scheduler/jobs/${id}/progress`, // GET  progress and steps of the running / last run
    jobLogs: (id) => `/admin/scheduler/jobs/${id}/logs`,     // GET run history
    jobEndpoints: (id) => `/admin/scheduler/jobs/${id}/endpoints`, // GET  sources and destinations
    jobEndpointTest: (id, endpoint) => `/admin/scheduler/jobs/${id}/endpoints/${endpoint}/test`, // POST request and response
    errorFile: (name) => `/admin/scheduler/error-files/${encodeURIComponent(name)}`, // GET  CSV
  },
  rules: {                                       // Rule Management (Administration > Rules)
    list: '/admin/rules',                             // GET / POST
    catalog: '/admin/rules/catalog',                  // GET menus and submenus a rule may contain
    allocations: '/admin/rules/allocations',          // GET active users with their rules and the options of each rule
    item: (id) => `/admin/rules/${id}`,               // PUT / DELETE
    users: (id) => `/admin/rules/${id}/users`,        // GET / PUT { userIds }
    access: (userId) => `/admin/access/${userId}`,    // GET / PUT [entries]  ACCESS_MGMT_TABLE
  },
  templates: {                                   // saved Find NFA templates (NFA_TEMPLATE)
    list: '/templates',                               // GET ?screen= / POST
    item: (id) => `/templates/${id}`,                 // DELETE
  },
  agent: {                                       // NAFA chat assistant
    start: '/agent/start',                            // GET  financial years, current year, rights
    chat: '/agent/chat',                              // POST { message, context, financialYear } -> reply
    query: '/agent/query',                            // POST { filter, intent, removeChip, financialYear } -> reply
    download: (id) => `/agent/exports/${encodeURIComponent(id)}`, // GET  Excel file (owner only, expires)
  },
  push: {                                        // Firebase (FCM) web push
    status: '/push/status',                           // GET   is push switched on server-side
    register: '/push/register',                       // POST  { token }
    unregister: '/push/unregister',                   // POST  { token }
  },
  logs: {
    search: '/nfa-logs/search', // POST getLog_Data (filter payload)
    stages: '/nfa-logs/stages',                        // POST [documentNo] -> per-stage timeline
    activityLog: '/nfa-logs/activity-log',             // POST ActivityLogFilter -> Activity Log Report (Requirement 6)
    myUnits: '/nfa-logs/my-units',                     // GET ?area=FIND|REPORT|DASHBOARD|ACTIVITY  assigned operating units
    userContext: '/nfa-logs/user-context',             // GET  getUser_Details
    filterOptions: (key) => `/nfa-logs/filters/${key}`,// GET  getFilterDDN
  },
});
