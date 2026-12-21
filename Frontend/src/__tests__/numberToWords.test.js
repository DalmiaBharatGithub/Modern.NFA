import { describe, it, expect } from 'vitest';
import { numberToWordsIndian, lakhAmountToWords } from '../utils/numberToWords';

describe('numberToWordsIndian (legacy F1311461518131 algorithm)', () => {
  it('handles small numbers', () => {
    expect(numberToWordsIndian(0)).toBe('Zero');
    expect(numberToWordsIndian(19)).toBe('Nineteen');
    expect(numberToWordsIndian(45)).toBe('Forty Five');
  });
  it('uses Indian grouping', () => {
    expect(numberToWordsIndian(100000)).toBe('One Lacs');
    expect(numberToWordsIndian(12345678)).toBe('One Crores Twenty Three Lacs Forty Five Thousand Six Hundred Seventy Eight');
  });
  it('converts amounts entered in Lacs', () => {
    expect(lakhAmountToWords('12.5')).toBe('Twelve Lacs Fifty Thousand Only');
    expect(lakhAmountToWords('')).toBe('');
    expect(lakhAmountToWords('abc')).toBe('');
  });
});
