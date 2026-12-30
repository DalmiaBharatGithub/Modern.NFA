import { describe, expect, it } from 'vitest';
import { effectiveAccess, keepIndividual } from '../utils/access';
import { MASTER_TABLES, MASTER_TABLE_LIST } from '../config/masterTables';
import { ROUTING_COLUMNS } from '../utils/excel';
import * as adm from '../mocks/mockAdmin';
import { compareValues } from '../components/common/DataTable';

describe('release 25 December', () => {
  it('Department replaces Functions and PR Group', () => {
    expect(MASTER_TABLES['pr-group']).toBeUndefined();
    expect(MASTER_TABLES.functions.title).toBe('Department');
    expect(MASTER_TABLES.functions.columns.map((c) => c.name)).toEqual(['NF_GROUP', 'NF_DESC', 'NF_FUNCTION_HRNM', 'NF_ACTIVE']);
    expect(MASTER_TABLES.functions.columns[0].source).toBe('function-group');
    expect(MASTER_TABLES['function-group'].table).toBe('COMMON_FUNCTION_GROUP');
    expect(MASTER_TABLE_LIST.map((t) => t.key)).toContain('hr4u-recipients');
    expect(ROUTING_COLUMNS.find((c) => c.key === 'prGroup').header).toBe('Department *');
  });
  it('keeps settings that are not saved when a rule was changed', () => {
    const rows = keepIndividual([{ form: 'logs', individual: 0, effective: true }, { form: 'new', individual: 2 }], [{ form: 'logs', individual: 2 }]);
    expect(rows[0].individual).toBe(2); expect(rows[1].individual).toBe(2);
    expect(effectiveAccess(rows[0], rows).on).toBe(false);
  });
  it('Approver has Rule 2 from the user type and can lose it as a single user', () => {
    const u = { userId: 5, userType: 2, smeInitiator: 2, smeFlag: 2 };
    expect(adm.userRules(u).find((r) => r.id === 2)).toMatchObject({ applied: true, source: 'User type Approver' });
    adm.setUserRule(u, 2, false);
    expect(adm.userRules(u).find((r) => r.id === 2).applied).toBe(false);
    adm.setUserRule(u, 2, true);
    expect(adm.userRules(u).find((r) => r.id === 2).source).toBe('User type Approver');
  });
});

describe('release 25 December, afternoon', () => {
  it('codes are sorted as numbers, empty values last', () => {
    expect(['10', 9, null, '2', 100].sort(compareValues)).toEqual(['2', 9, '10', 100, null]);
    expect(['b', 'a', ''].sort(compareValues)).toEqual(['a', 'b', '']);
  });
  it('Sync Data follows User Maintenance', () => {
    expect(adm.forms.find((x) => x.form === 'syncUser').parent).toBe('mentuser');
  });
  it('Rules 12 and 13 open masters and administration; Rule 12 not Rules and Scheduler', () => {
    const [unit, all] = ['RULE_12', 'RULE_13'].map((c) => adm.rules.find((x) => x.code === c));
    const forms = (r) => r.items.map((i) => i.target);
    expect(forms(unit)).toEqual(expect.arrayContaining(['masters', 'mentuser', 'discrepancyReport', 'missingEmployees', 'syncErrors']));
    expect(forms(unit)).not.toContain('scheduler');
    expect(forms(all)).toEqual(expect.arrayContaining(['rules', 'scheduler']));
  });
  it('Users by rule names the origin and the options', () => {
    const { rules, rows } = adm.allocations();
    expect(rows.some((r) => r.byAdmin)).toBe(true);
    expect(rows.some((r) => !r.byAdmin)).toBe(true);
    expect(rows.every((r) => rules.some((x) => x.id === r.ruleId && x.options))).toBe(true);
  });
});
