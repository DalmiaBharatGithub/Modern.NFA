import { describe, it, expect } from 'vitest';
import { cleanText, htmlToText, BLOCKED_CHARS } from '../utils/plainText';
import { effectiveAccess } from '../utils/access';
import { menuConfig } from '../config/menuConfig';
import { readFileSync } from 'fs';

describe('plain text input', () => {
  it('removes apostrophes, quotes, HTML and other special characters', () => {
    expect(cleanText("Kiln's \"new\" burner; <b>urgent</b>")).toBe('Kilns new burner urgent');
    expect(cleanText('Rs. 12,50,000/- (approx.) @ 8% ?')).toBe('Rs. 12,50,000/- (approx.) @ 8% ?');
    expect(cleanText('हिन्दी ₹ 10')).toBe('हिन्दी ₹ 10');
    [...BLOCKED_CHARS].forEach((c) => expect(cleanText(`a${c}b`)).toBe('ab'));
  });
  it('shows old rich text as readable text', () => {
    expect(htmlToText('<p>Need</p><ul><li>pump</li><li>motor</li></ul><table><tr><td>A</td><td>B</td></tr></table><script>alert(1)</script>')).toBe('Need\n• pump\n• motor\nA / B');
    expect(htmlToText('a &lt; b &amp;&nbsp;c')).toBe('a < b & c');
    expect(htmlToText(null)).toBe('');
  });
  it('blocks the same characters as the API', () => {
    let src;
    try { src = readFileSync(new URL('../../../Backend/Services/PlainText.cs', import.meta.url), 'utf-8'); } catch { return; } // front end checked out alone
    const cs = src.match(/Blocked = ("(?:[^"\\]|\\.)*")/)[1];
    expect([...JSON.parse(cs)].sort()).toEqual([...BLOCKED_CHARS].sort());
  });
});

describe('authorisation preview', () => {
  const row = { individual: 0, fromGroups: [], fromRules: null, fixed: false, effective: false, reason: 'No access' };
  it('a fixed result ignores the individual setting', () => expect(effectiveAccess({ ...row, fixed: true, effective: true, reason: 'Approver (Rule 2)', individual: 2 }).on).toBe(true));
  it('an individual denial is stronger than a rule and a group', () => expect(effectiveAccess({ ...row, individual: 2, fromRules: 'R', fromGroups: ['G'] }).on).toBe(false));
  it('a rule grants access', () => expect(effectiveAccess({ ...row, fromRules: 'R' })).toEqual({ on: true, why: 'From rule: R' }));
});

describe('menu', () => {
  const all = menuConfig.flatMap((m) => m.children || [m]);
  it('Custom Capex is now Custom NFA with its own permission', () => {
    expect(all.some((m) => ['Custom Capex', 'Custom Document'].includes(m.label))).toBe(false);
    expect(all.find((m) => m.label === 'Custom NFA').formId).toBe('customDocument');
  });
  it('Rules is a submenu of Administration', () => expect(menuConfig.find((m) => m.label === 'Administration').children.some((c) => c.label === 'Rules')).toBe(true));
});
