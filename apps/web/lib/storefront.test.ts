import { describe, expect, it } from 'vitest';

import { variantFor, type StoreOption, type StoreVariant } from './storefront';

function variant(id: string, values: string[], available = true): StoreVariant {
  return { id, sku: id, price: 100, compareAtPrice: null, available, values };
}

const options: StoreOption[] = [
  { name: 'اللون', values: ['أحمر', 'أزرق'] },
  { name: 'المقاس', values: ['M', 'L'] },
];

describe('variantFor', () => {
  it('picks the variant whose values are the ones chosen', () => {
    const variants = [variant('a', ['أحمر', 'M']), variant('b', ['أزرق', 'L'])];

    expect(variantFor(variants, options, ['أزرق', 'L'])?.id).toBe('b');
  });

  it('does not care which order the values arrive in', () => {
    const variants = [variant('a', ['أحمر', 'M'])];

    expect(variantFor(variants, options, ['M', 'أحمر'])?.id).toBe('a');
  });

  it('finds nothing when the shop has no such combination', () => {
    const variants = [variant('a', ['أحمر', 'M'])];

    expect(variantFor(variants, options, ['أحمر', 'L'])).toBeUndefined();
  });

  it('gives the single variant when the product has no options', () => {
    const variants = [variant('only', [])];

    expect(variantFor(variants, [], [])?.id).toBe('only');
  });
});
