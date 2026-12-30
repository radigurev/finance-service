import { describe, it, expect } from 'vitest';
import { fixedRate, toBase } from './currency';

describe('currency (SDD-CTRY-001 §2.7)', () => {
  it('fixes the rate of EUR and BGN only', () => {
    expect(fixedRate('EUR')).toBe(1);
    expect(fixedRate('BGN')).toBe(0.511292);
    expect(fixedRate('USD')).toBeNull();
  });

  it('divides BGN by 1.95583 and multiplies the rest', () => {
    expect(toBase(30.11, 'BGN', 0.511292)).toBe(15.39);
    expect(toBase(333.33, 'USD', 0.923456)).toBe(307.82);
  });
});
