/**
 * NAFA knowledge base — "how-to / what-is" questions about the NFA application that NAFA answers directly,
 * without hitting the document-search API. Data questions (NFA numbers, counts, "pending with me", exports)
 * keep going to the API; this covers the "how does X work / where do I do Y" questions.
 *
 * Each entry: { id, category, q, a, keywords }. `matchFaq(text)` scores the message against the keywords
 * (and the question words) and returns the best entry when the score clears a confidence threshold, along
 * with a few related questions to offer as suggestions.
 */

export const NAFA_FAQ = [
  // ---- Creating NFAs -------------------------------------------------------
  { id: 'create-nfa', category: 'Creating NFAs',
    q: 'How do I create a new NFA?',
    a: 'Open the relevant NFA type from the menu — General NFA (Capex / Opex), Commercial NFA (Packing Bag, Fuel, Service, Raw Material) or Custom NFA — fill in the proposal title, plan (Budgeted / Unbudgeted), document type and cost, add any attachments, then Save Draft. When you are ready, click Submit to send it into the approval workflow.',
    keywords: ['create', 'new', 'raise', 'make', 'start', 'initiate', 'nfa', 'note', 'draft', 'compose'] },
  { id: 'nfa-types', category: 'Creating NFAs',
    q: 'What are the different NFA types?',
    a: 'There are three families: General NFA (Capex and Opex), Commercial NFA (Packing Bag, Fuel, Service and Raw Material) and Custom NFA (you choose the approvers yourself). The type you pick decides the release strategy and the DoA rules that apply.',
    keywords: ['types', 'kinds', 'categories', 'general', 'commercial', 'capex', 'opex', 'custom', 'difference'] },
  { id: 'save-draft', category: 'Creating NFAs',
    q: 'What is the difference between saving a draft and submitting?',
    a: 'Save Draft stores the NFA with a document number but keeps it with you — nothing is sent for approval and you can keep editing it. Submit locks the proposal and routes it to the first approver in the release strategy (or to your first chosen approver for a Custom NFA).',
    keywords: ['draft', 'save', 'submit', 'difference', 'submitting', 'submission'] },

  // ---- Custom NFA ----------------------------------------------------------
  { id: 'custom-nfa', category: 'Custom NFA',
    q: 'How do I use a Custom NFA and choose my own approvers?',
    a: 'Open Custom NFA from the menu — the document type is set to "Custom". Click the "Choose Approvers" button next to the Type field; a popup lists the available approvers. Pick the approvers you need and arrange their order: the order you choose IS the level of approval (first chosen = level 1, next = level 2, and so on). You can be the first approver yourself: your level is approved automatically when you submit, and at least one other approver is needed. DoA limits do not apply to a Custom NFA. Save and submit as usual.',
    keywords: ['custom', 'choose', 'pick', 'select', 'approvers', 'own', 'matrix', 'sequence', 'order', 'level', 'create', 'raise', 'new'] },
  { id: 'custom-doa', category: 'Custom NFA',
    q: 'Does DoA apply to a Custom NFA?',
    a: 'No. A Custom NFA is routed entirely by the approver matrix you choose, so the delegation-of-authority (DoA) limit and release strategy are not applied. The Max DoA and Release Strategy fields show "N/A" / "CUSTOM".',
    keywords: ['custom', 'doa', 'delegation', 'authority', 'limit', 'apply', 'release', 'strategy'] },

  // ---- Approvals -----------------------------------------------------------
  { id: 'approve', category: 'Approvals',
    q: 'How do I approve or reject an NFA assigned to me?',
    a: 'Go to NFA Approval. Documents waiting for you appear under the Pending tab. Open one to review it, then approve or reject it with your remark. Approving moves it to the next level; the last approval marks the document Approved.',
    keywords: ['approve', 'reject', 'action', 'approval', 'attend', 'pending', 'decision', 'authorize'] },
  { id: 'approval-badge', category: 'Approvals',
    q: 'Why does the bell show pending items but NFA Approval is empty?',
    a: 'The bell shows the last activity of a document, only to the people who have to know it: the approver who holds it now, the creator and the approver who started the return when it is returned to the creator, the creator when it is rejected or fully approved, and the reviewers or the requester for peer and SME reviews. A review request opens the Unanswered list of the review page. When the document moves on, the notification disappears.',
    keywords: ['bell', 'badge', 'count', 'pending', 'empty', 'nothing', 'notification', 'mismatch', 'number'] },
  { id: 'approval-grid', category: 'Approvals',
    q: 'What do the symbols and the Age column in the approval grid mean?',
    a: 'The Status column uses symbols instead of words — e.g. a tick for approved/forwarded, so the grid stays compact. The Age column (clock icon) shows how many days the document has been sitting with the current approver. The DoA Limit column header shows the rupee symbol with (Lacs).',
    keywords: ['symbol', 'symbols', 'age', 'ageing', 'clock', 'column', 'grid', 'tick', 'status', 'icon'] },
  { id: 'reminder', category: 'Approvals',
    q: 'How do I send a reminder to an approver?',
    a: 'In the approval / tracking grid, use the pink reminder button (shown as a closed-envelope icon) on the document row. It sends a reminder mail to the approver the document is currently waiting with, and the reminder is recorded in the Activity Log.',
    keywords: ['reminder', 'remind', 'nudge', 'chase', 'envelope', 'pink', 'mail', 'email', 'follow'] },

  { id: 'special-characters', category: 'Creating NFAs',
    q: 'Why can I not type an apostrophe or start a new line?',
    a: 'Text fields accept plain text only. The Enter key adds no line, and apostrophes, quotes, angle brackets and some other special characters are removed as you type or paste. Letters, digits, spaces and . , - _ / ( ) : % & + @ ₹ # ? are allowed.',
    keywords: ['apostrophe', 'special', 'characters', 'character', 'enter', 'line', 'quote', 'type', 'typing', 'bold', 'format', 'html'] },
  { id: 'templates', category: 'Find NFA',
    q: 'How do Find NFA templates work?',
    a: 'Set the filters and columns, then click the save button next to Template and enter a name. Only you see your template. An administrator can also publish a template for all users; you can load it, but not change it.',
    keywords: ['template', 'templates', 'save', 'saved', 'filter', 'filters', 'share', 'publish'] },

  // ---- Returns & resubmit --------------------------------------------------
  { id: 'return', category: 'Returns & Resubmit',
    q: 'What happens when a document is returned?',
    a: 'An approver can return a document to an earlier person (another approver or the creator) with a remark instead of rejecting it. The document shows a Returned status and a return-remark banner, and the return is written to the Activity Log. The person it is returned to can make changes and send it back.',
    keywords: ['return', 'returned', 'send back', 'sent back', 'remark', 'banner', 'revert'] },
  { id: 'resubmit', category: 'Returns & Resubmit',
    q: 'How does resubmitting a returned NFA work?',
    a: 'The reply window shows the return chain: who returned the document to whom, with every remark. By default the document goes to the approver who started the return; you can choose an intermediate approver instead. Approvers who returned it after the chosen one are bypassed. An intermediate approver answers next, and then the document goes on to the approver who started the return. A proper reply is required (at least 10 characters and two words). The Clarification tab shows the complete sequence.',
    keywords: ['resubmit', 'resubmitting', 'returned', 'edit', 'creator', 'again', 'skip', 'auto', 'resend'] },
  { id: 're-approve', category: 'Returns & Resubmit',
    q: 'A document was returned to me as an approver. What do I do?',
    a: 'It is shown as Returned in NFA Approval with a Re-Approve button. Answer the return text, change the proposal, description, payback or attachments if needed, choose who receives the document in the return chain and click Re-Approve. The changed fields are named in the Activity Log.',
    keywords: ['re-approve', 'reapprove', 'returned', 'approver', 'modify', 'change', 'reply', 'answer'] },
  { id: 'edit-returned', category: 'Returns & Resubmit',
    q: 'Can the creator edit a document after it is returned?',
    a: 'Yes. Once a document is returned to the creator, the Edit option becomes available so the creator can change the proposal, add or remove attachments, and resubmit. The NFA value, document type and plan stay as submitted. Attachments can be changed only while the document is returned to you, not while it is in approval.',
    keywords: ['edit', 'change', 'modify', 'creator', 'returned', 'attachment', 'attachments', 'update'] },

  // ---- Peer / SME review ---------------------------------------------------
  { id: 'peer-review', category: 'Peer / SME Review',
    q: 'What is peer / SME review and how do I start one?',
    a: 'Peer (SME) review lets you ask colleagues to comment on a document before or during approval. Start one from the review option and pick the reviewers from the checklist — five users are shown up front and your chosen reviewers appear as Recipients. Each reviewer can reply with comments, and every step is written to the Activity Log.',
    keywords: ['peer', 'sme', 'review', 'reviewer', 'collaborate', 'comment', 'consult', 'opinion', 'recipients'] },
  { id: 'peer-save', category: 'Peer / SME Review',
    q: 'Why could a second reviewer not save their comments before?',
    a: 'That was a bug where a second reviewer was blocked after the first reply was auto-saved. It is fixed — each reviewer can now save and update their own comments independently, and the review activity is logged.',
    keywords: ['peer', 'review', 'save', 'comment', 'error', 'already', 'second', 'reviewer', 'cannot'] },

  // ---- Attachments ---------------------------------------------------------
  { id: 'attachments', category: 'Attachments',
    q: 'When can I add or change attachments?',
    a: 'You can add attachments while creating or editing a draft, and while a document is returned to you. Attachments cannot be changed once the NFA is in approval; when a returned document is resubmitted, the changed attachments travel with it to the approver it is pending with.',
    keywords: ['attachment', 'attachments', 'file', 'upload', 'document', 'attach', 'add', 'remove'] },

  // ---- Find NFA ------------------------------------------------------------
  { id: 'find-nfa', category: 'Find NFA',
    q: 'How do I search for NFAs in Find NFA?',
    a: 'Open Find NFA (the renamed NFA Logs). Use the filter panel — NFA description, creation / received / action date, financial year, month, document group and type, status, operating unit, department, creators, approvers and collaborators — then search. You can export the filtered results to Excel or CSV.',
    keywords: ['find', 'search', 'logs', 'look', 'filter', 'locate', 'lookup', 'query'] },
  { id: 'find-excel', category: 'Find NFA',
    q: 'Can I export Find NFA results to Excel?',
    a: 'Yes. After searching in Find NFA, use the Excel button to download the filtered rows as a spreadsheet (CSV is also available).',
    keywords: ['find', 'export', 'excel', 'download', 'spreadsheet', 'csv', 'extract'] },
  { id: 'duplicates', category: 'Find NFA',
    q: 'Why were there duplicate rows in search and reports?',
    a: 'The search used to join reference tables in a way that could repeat a document when a lookup code matched more than one row. The query now returns exactly one row per document, so Find NFA, the Dashboard and the Reports no longer show duplicates.',
    keywords: ['duplicate', 'duplicates', 'repeated', 'twice', 'double', 'same', 'again', 'rows'] },

  // ---- Reports -------------------------------------------------------------
  { id: 'reports', category: 'Reports',
    q: 'What reports are available?',
    a: 'Under Reports you have the NFA Register (all NFAs matching your filters), the Status Summary (counts by status, group, document type and operating unit) and Approval Aging (NFAs under approval, oldest first). All of them share the same filter panel and can be exported to Excel.',
    keywords: ['report', 'reports', 'register', 'summary', 'aging', 'available', 'which'] },
  { id: 'summary-excel', category: 'Reports',
    q: 'What is in the Status Summary Excel export?',
    a: 'The first sheet is a consolidated summary table (counts by status, group, document type, operating unit and department, with a total). After that there is one detail sheet per status, with columns: Document No., Creation date, Final action date, Document type, OU, Department, Status, FY, Proposal text, Value, Ageing submission to approval, and a Timeline showing the holding days at each approval stage.',
    keywords: ['summary', 'excel', 'export', 'sheet', 'sheets', 'detail', 'timeline', 'holding', 'ageing', 'status'] },
  { id: 'timeline', category: 'Reports',
    q: 'What does the O-O-O-O timeline in the detail sheet mean?',
    a: 'Each "O" is one approval stage, in order, and the number inside it is how many days the document was held at that stage (receive date to action date, or to today if it is still pending there). It lets you see where a document spent its time on the way to approval.',
    keywords: ['timeline', 'holding', 'days', 'stage', 'stages', 'ageing', 'detail', 'circle'] },

  // ---- Dashboard -----------------------------------------------------------
  { id: 'dashboard', category: 'Dashboard',
    q: 'What does the Dashboard show and can I filter it?',
    a: 'The Dashboard is your landing page after login. It shows totals (Total, Under Approval, Approved, Returned, Rejected and total cost) plus breakdowns by status, group, operating unit, document type and month. It is driven by the same filters as Find NFA and updates as you change them, and you can export it to PDF or to Excel (one sheet for the dashboard view and a sheet per card).',
    keywords: ['dashboard', 'filter', 'landing', 'home', 'cards', 'totals', 'pdf', 'overview'] },

  // ---- Statuses ------------------------------------------------------------
  { id: 'statuses', category: 'Statuses',
    q: 'What do the NFA statuses mean?',
    a: 'Draft — saved but not submitted. Submitted / Under Approval — in the approval workflow. Returned — sent back to an earlier person for changes. Approved — fully approved by all levels. Rejected — turned down by an approver. The grids use symbols and colours for these so you can scan them quickly.',
    keywords: ['status', 'statuses', 'mean', 'meaning', 'draft', 'approved', 'rejected', 'returned', 'under', 'submitted'] },

  // ---- Navigation ----------------------------------------------------------
  { id: 'menu', category: 'Navigation',
    q: 'How is the menu organised?',
    a: 'The menu order is: Dashboard, General NFA (Capex, Opex), Commercial NFA and its types, Custom NFA, NFA Approval, Peer Review, Reports (Register, Summary, Aging), Find NFA, Master Maintenance, Employee Sync (Sync Data, Missing Data, Discrepancy Data, Sync Error) and Administration. Groups expand and collapse, and after login you land on the Dashboard.',
    keywords: ['menu', 'navigation', 'organised', 'organized', 'where', 'find', 'sidebar', 'landing', 'order'] },
];

const STOP = new Set(['the', 'a', 'an', 'is', 'are', 'do', 'does', 'how', 'what', 'where', 'when', 'to', 'i', 'my',
  'me', 'can', 'of', 'in', 'on', 'for', 'and', 'or', 'it', 'this', 'that', 'with', 'be', 'nfa', 'nafa', 'please']);

// Light stem so plurals / simple inflections match (reminders→reminder, approvers→approver, submitting→submit).
const stem = (w) => w.replace(/(ing|ed|es|s)$/,'').replace(/(.)\1$/, '$1') || w;
const tokenize = (s) => (s || '').toLowerCase().replace(/[^a-z0-9\s]/g, ' ').split(/\s+/)
  .filter((w) => w && !STOP.has(w)).map((w) => (w.length > 3 ? stem(w) : w));

/**
 * Score the message against every FAQ entry and return the best match when it is confident enough, together
 * with a few related questions. Returns null when nothing matches well (the caller then falls back to the API).
 */
/** "How do I …", or one of the questions of this list: a question about the application, also when it holds a word such as "returned" or "export". */
export function isHowTo(text) {
  const plain = (s) => (s || '').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();
  const t = plain(text);
  return NAFA_FAQ.some((e) => plain(e.q) === t)
    || (/^(how (do|does|can|to|should|is|are)|why|where (do|can)|can (i|the creator)|what happens)\b/.test(t) && !/\d{2,}/.test(t));
}

export function matchFaq(text) {
  const words = tokenize(text);
  if (words.length === 0) return null;
  const scored = NAFA_FAQ.map((e) => {
    const kw = new Set(e.keywords.map((k) => (k.length > 3 ? stem(k) : k)));
    const qw = new Set(tokenize(e.q));
    let score = 0;
    words.forEach((w) => { if (kw.has(w)) score += 2; else if (qw.has(w)) score += 1; });
    return { e, score };
  }).sort((a, b) => b.score - a.score);

  const best = scored[0];
  // Require at least one solid topical (keyword) hit; gibberish and off-topic text score 0.
  if (!best || best.score < 2) return null;
  const related = scored.slice(1, 4).filter((s) => s.score > 0).map((s) => s.e.q);
  return { entry: best.e, related };
}
