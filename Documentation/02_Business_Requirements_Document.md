# 02 · Business Requirements Document (BRD) – NFA Modernisation

| Item | Value |
|---|---|
| Application | NFA – Notes For Approval |
| Organisation | Dalmia Bharat Limited |
| Document version | 1.0 (Phase 1 – front end) |
| Prepared from | Analysis of legacy source `NFA.zip` (VB.NET Web Forms, .NET Framework 4.7) |
| Date | 01-Dec-2026 |

---

## 1. Purpose
NFA digitises the corporate "Note For Approval" process: an employee drafts a proposal (capex, revenue,
commercial purchase, policy…), the system routes it through a **release strategy** (approval levels based on
document type, plan, cost/DoA, operating unit and department), approvers approve / return / reject / forward it,
and reviewers can be consulted (collaboration / peer review). The legacy Web Forms application is being
replaced by a responsive React + ASP.NET Core application **without changing business behaviour**.

## 2. Scope

### 2.1 In scope (this programme)
| # | Legacy page | New screen |
|---|---|---|
| 1 | `nfaLogin.aspx` | Login – **LDAP** and **Azure (Entra ID) SSO** |
| 2 | *(new)* | **Dashboard** – landing page after login |
| 3 | `F1311461518131.aspx` | Compose NFA – General / Capex |
| 4 | `packingBag.aspx` | Commercial – Packing Bag |
| 5 | `fuelproc.aspx` | Commercial – Fuel Procurement |
| 6 | `commercialService.aspx` | Commercial – Commercial Service |
| 7 | `CommercialRawMaterial.aspx` | Commercial – Raw Material |
| 8 | `nfaApproval.aspx` | NFA Approval inbox |
| 9 | `mpReview.aspx` | Peer Review |
| 10 | `logs.aspx` | NFA Logs (search / report) |
| 11 | `mentuser.aspx` | Administration – User Maintenance |
| 12 | `routing.aspx` | Administration – Release Strategy (routing) |

### 2.2 Out of scope
* **Human Resource** menu and its screens (removed by business decision).
* `genericID_maintenance.aspx` (excluded by business decision).
* Other legacy pages not listed above (cement concession, capex DoA, routing master, user maintenance, etc.) – to be scheduled separately.

## 3. Stakeholders & user roles

| Role | Legacy source | Capabilities |
|---|---|---|
| **Initiator / Creator** | `NFA_USER_MASTER` | Create, save draft, submit, re-submit returned NFAs, upload attachments, delete drafts |
| **Approver** | `NFA_FOR_APPROVAL.NFA_APPROVER_ID` | Approve, return (to a chosen earlier user), reject, request collaboration |
| **HR representative approver** | `NUM_HR_REPRESENTATION > 0` | *Forward* the NFA to additional approvers instead of approving |
| **SME initiator** | `mstrSQL.getSMEInitiator` | Raise SME review requests |
| **TSM** | `TSMID` / `TSMDOC_ID` app settings | Maintain dealer address for TSM document type |
| **Peer reviewer / collaborator** | `NFA_PEER_REVIEW` | Answer review questions |
| **Administrator** | `NUM_USER_TYPE = 4` | Bypasses per-form authorisation checks |

Per-form rights come from `NFA_USER_AUTHORISATION` (ACCESS, CREATE, MODIFY, DELETE, VIEW) keyed by the form id
(e.g. `packingBag`, `nfaApproval`).

## 4. Functional requirements

### FR-01 Authentication
| ID | Requirement |
|---|---|
| FR-01.1 | Users sign in with **domain credentials (LDAP/AD)**. Legacy: `DirectoryEntry("LDAP://<domain>", user@domain, pwd, Secure)`. |
| FR-01.2 | Users can sign in with **Microsoft Entra ID (Azure) SSO** (OpenID Connect, MSAL). |
| FR-01.3 | After authentication the user must exist and be active in `NFA_USER_MASTER`; the profile (user id/code/name, business, OU, PR group, department, user type) is loaded. |
| FR-01.4 | Invalid credentials, unavailable directory and SSO failures show clear messages; passwords are never stored or logged. |
| FR-01.5 | **Idle timeout 600 s** (legacy `IdealTimeOut`) with a warning 60 s before sign-out. |
| FR-01.6 | Sign-out clears the session (legacy deleted cookie `nfa_userInfo`); SSO sign-out also signs out of Entra ID. |
| FR-01.7 | Old links to `*.aspx` pages redirect to the equivalent new page. |

### FR-02 Navigation & layout
| ID | Requirement |
|---|---|
| FR-02.1 | Side menu groups as in `NFA_MENU_GROUP` / `NFA_DOCUMENT_SCREEN` (Compose, Commercial, Approvals, Reports) **excluding Human Resource**. |
| FR-02.2 | User card shows `code/NAME`, `business/OU`, `department (PR group)`, role – as in Site.Master. |
| FR-02.3 | Bell notification shows pending approvals per NFA type (legacy `getApprover_Pending`). |
| FR-02.4 | Each screen checks form-level authorisation; without access show "Access Denied … contact the administrator". |

### FR-03 Dashboard (new)
KPIs (pending with me, my drafts, under approval, approved + value, open peer reviews, average approval days),
6-month submitted vs approved trend, pending by NFA type, recent documents, quick links to every compose screen.

### FR-04 Compose NFA – General / Capex (`F1311461518131`)
| ID | Requirement |
|---|---|
| FR-04.1 | Header: NFA ID (system generated), date, plan (Budgeted / Non-Budgeted), creator, document type, OU, department. |
| FR-04.2 | Tabs: **Proposal** (title ≤150, cost in Lacs + amount in words, linked proposal, budget details), **Description** (objective & background, business challenge, proposal, required approval, intangible benefits), **Gain & Payback**, **Clarification**, **Collaboration**, **Attachments**, **Approvals**. |
| FR-04.3 | Gain: Lacs/year, type (Recurring/Onetime), term (Long/Short), clinker & cement Rs/MT, ROI months. Loss: same + *loss reversible* (Yes/No) and timeline (year/month/days). |
| FR-04.4 | Custom approvers button for custom NFA types – ordered list of approvers becomes levels 1..n (`[{ID,LVL,DOC}]`). |
| FR-04.5 | Release strategy preview for the chosen type/plan/cost; submit is blocked if none exists ("Release strategy not found…"). |
| FR-04.6 | Actions: Save Draft, Submit, Print preview, New, My NFAs (view / edit / delete). |

### FR-05 Commercial NFAs (packing bag, fuel, service, raw material)
| ID | Requirement |
|---|---|
| FR-05.1 | Header as FR-04.1 but **plan fixed to Budgeted (disabled)**, **multiple operating units**, **department preset & locked**: Packing Bag 242, Fuel 243, Commercial Service 242, Raw Material 247. |
| FR-05.2 | Proposal tab: subject (≤150), cost (Lacs), price increase (%), linked proposal, description (rich text; 400-char limit except Commercial Service). |
| FR-05.3 | Tabs: Proposal, Clarification, Collaboration, Attachments, Approvals. |
| FR-05.4 | Save as draft first (number generated) – **submit requires an NFA number**. |

### FR-06 Attachments
Allowed: pdf, xls, xlsx, doc, docx, ppt, pptx, jpg, jpeg, png, zip, rar · max **10 MB per file** and **10 MB per NFA in total** ·
description mandatory (≤200) · files uploaded before the first save are linked when the NFA is saved · un-linked uploads of
the user are purged when a compose screen opens (`removeUnwanted_Uploaded`).

### FR-07 NFA Approval inbox (`nfaApproval`)
| ID | Requirement |
|---|---|
| FR-07.1 | Buckets: **Pending**, **Approved**, **Rejected**; advance filter: FY, month (needs FY), NFA type, OU, department, document type, document number (last segment), description (≥10 chars). |
| FR-07.2 | Card per NFA: type, number, cost, FY, date, owner, business, OU, department, days with you, proposal. |
| FR-07.3 | Pending actions: **Approve** (or **Forward** for HR-representation users), **Return** (choose user + remarks), **Reject** (remarks), **Collaboration** (users + comment), **SME** (if SME initiator), **TSM** (dealer address, if TSM user & TSM document type). Always: **Review** (print preview), **Files** (if attachments). |
| FR-07.4 | NFAs with initials **CC** must be reviewed before approve/forward ("Please review the document and try again"). |
| FR-07.5 | When the NFA is actioned, open peer reviews are pre-closed with comment "Review pre-closure occurred !!". |

### FR-08 Peer Review (`mpReview`)
Filters All / Answered / Unanswered / Pre-Closed + advance filter; card shows proposal, initiator (name, date, comment),
reviewer (name, date, comment); actions **Comments** (only when unanswered – legacy `checkComments_Submit`), **Review**, **Files**.
"No peer review in your bucket" when empty.

### FR-09 NFA Logs (`logs`)
Filters: NFA numbers (comma separated last segments), description (≥5 chars), date type (submitted / received for approval / action) + range,
cost range, FY, month, document group, document type, status, plant, department, creators, approvers, collaborators, reviewers.
Grid: NFA ID, description, FY, submitted date, plant, department, group, document type, plan, cost (₹ Lac), owner, status, proposal, attachment.
Status text rule: "FORWARDED FOR APPROVAL" → "TO BE ATTENDED BY <user>", "RETURNED" → "RETURNED TO <user>". Download to Excel/CSV.

### FR-10 User Maintenance (`mentuser`)
| ID | Requirement |
|---|---|
| FR-10.1 | List all users of `NFA_USER_MASTER` (code, name, e-mail, business, OU, function/department, user type, status) with filters by business, OU, department and status. |
| FR-10.2 | **Create user**: code (numeric), domain user name (without domain), name (stored in upper case), e-mail, business, OU, department, designation, user type, status, SME initiator, SME, unit-universal approver, universal approver. Audit: created date/by. |
| FR-10.3 | **Edit user**: only user type, status, SME initiator, SME, unit-universal approver, universal approver and designation can be changed (legacy `UPDATE`); identity/organisation fields are read-only. Audit: changed date/by. |
| FR-10.4 | **Authorisation**: list every registered form (`NFA_FORMS`) with an *Access* switch per user (`NFA_USER_AUTHORISATION.NUA_ACCESS`). View/Create/Change/Delete columns are shown disabled, as in the legacy screen. |
| FR-10.5 | Flags use legacy values: Yes = 1, No = 0, *Select* (not set) = 2; Status Active = 1 / Inactive = 0. |

### FR-11 Release Strategy (`routing`)
| ID | Requirement |
|---|---|
| FR-11.1 | A release strategy (routing id `NR_CODE`) is identified by **Business + OU + PR group + Document type + Budgeted/Non-budgeted**; OU list depends on business, approver list on OU/PR group/document type. |
| FR-11.2 | **Search** loads the saved levels (level, approver, business, OU, PR group, document type, budget, amount) and the routing id; Add/Save are then disabled. |
| FR-11.3 | **Add** appends a level L-01, L-02… with approver and amount (DoA limit, Rs. Lacs); header becomes locked; duplicate approver not allowed; if a strategy already exists it is loaded instead. Unsaved levels can be removed (levels re-numbered). |
| FR-11.4 | **Save** stores all levels and returns "Routing created successfully. Routing ID : n". **Delete** deactivates the routing (`NR_ACTIVE = 0`): "Routing ID : n deleted successfully." **Reset** clears the screen. |
| FR-11.5 | **Switch Approver** in two steps. *Search* by e-mail shows two tables with row selection (single, multiple, all): routing levels (`NFA_ROUTING`) and documents (`NFA_FOR_APPROVAL`). *Save* applies the ticked rows: *Swap* (present → new approver; pending / not-yet-reached documents move too), *Add after* / *Add before* (a reference approver; the new approver is inserted by level in the routing and in unfinished documents whose level has not been reached; confirmation required), *Remove* (allowed only when no document is pending with the approver). Levels are re-sequenced (`MAINTAIN_RS_LEVEL`). Result "All routing successfully restructured". |

## 5. Business rules (traceable to legacy code)

| ID | Rule | Source |
|---|---|---|
| BR-01 | Title/subject must be **more than 15 characters**. | `mandatoryFields` |
| BR-02 | Cost (Lacs) must be **> 0**. | `mandatoryFields` |
| BR-03 | Document type is mandatory. | `verifyFields` |
| BR-04 | ROI CAPEX: total gain required; on submit with gain/loss category, CAPEX ROI (gain) required. | `mandatoryFields` |
| BR-05 | Loss reversible = Yes ⇒ at least one of year / month / days. Empty clinker/cement values default to 0. | `mandatoryFields` |
| BR-06 | Commercial: description mandatory; at least one OU. | `packingBag.mandatoryFields`, `createMaster_NFA` |
| BR-07 | Status 9 approved / 5 rejected / 1–2 in transit ⇒ no modification or upload. | `btnUpload_Click`, `createMaster_NFA` |
| BR-08 | Draft = 0; returned = draft with return flag; returned NFAs are re-submitted with a reply to the approver. | `docGrid_RowDataBound`, `reply_DIVCP` |
| BR-09 | My-NFA actions: draft/returned → view, edit, delete; bin (5) → view, delete; in approval (2) / approved (9) → view only. | `docGrid_RowDataBound` |
| BR-10 | Amount in words uses Indian grouping (Thousand, Lacs, Crores) and ends with "Only". | `numberToWordsIndian` |
| BR-11 | Attachment rules (FR-06). | `btnUpload_Click` |
| BR-12 | Collaboration requires comment, ≥1 recipient, valid user and NFA number. | `generatePeer()` |
| BR-13 | TSM dealer address requires name, address, city, pincode, document number. | `updateVendor_Address()` |
| BR-14 | Access denied when `NUA_ACCESS ≤ 0` unless `NUM_USER_TYPE = 4`. | `getMy_authorisation` |
| BR-15 | Session idle timeout 10 minutes. | `Site.Master` |
| BR-16 | New user: numeric code, user name without domain, valid e-mail, business/OU/department, user type and status mandatory. | `btnEdit_User_ServerClick` (INSERT) |
| BR-17 | Edit user changes only type, status, SME flags, universal-approver flags, designation. | `btnEdit_User_ServerClick` (UPDATE) |
| BR-18 | Routing header needs all five keys before search/add; approver cannot repeat within a strategy. | `getGrid_Data_From_Service`, `AddGridRow` |
| BR-19 | Switch approver: activity and e-mails mandatory; e-mails must belong to existing employees; at least one row must be selected; remove is blocked while documents are pending with the approver. | `updateRouting_SWAP`, `SwapApprover`, `addApprover` |

## 6. Document status lifecycle

```
 New ──Save Draft──► Draft(0) ──Submit──► Under approval(1/2) ──last level approves──► Approved(9)
   ▲                    │  ▲                     │        │
   │                Delete  └──Re-submit + reply──┘Return   └──Reject──► Rejected(5)
   └────────────────────┘ (bin)
```

## 7. Non-functional requirements

| Area | Requirement |
|---|---|
| Responsiveness | Desktop, laptop, tablet, phone; no horizontal scrolling; fluid font sizes (`clamp()`); tables become cards on phones. |
| Offline assets | Bootstrap, Font Awesome (CSS + WOFF2) and all JS served locally; **no CDN / Google Fonts**. Verified by `npm run verify:offline`. |
| Security | HTTPS; Entra ID / LDAP; JWT validation; role & form authorisation; parameterised SQL; HTML sanitisation of rich text; CSV formula-injection protection; tokens kept in memory (not localStorage); secure HttpOnly refresh cookie; rate-limited login; no internal errors shown to users. |
| Logging (phase 2) | Every request/response logged to daily text files *and* `ApplicationLogs` table with correlation id; secrets redacted. |
| Usability | Toast notifications, confirmation before destructive actions, loading indicators, empty states, keyboard accessible dialogs. |
| Browser support | Current Edge, Chrome, Firefox, Safari (latest two versions). |
| Hosting | Windows IIS and Linux (Nginx + systemd). |

## 8. Assumptions & open questions (please confirm)
1. **Menu content** is DB-driven (`NFA_MENU_GROUP`, `NFA_DOCUMENT_SCREEN`). The new menu mirrors the in-scope pages; the API will return the DB menu minus Human Resource. Please confirm group names/order.
2. Legacy F1311461518131 shows **BUD/UBD radio buttons** whose handlers are commented out; the new UI keeps only the *Plan* drop-down. Confirm.
3. The extra blank column in the commercial approvals grid appears to be an approver swap/add action (`SwapApprover`, `addApprover`). Not exposed in phase 1 – confirm whether initiators should use it.
4. E-mail notifications (`mailService.asmx`, `execute_Mail_Tasks`) will be sent by the API in phase 2 – confirm SMTP settings and templates.
5. Azure tenant/app registration details and the AD domain for LDAP are required for phase 2.
6. Dashboard KPIs are new; confirm definitions (e.g. "average approval days" = submit → final approval).
7. **mentuser authorisation save:** the legacy authorisation dialog has an OK button with no server handler (changes were never saved). The new screen **saves** the Access switches. Confirm this is desired.
8. **mentuser filters:** the Business/OU/Department filters at the top of the legacy page were never bound; the new screen makes them work (client-side filter).
9. **routing Edit button:** the legacy grid shows an *Edit* icon with no action; the new screen omits it (changes are done by Delete + recreate or Switch Approver). Confirm.
