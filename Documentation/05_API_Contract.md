# 05 · API Contract (implemented by Backend/NFA.Api)

All URLs are relative to `VITE_API_BASE_URL` (default `/api`). The single source in code is
`Frontend/src/services/api/apiEndpoints.js`. The API implements these routes under `/api` and documents them in Swagger (`/swagger`, non-production).

## Standard response envelope
```json
{
  "success": true,
  "statusCode": 200,
  "message": "Record retrieved successfully",
  "data": {},
  "errors": null,
  "timestamp": "2026-12-01T12:00:00Z",
  "correlationId": "c0a8012e-…"
}
```
* HTTP status **always equals** `statusCode`; failures never return 200.
* `errors` for 400/422: `{ "fieldName": ["message", …] }`.
* The client sends `Authorization: Bearer <token>` and `X-Correlation-ID`; the API echoes the correlation id.
* Axios interceptor behaviour: unwraps `data`; on 401 tries `POST /auth/refresh` once, then signs the user out.

## Endpoints

| Area | Method & path | Purpose | Legacy |
|---|---|---|---|
| Auth | `POST /auth/ldap/login` `{username,password}` → `{accessToken,expiresIn,user}` | LDAP login (rate-limited) | nfaLogin btnLogin_Click |
| | `POST /auth/sso/exchange` `{idToken}` → same | Map Entra ID user to NFA profile | – |
| | `POST /auth/refresh` | New access token from HttpOnly cookie | – |
| | `POST /auth/logout` | Revoke refresh token | Log_Out |
| | `GET /auth/me` | Current profile | cookie nfa_userInfo |
| | `GET /auth/permissions/{formId}` → `{access,create,modify,delete,view,userType}` | Form rights | getAuthorisation |
| Menu | `GET /menu` | Menu groups/items (HR excluded) | Create_Main_Menu |
| Dashboard | `GET /dashboard/summary`, `/dashboard/pending-by-type`, `/dashboard/recent-documents`, `/dashboard/summary/trend` | KPIs | getApprover_Pending |
| Lookups | `GET /lookups/document-types?screen=&groupCode=` | Document types (+ `isCustom`) | getDocumentType |
| | `GET /lookups/budget-plans`, `/operating-units?businessId=`, `/operating-units/by-release-strategy?docType=&budget=&department=`, `/departments`, `/financial-years`, `/nfa-types`, `/document-statuses`, `/users?search=` | Drop-downs | getPlan, getOU, getOU_BYVAL, getPRGroup, getFilterDDN |
| NFA | `GET /nfa/documents/mine?screen=` | My NFA list | docGrid / createDocument_Menu |
| | `GET /nfa/documents/{no}` | Master + transaction fields | getSavedDocmst / getSavedDoctrn |
| | `POST /nfa/documents` (201) | Create draft | createNFA_Master(0) |
| | `PUT /nfa/documents/{no}` | Update draft | createNFA_Master(0) |
| | `POST /nfa/documents/{no}/submit` | Submit | createNFA_Master(1) |
| | `POST /nfa/documents/{no}/resubmit` `{replyText}` | Re-submit returned NFA | rtnProcess_Approval |
| | `DELETE /nfa/documents/{no}` (200) | Delete draft | removeDraftNFA (REMOVE_NFA) |
| | `GET /nfa/routing/preview?docType=&budget=&cost=&ou=&prg=` | Release strategy | getRouting / gsrou / gsrou_capex |
| | `GET /nfa/documents/{no}/approvals` · `/clarifications` · `/collaborations` | Tabs | gridRS, getClarification_Data, getCollaboration_Data |
| | `GET /nfa/custom-approvers` · `POST /nfa/documents/{no}/custom-approvers` `[{ID,LVL,DOC}]` | Custom matrix | customApprovers, btnCreate_Custome_Apvr |
| | `GET /nfa/documents/{no}/report` | Print preview | genReport |
| Attachments | `GET /nfa/documents/{no}/attachments`, `GET /attachments/temp` | List | getFiles_avl |
| | `POST /attachments` (multipart: file, description, documentNo) | Upload (type/size rules) | UPLOAD_FILE sproc |
| | `GET /attachments/{id}/download` | Download | genDownloadFile |
| | `DELETE /attachments/{id}` | Delete | removeAttachment |
| Approval | `GET /approvals?bucket=&financialYear=&month=&nfaType=&documentType=&operatingUnit=&department=&documentNo=&proposal=` | Inbox | getDoc_Approvals |
| | `GET /approvals/{nfaId}/return-users` | Return targets | fillModal |
| | `POST /approvals/{nfaId}/approve` · `/return` · `/reject` `{documentNo,remarks,returnToUserId}` | Actions | Process_Approval / Process_Return / Process_Reject |
| | `GET /approvals/forward-candidates` · `POST /approvals/{nfaId}/forward` | Forward (HR representation) | customApproversCC, AddAdditional_Approver |
| | `GET /collaborations/candidates` · `POST /collaborations` `{documentNo,userIds,remark,kind}` | Collaboration / SME | getDocumentApprover, generatePeer_Click |
| | `GET`/`PUT /approvals/tsm/{no}/vendor-address` | TSM dealer address | getVendorAddress, TSMAddressUpdate |
| Peer review | `GET /peer-reviews?status=9|1|0|2` | My reviews | mpReview.getReviews |
| | `GET /peer-reviews/{no}/{qid}/can-reply` · `POST …/reply` `{comment}` | Reply | checkComments_Submit, submitComments_Click |
| Users (mentuser) | `GET /admin/users` · `GET /admin/users/{id}` | User list / details | getUser_List |
| | `POST /admin/users` (201) · `PUT /admin/users/{id}` | Create / update (update limited to type, status, SME & approver flags, designation) | btnEdit_User_ServerClick |
| | `GET`/`PUT /admin/users/{id}/authorisations` `[{form,access}]` | Screen access | getAuthorisation_Menu |
| | `GET /lookups/businesses` · `/lookups/user-types` · `/lookups/designations` | Drop-downs | getBusiness, getUser_Type, getDesignation |
| Release strategy (routing) | `GET /admin/routings?businessId&ouId&prgId&docType&budget` → `{routingId, levels[]}` or 404 | Search | getSaved_Routing_Grid |
| | `POST /admin/routings` `{businessId,ouId,prgId,docType,budget,levels:[{level,approverId,amount}]}` (201) | Save all levels in one transaction | saveRouting |
| | `DELETE /admin/routings/{id}` | Deactivate | deleteRouting |
| | `GET /admin/routings/approver-candidates?businessId&ouId&prgId&docType` | Approver list | fillDropdown (fillAPVR) |
| | `POST /admin/routings/restructure/preview` `{activity 1-4, presentEmail, otherEmail}` → `{approverId, approverName, routings[], documents[]}` | Switch approver step 1: routing levels (SQL-1) and documents (SQL-2) for the approver | SwapApprover, addApprover |
| | `POST /admin/routings/restructure/apply` `{activity, presentEmail, otherEmail, routings[{routingId, level}], documents[{nfaId, documentNo}]}` | Switch approver step 2: saves the selected rows (swap / add after / add before / remove) in one transaction; 409 if rows changed since the search; 422 when removing an approver who still has pending documents | SwapApprover, addApprover |
| | `GET /lookups/budget-types` | Budgeted / Non-budgeted | getBudgetMST |
| Logs | `POST /nfa-logs/search` (filter body) · `GET /nfa-logs/user-context` | Logs | getLog_Data, getUser_Details |


## Implementation notes (back end)
* **Document numbers** contain `/` and are sent URL-encoded in one path segment (`NFA%2FCEM%2F2526%2F000011`); the API validates them against `^[A-Za-z0-9/\-_.]{3,60}$`.
* **Submit without a draft:** `POST /nfa/documents/new/submit` creates and submits in one call.
* **Upload kinds:** multipart field `kind` = 0 attachment (default), 5 peer-review attachment, 7 return-reply attachment. File signature is checked against the extension.
* **Status codes used:** 200, 201, 400 (validation, `errors` per field), 401 (no/expired token), 403 (no form authorisation / not your document), 404, 409 (state conflict, e.g. already approved), 422 (business rule, e.g. release strategy not found), 429 (rate limit), 500, 503 (database or directory unreachable).
* **Authorisation:** every endpoint needs the API's JWT except login, SSO exchange, refresh, logout and `/api/health`. Screen endpoints also check `NFA_USER_AUTHORISATION.NUA_ACCESS` for the legacy form id (user type 4 = administrator bypass).
* **Saved credentials:** `PUT /admin/users/{id}/credential` `{userName,password}` – stored encrypted by SQL Server (see document 08).
* **Extra endpoints:** `GET /health`, `GET /nfa-logs/filters/{key}` (financial-years, nfa-types, plants, departments, document-types, months, statuses, creators, approvers, collaborators, reviewers), `GET /lookups/users?kind=CRT|APV|CBI|CBR`.
