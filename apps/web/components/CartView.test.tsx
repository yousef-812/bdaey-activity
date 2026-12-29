import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it } from 'vitest';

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

describe('CartView', () => {
  beforeEach(() => {
    window.localStorage.clear();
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
});
