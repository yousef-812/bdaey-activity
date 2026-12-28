import { describe, expect, it } from 'vitest';
import { monthInWords, monthInputValue, termsTiming } from './month';

describe('month in words', () => {
  it('says a month the way a person would', () => {
    expect(monthInWords('2026-11-01')).toBe('November 2026');
    expect(monthInWords('2026-01')).toBe('January 2026');
    expect(monthInWords('2027-12-01T00:00:00Z')).toBe('December 2027');
  });

  it('gives a month input the value it expects', () => {
    expect(monthInputValue('2026-11-01')).toBe('2026-11');
    expect(monthInputValue('nonsense')).toBe('');
  });

  it('says when the terms start, in words rather than a date', () => {
    const now = new Date('2026-11-15T00:00:00Z');
    expect(termsTiming('2026-11-01', now)).toBe('in force now');
    expect(termsTiming('2027-01-01', now)).toBe('starts January 2027');
    expect(termsTiming('2026-09-01', now)).toBe('in force since September 2026');
  });
});
