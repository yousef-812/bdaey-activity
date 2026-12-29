import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { CartView } from './CartView';
import { CART_STORAGE_KEY, type CartLine } from '@/lib/cart';

const shirt: CartLine = {
  variantId: 'v-shirt',
  productId: 'p-shirt',
  slug: 'cotton-shirt',
  name: 'قميص قطني',
  variantLabel: 'أحمر / L',
  unitPrice: 450,
  quantity: 1,
  imageUrl: null,
};

const bag: CartLine = {
  variantId: 'v-bag',
  productId: 'p-bag',
  slug: 'leather-bag',
  name: 'شنطة جلد',
  variantLabel: '',
  unitPrice: 1200.5,
  quantity: 2,
  imageUrl: null,
};

function seed(lines: CartLine[]) {
  window.localStorage.setItem(CART_STORAGE_KEY, JSON.stringify(lines));
}

function stored(): CartLine[] {
  return JSON.parse(window.localStorage.getItem(CART_STORAGE_KEY) ?? '[]');
}

/** The storefront's answer for a product: which variants it still has. */
function productWith(variants: { id: string; available: boolean }[]) {
  return { id: 'p', slug: 's', nameAr: 'x', variants };
}

describe('CartView', () => {
  beforeEach(() => {
    window.localStorage.clear();
    // By default everything is still available; the stock tests below override this.
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({
        ok: true,
        status: 200,
        json: async () => productWith([{ id: 'v-shirt', available: true }, { id: 'v-bag', available: true }]),
      })),
    );
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('says the cart is empty and offers the shop', async () => {
    render(<CartView />);

    await waitFor(() => expect(screen.getByText(/سلتك فارغة/)).toBeTruthy());
    expect(screen.getByRole('link', { name: 'تصفح المتجر' })).toBeTruthy();
  });

  it('shows the lines the browser kept, with their prices', async () => {
    seed([shirt, bag]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('قميص قطني')).toBeTruthy());
    expect(screen.getByText('شنطة جلد')).toBeTruthy();
    expect(screen.getByText('450 ج.م')).toBeTruthy();
    expect(screen.getByText('1,200.50 ج.م')).toBeTruthy();
  });

  it('adds up the subtotal from the lines', async () => {
    seed([shirt, bag]);
    render(<CartView />);

    // 450 + (1200.50 x 2)
    await waitFor(() => expect(screen.getByText('2,851 ج.م')).toBeTruthy());
    expect(screen.getByText('3 قطعة في السلة')).toBeTruthy();
  });

  it('raises a quantity and stores it', async () => {
    seed([shirt]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('قميص قطني')).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: 'أكثر من قميص قطني' }));

    await waitFor(() => expect(stored()[0].quantity).toBe(2));
    expect(screen.getByText('900 ج.م')).toBeTruthy();
  });

  it('drops a line when its quantity reaches zero', async () => {
    seed([shirt, bag]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('قميص قطني')).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: 'أقل من قميص قطني' }));

    await waitFor(() => expect(stored()).toHaveLength(1));
    expect(stored()[0].variantId).toBe('v-bag');
  });

  it('removes a line when the buyer deletes it', async () => {
    seed([shirt, bag]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('شنطة جلد')).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: 'احذف شنطة جلد' }));

    await waitFor(() => expect(stored()).toHaveLength(1));
    expect(screen.queryByText('شنطة جلد')).toBeNull();
  });

  it('goes back to the empty state when the last line goes', async () => {
    seed([shirt]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('قميص قطني')).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: 'احذف قميص قطني' }));

    await waitFor(() => expect(screen.getByText(/سلتك فارغة/)).toBeTruthy());
  });

  it('marks the line the shop has run out of', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => ({
        ok: true,
        status: 200,
        json: async () => ({ variants: [{ id: 'v-shirt', available: false }] }),
      })),
    );

    seed([shirt]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('لم يعد متاحًا')).toBeTruthy());
  });

  it('leaves the cart usable when the shop cannot answer', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => ({ ok: false, status: 500, json: async () => null })));

    seed([shirt]);
    render(<CartView />);

    await waitFor(() => expect(screen.getByText('قميص قطني')).toBeTruthy());
    expect(screen.queryByText('لم يعد متاحًا')).toBeNull();
  });
});
