import { useMemo, useState } from 'react';
import { effectiveAccess } from '../../utils/access';

const SETTINGS = [[0, 'Inherit from rules and groups'], [1, 'Grant'], [2, 'Deny (overrides rules and groups)']];

/**
 * Permissions of one user: menu → submenu → buttons of NFA Approval, in the order of the side menu.
 * onChange(forms, value) sets the individual setting of one or more entries (0 inherit, 1 grant, 2 deny).
 */
export default function AuthorisationTable({ rows, onChange }) {
  const [opened, setOpened] = useState(() => new Set());   // every menu starts collapsed
  const menus = useMemo(() => {
    const m = new Map();
    rows.forEach((r) => { const k = r.mainMenu || 'Other'; if (!m.has(k)) m.set(k, []); m.get(k).push(r); });
    return [...m.entries()];
  }, [rows]);
  const labelOf = (form) => rows.find((r) => r.form === form)?.menu || form;
  const toggle = (k) => setOpened((s) => { const n = new Set(s); if (n.has(k)) n.delete(k); else n.add(k); return n; });

  const line = (r) => {
    const eff = effectiveAccess(r, rows);
    return (
      <tr key={r.form} className={r.button ? 'nfa-auth-button' : undefined}>
        <td data-label={r.button ? 'Button' : 'Submenu'}>
          <div className={r.button ? 'nfa-auth-l3' : 'nfa-auth-l2'}>
            <i className={`${r.button ? 'fa-regular fa-hand-pointer' : 'fa-solid fa-angle-right'} me-2 text-body-secondary`} aria-hidden="true" />{r.menu}
            {r.parent && <div className="small text-body-secondary">Follows {labelOf(r.parent)} while it is set to inherit</div>}
            {r.restrictedTo && <span className="badge text-bg-warning mt-1">Only {r.restrictedTo} members</span>}
          </div>
        </td>
        <td data-label="From groups" className="small">{r.fromGroups?.length ? r.fromGroups.join(', ') : <span className="text-body-secondary">-</span>}</td>
        <td data-label="Individual setting">
          <select className="form-select form-select-sm" value={r.individual} disabled={r.fixed} title={r.fixed ? 'Decided by a rule' : undefined}
            onChange={(e) => onChange([r.form], Number(e.target.value))} aria-label={`Individual setting for ${r.menu}`}>
            {SETTINGS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
          </select>
        </td>
        <td data-label="Result">
          {eff.on ? <span className="nfa-status nfa-status-success"><i className="fa-solid fa-check" />Access</span>
            : <span className="nfa-status nfa-status-danger"><i className="fa-solid fa-xmark" />No access</span>}
          <div className="small text-body-secondary mt-1">{eff.why}</div>
        </td>
      </tr>
    );
  };

  return (
    <div className="table-responsive">
      <table className="table nfa-table align-middle mb-0">
        <thead><tr><th>Menu / submenu / button
          <button type="button" className="btn btn-link btn-sm p-0 ms-2" onClick={() => setOpened(opened.size ? new Set() : new Set(menus.map(([m]) => m)))}>{opened.size ? 'Collapse all' : 'Expand all'}</button></th><th>From groups</th><th style={{ minWidth: 200 }}>Individual setting</th><th>Result</th></tr></thead>
        {menus.map(([menu, list]) => {
          const open = opened.has(menu);
          const free = list.filter((r) => !r.fixed);
          const buttons = list.filter((r) => r.button);
          const count = list.filter((r) => effectiveAccess(r, rows).on).length;
          return (
            <tbody key={menu}>
              <tr className="table-light">
                <td colSpan={2}>
                  <button type="button" className="btn btn-link p-0 fw-semibold text-decoration-none text-reset" aria-expanded={open} onClick={() => toggle(menu)}>
                    <i className={`fa-solid fa-chevron-${open ? 'down' : 'right'} me-2 small`} aria-hidden="true" />{menu}
                  </button>
                  <span className="badge text-bg-light border ms-2">{count} of {list.length}</span>
                </td>
                <td>
                  {list.length > 1 && (
                    <select className="form-select form-select-sm" value="" disabled={!free.length} aria-label={`Set all entries of ${menu}`}
                      onChange={(e) => onChange(free.map((r) => r.form), Number(e.target.value))}>
                      <option value="" disabled>Set the whole menu…</option>
                      {SETTINGS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
                    </select>
                  )}
                </td>
                <td />
              </tr>
              {open && list.filter((r) => !r.button).map(line)}
              {open && buttons.length > 0 && <tr><td colSpan={4} className="small fw-semibold text-body-secondary"><div className="nfa-auth-l2">Buttons on the NFA Approval cards</div></td></tr>}
              {open && buttons.map(line)}
            </tbody>
          );
        })}
      </table>
      <p className="small text-body-secondary mt-2 mb-0"><i className="fa-solid fa-circle-info me-1" />
        Order applied: the user must be Active → Admin and Super User have everything → rules for MDM, and automatic access of approvers and SMEs → an individual <strong>Deny</strong> → an individual Grant, a rule or a group. A button works only while the user can open NFA Approval.</p>
    </div>
  );
}
