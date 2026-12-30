import { describe, it, expect } from 'vitest';
import { readFileSync } from 'fs';
import { effectiveAccess } from '../utils/access';
import { isCovered, summarise } from '../components/admin/PermissionTree';
import { eventReader } from '../services/notificationStream';
import { menuConfig } from '../config/menuConfig';
import { MASTER_TABLES } from '../config/masterTables';
import { catalog, forms, rules } from '../mocks/mockAdmin';

const row = { individual: 0, fromGroups: [], fromRules: null, fixed: false, effective: false, reason: 'No access' };

describe('authorisation of submenus and buttons', () => {
  const parent = { ...row, form: 'mentuser', menu: 'User Maintenance', individual: 1 };
  it('a submenu follows its parent until it has its own setting', () => {
    expect(effectiveAccess({ ...row, form: 'scheduler', parent: 'mentuser' }, [parent])).toEqual({ on: true, why: 'Same as User Maintenance' });
    expect(effectiveAccess({ ...row, form: 'scheduler', parent: 'mentuser', individual: 2 }, [parent]).on).toBe(false);
  });
  it('a button is allowed with NFA Approval; SME Review is not', () => {
    const b = { ...row, button: true, reason: 'Individually denied' };
    expect(effectiveAccess({ ...b, form: 'nfaApproval-approve' }).on).toBe(true);
    expect(effectiveAccess({ ...b, form: 'nfaApproval-sme' }).on).toBe(false);
    expect(effectiveAccess({ ...row, button: true, form: 'nfaApproval-return', reason: 'Not part of Rule 2' })).toEqual({ on: false, why: 'Not part of Rule 2' });
  });
  it('buttons need the NFA Approval page', () => {
    const b = { ...row, button: true, form: 'nfaApproval-approve', effective: true, reason: 'NFA Approval (Rule 2)' };
    const page = { ...row, form: 'nfaApproval' };
    expect(effectiveAccess(b, [page, b]).on).toBe(false);
    expect(effectiveAccess(b, [{ ...page, individual: 1 }, b]).on).toBe(true);
  });
});

describe('rules', () => {
  const { menus } = catalog();
  it('an entry covers its submenus', () => {
    expect(isCovered(['masters'], { target: 'master-lines', parent: 'masters' })).toBe(true);
    expect(isCovered(['master-region'], { target: 'master-lines', parent: 'masters' })).toBe(false);
  });
  it('short text of a rule', () => {
    expect(summarise(menus, rules[1].items)).toEqual(['NFA Approval (page)', 'All buttons except SME Review']);
    expect(summarise(menus, [{ target: 'masters' }, { target: 'mfgCapex' }, { target: 'nfaApproval-files' }])).toEqual(['CAPEX NFA', 'Button: Files', 'Master Maintenance (all)']);
  });
});

describe('menus', () => {
  const ids = menuConfig.flatMap((m) => m.children || [m]).map((m) => m.formId).filter(Boolean);
  it('every page of the side menu has its own permission', () => {
    expect(new Set(ids).size).toBe(ids.length);
    ids.forEach((id) => expect(forms.some((f) => f.form === id), id).toBe(true));
  });
  it('MenuCatalog of the API has the same submenus', () => {
    let cs;
    try { cs = readFileSync(new URL('../../../Backend/Models/MenuCatalog.cs', import.meta.url), 'utf-8') + readFileSync(new URL('../../../Backend/Models/NfaConstants.cs', import.meta.url), 'utf-8'); } catch { return; } // front end checked out alone
    ids.forEach((id) => expect(cs.includes(`"${id.replace(/^master-/, '')}"`), id).toBe(true));
    forms.filter((f) => f.button).forEach((f) => expect(cs.includes(`"${f.form}"`), f.form).toBe(true));
    expect(Object.keys(MASTER_TABLES).length).toBeGreaterThan(0);
  });
});

describe('real-time events', () => {
  it('reads events that arrive in pieces and ignores keep-alive lines', () => {
    const read = eventReader();
    expect(read('event: ready\ndata: 1\n')).toEqual([]);
    expect(read('\n: alive\n\nevent: cha')).toEqual(['ready']);
    expect(read('nged\r\ndata: 1\r\n\r\n')).toEqual(['changed']);
  });
});
