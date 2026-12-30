import { useEffect, useRef } from 'react';

const SME = 'nfaApproval-sme';
const lower = (s) => String(s).toLowerCase();
const same = (a, b) => lower(a) === lower(b);

/** Entry selected by itself or through its parent (All master tables → one table). */
export const isCovered = (targets, s) => targets.some((t) => same(t, s.target) || (s.parent && same(t, s.parent)));

/** Short text of what a rule contains: one badge per menu when it is complete, otherwise one per entry. */
export function summarise(menus, items) {
  const targets = items.map((i) => i.target);
  return menus.flatMap((m) => {
    const on = m.submenus.filter((s) => isCovered(targets, s));
    if (!on.length) return [];
    if (on.length === m.submenus.length) return [m.submenus.length > 1 ? `${m.label} (all)` : m.label];
    const buttons = m.submenus.filter((s) => s.button && s.target !== SME);
    const allButtons = buttons.length > 0 && buttons.every((b) => on.includes(b));
    return on.filter((s) => !(allButtons && s.button && s.target !== SME) && !(s.parent && targets.some((t) => same(t, s.parent)))).map((s) => (s.button ? `Button: ${s.label}` : s.label))
      .concat(allButtons ? ['All buttons except SME Review'] : []);
  });
}

function Tick({ checked, some = false, disabled, onChange, label, hint, className = '' }) {
  const ref = useRef(null);
  useEffect(() => { if (ref.current) ref.current.indeterminate = some && !checked; }, [some, checked]);
  return (
    <label className={`form-check ${className}`} title={hint || undefined}>
      <input ref={ref} type="checkbox" className="form-check-input" checked={checked} disabled={disabled} onChange={onChange} />
      <span className="form-check-label">{label}</span>
    </label>
  );
}

/**
 * All menus with their submenus, and the buttons under NFA Approval.
 * value = selected targets. blocked(submenu) returns the reason why an entry cannot be changed in this rule, or ''.
 */
export default function PermissionTree({ menus, value, onChange, blocked = () => '' }) {
  const own = (s) => value.some((t) => same(t, s.target));
  const set = (list, on) => {
    const rest = value.filter((t) => !list.some((s) => same(t, s.target)));
    let next = on ? [...rest, ...list.map((s) => s.target)] : rest;
    // An entry that includes others replaces them.
    if (on) menus.forEach((m) => m.submenus.forEach((s) => { if (s.parent && next.some((t) => same(t, s.parent))) next = next.filter((t) => !same(t, s.target)); }));
    onChange(next);
  };
  const parentOn = (s) => !!s.parent && value.some((t) => same(t, s.parent));

  const row = (s, cls) => {
    const why = blocked(s);
    const viaParent = parentOn(s);
    return <Tick key={s.target} className={cls} label={s.label} checked={isCovered(value, s)} disabled={!!why || viaParent}
      hint={why || (viaParent ? 'Included in the entry above' : '')} onChange={() => set([s], !own(s))} />;
  };

  return (
    <div className="nfa-perm-tree">
      {menus.map((m) => {
        const free = m.submenus.filter((s) => !blocked(s));
        const all = m.submenus.every((s) => isCovered(value, s) || (blocked(s) && free.length > 0)) && m.submenus.some((s) => isCovered(value, s));
        const some = m.submenus.some((s) => isCovered(value, s));
        const buttons = m.submenus.filter((s) => s.button);
        const reason = free.length ? '' : blocked(m.submenus[0]);
        return (
          <div className={`nfa-perm-menu ${free.length || some ? '' : 'is-off'}`} key={m.target}>
            <Tick className="fw-semibold" label={m.label} checked={all} some={some} disabled={!free.length} hint={reason} onChange={() => set(free, !all)} />
            {m.submenus.length > 1 && <div className="nfa-perm-sub">{m.submenus.filter((s) => !s.button).map((s) => row(s, ''))}</div>}
            {buttons.length > 0 && <><div className="nfa-perm-sub small text-body-secondary mt-1">Buttons on the cards</div><div className="nfa-auth-l3">{buttons.map((s) => row(s, ''))}</div></>}
          </div>
        );
      })}
    </div>
  );
}
