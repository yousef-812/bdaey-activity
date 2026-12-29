import { describe, expect, it } from 'vitest';

import { formatPrice } from './money';

describe('formatPrice', () => {
  it('shows a whole amount without decimals', () => {
    expect(formatPrice(450)).toBe('450 ج.م');
  });

  it('keeps the piastres when the amount has them', () => {
    expect(formatPrice(99.5)).toBe('99.50 ج.م');
    expect(formatPrice(1234.05)).toBe('1,234.05 ج.م');
  });

  it('groups thousands', () => {
    expect(formatPrice(1200)).toBe('1,200 ج.م');
  });

  it('rounds a fraction of a piastre away instead of showing three decimals', () => {
    expect(formatPrice(10.005)).toBe('10.01 ج.م');
  });

  it('never prints NaN at a buyer', () => {
    expect(formatPrice(Number.NaN)).toBe('0 ج.م');
  });
});
