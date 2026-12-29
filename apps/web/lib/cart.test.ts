import { describe, expect, it } from 'vitest';

import {
  addLine,
  cartCount,
  cartSubtotal,
  CART_STORAGE_KEY,
  MAX_LINE_QUANTITY,
  readCart,
  removeLine,
  setQuantity,
  writeCart,
  type CartLine,
  type CartStorage,
} from './cart';

function line(overrides: Partial<CartLine> = {}): CartLine {
  return {
    variantId: 'variant-1',
    productId: 'product-1',
    slug: 'shirt',
    name: 'قميص',
    variantLabel: 'أحمر / L',
    unitPrice: 250,
    quantity: 1,
    imageUrl: null,
    ...overrides,
  };
}

function memoryStorage(): CartStorage & { items: Map<string, string> } {
  const items = new Map<string, string>();
  return {
    items,
    getItem: (key) => items.get(key) ?? null,
    setItem: (key, value) => {
      items.set(key, value);
    },
  };
}

describe('cart', () => {
  it('adds a line, then raises the quantity of the same variant instead of adding a second', () => {
    const once = addLine([], line());
    const twice = addLine(once, line({ quantity: 2 }));

    expect(twice).toHaveLength(1);
    expect(twice[0].quantity).toBe(3);
  });

  it('keeps two variants of the same product apart', () => {
    const cart = addLine(addLine([], line()), line({ variantId: 'variant-2', variantLabel: 'أزرق / M' }));

    expect(cart).toHaveLength(2);
    expect(cartCount(cart)).toBe(2);
  });

  it('never lets a line hold more than the limit, however often it is added', () => {
    let cart: CartLine[] = [];
    for (let i = 0; i < 40; i += 1) {
      cart = addLine(cart, line({ quantity: 5 }));
    }

    expect(cart[0].quantity).toBe(MAX_LINE_QUANTITY);
  });

  it('removes a line when its quantity is set to zero', () => {
    const cart = setQuantity([line()], 'variant-1', 0);

    expect(cart).toHaveLength(0);
  });

  it('removes the line that was asked for and leaves the rest', () => {
    const cart = removeLine([line(), line({ variantId: 'variant-2' })], 'variant-1');

    expect(cart.map((entry) => entry.variantId)).toEqual(['variant-2']);
  });

  it('adds up what the lines cost at the prices the pages showed', () => {
    const cart = [line({ quantity: 2 }), line({ variantId: 'variant-2', unitPrice: 99.5 })];

    expect(cartSubtotal(cart)).toBeCloseTo(599.5);
    expect(cartCount(cart)).toBe(3);
  });

  it('stores and reads the cart back', () => {
    const storage = memoryStorage();
    writeCart(storage, [line({ quantity: 2 })]);

    expect(storage.items.has(CART_STORAGE_KEY)).toBe(true);
    expect(readCart(storage)).toHaveLength(1);
    expect(readCart(storage)[0].quantity).toBe(2);
  });

  it('treats an unreadable cart as empty rather than throwing at a buyer', () => {
    const storage = memoryStorage();
    storage.setItem(CART_STORAGE_KEY, 'not json');

    expect(readCart(storage)).toEqual([]);
    expect(readCart(null)).toEqual([]);
  });

  it('drops a stored line that is not a line', () => {
    const storage = memoryStorage();
    storage.setItem(CART_STORAGE_KEY, JSON.stringify([{ variantId: 'x' }, line()]));

    const cart = readCart(storage);
    expect(cart).toHaveLength(1);
    expect(cart[0].variantId).toBe('variant-1');
  });
});
