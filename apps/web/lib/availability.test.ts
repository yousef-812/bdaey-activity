import { describe, expect, it } from 'vitest';

import { unavailableVariantIds } from './availability';
import type { CartLine } from './cart';

function line(variantId: string, slug = 'shirt'): CartLine {
  return {
    variantId,
    productId: 'p',
    slug,
    name: 'قميص',
    variantLabel: '',
    unitPrice: 100,
    quantity: 1,
    imageUrl: null,
  };
}

describe('unavailableVariantIds', () => {
  it('names the line whose variant the shop has run out of', () => {
    const products = { shirt: { variants: [{ id: 'a', available: false }, { id: 'b', available: true }] } };

    expect(unavailableVariantIds([line('a'), line('b')], products)).toEqual(['a']);
  });

  it('leaves a line alone when the shop has not answered for it', () => {
    expect(unavailableVariantIds([line('a')], {})).toEqual([]);
    expect(unavailableVariantIds([line('a')], { shirt: null })).toEqual([]);
  });

  it('leaves a line alone when the product no longer has that variant', () => {
    const products = { shirt: { variants: [{ id: 'other', available: false }] } };

    expect(unavailableVariantIds([line('a')], products)).toEqual([]);
  });

  it('says nothing when everything is in stock', () => {
    const products = { shirt: { variants: [{ id: 'a', available: true }] } };

    expect(unavailableVariantIds([line('a')], products)).toEqual([]);
  });
});
