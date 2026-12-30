/**
 * Preview of the result on the authorisation screens (the server decides on save): fixed by a rule or the user's role →
 * individual setting (a submenu without one uses the setting of its parent) → custom rule → groups → what the server found.
 */
export function effectiveAccess(r, rows = []) {
  const result = decide(r, rows);
  if (!r.button || !result.on) return result;
  const page = rows.find((x) => x.form === 'nfaApproval');
  return page && !decide(page, rows).on ? { on: false, why: 'Needs access to the NFA Approval page' } : result;
}

function decide(r, rows) {
  if (r.fixed) return { on: !!r.effective, why: r.reason };
  if (Number(r.individual) === 2) return { on: false, why: 'Individually denied' };
  if (Number(r.individual) === 1) return { on: true, why: 'Individually granted' };
  const parent = r.parent ? rows.find((x) => x.form === r.parent) : null;
  if (parent && Number(parent.individual) > 0) return { on: Number(parent.individual) === 1, why: `Same as ${parent.menu}` };
  if (r.fromRules) return { on: true, why: `From rule: ${r.fromRules}` };
  if (r.fromGroups?.length) return { on: true, why: `From group: ${r.fromGroups.join(', ')}` };
  const reason = String(r.reason || '');
  // The reason of the server still counts unless it described the individual setting that was just removed.
  if (reason && !reason.startsWith('Individually')) return { on: !!r.effective, why: reason };
  if (parent) return { on: decide(parent, rows).on, why: `Same as ${parent.menu}` };
  if (r.button && r.form !== 'nfaApproval-sme') return { on: true, why: 'With NFA Approval, unless Rule 2 leaves it out (checked on save)' };
  return { on: false, why: 'No access' };
}

/** New rows of the server with the individual settings of the screen (they may not be saved yet). */
export function keepIndividual(fresh, shown) {
  const own = new Map(shown.map((r) => [r.form, r.individual]));
  return fresh.map((r) => (own.has(r.form) ? { ...r, individual: own.get(r.form) } : r));
}
