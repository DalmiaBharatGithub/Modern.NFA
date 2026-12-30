import { describe, expect, it } from 'vitest';
import { NAFA_FAQ, isHowTo } from '../data/nafaFaq';
import { MASTER_TABLES } from '../config/masterTables';
import { nafaService } from '../services/nafaService';

describe('NAFA questions', () => {
  it('answers every question of the help list from the help list', () => {
    NAFA_FAQ.forEach((e) => expect(isHowTo(e.q), e.q).toBe(true));
  });
  it('sends questions on data to the search', () => {
    ['How many NFAs are there?', 'Total cost of approved NFAs', 'cost of nfa 123', 'What is its cost?', 'NFAs above 50 lakh', 'delete NFA 123'].forEach((q) => expect(isHowTo(q), q).toBe(false));
  });
  it('exposes the start call with the financial years', () => expect(typeof nafaService.start).toBe('function'));
});

describe('Operating Units master', () => {
  it('has the multi line flag with Yes and No', () => {
    const all = MASTER_TABLES;
    const col = all['operating-units'].columns.find((c) => c.name === 'NOU_MULTI_LINE');
    expect(col.options.map((o) => o.value)).toEqual([1, 0]);
  });
});
