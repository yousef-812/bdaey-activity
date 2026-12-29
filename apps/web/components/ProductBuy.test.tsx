import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import { ProductBuy } from './ProductBuy';
import { CART_STORAGE_KEY } from '@/lib/cart';
import type { StoreProductDetail } from '@/lib/storefront';

const product: StoreProductDetail = {
  id: 'product-1',
  slug: 'shirt',
  nameAr: 'قميص قطن',
  nameEn: 'Cotton shirt',
  descriptionAr: 'قميص من القطن.',
  descriptionEn: null,
  images: ['/images/one.jpg'],
  options: [
    { name: 'اللون', values: ['أحمر', 'أزرق'] },
    { name: 'المقاس', values: ['M', 'L'] },
  ],
  variants: [
    { id: 'v-red-m', sku: 'SH-R-M', price: 250, compareAtPrice: null, available: true, values: ['أحمر', 'M'] },
    { id: 'v-blue-l', sku: 'SH-B-L', price: 275, compareAtPrice: null, available: true, values: ['أزرق', 'L'] },
  ],
};

describe('ProductBuy', () => {
  it('shows the price of the variant the first option values mean', () => {
    render(<ProductBuy product={product} />);

    expect(screen.getByText(/250/)).toBeTruthy();
  });

  it('shows the price of the variant a buyer picks', () => {
    render(<ProductBuy product={product} />);

    fireEvent.click(screen.getByRole('button', { name: 'أزرق' }));
    fireEvent.click(screen.getByRole('button', { name: 'L' }));

    expect(screen.getByText(/275/)).toBeTruthy();
  });

  it('refuses a combination the shop does not sell', () => {
    render(<ProductBuy product={product} />);

    fireEvent.click(screen.getByRole('button', { name: 'أزرق' }));

    const add = screen.getByRole('button', { name: 'غير متوفر' });
    expect((add as HTMLButtonElement).disabled).toBe(true);
  });

  it('puts the chosen variant in the cart when the buyer adds it', () => {
    window.localStorage.clear();
    render(<ProductBuy product={product} />);

    fireEvent.click(screen.getByRole('button', { name: 'أزرق' }));
    fireEvent.click(screen.getByRole('button', { name: 'L' }));
    fireEvent.click(screen.getByRole('button', { name: 'أضف إلى السلة' }));

    const stored = JSON.parse(window.localStorage.getItem(CART_STORAGE_KEY) ?? '[]');
    expect(stored).toHaveLength(1);
    expect(stored[0].variantId).toBe('v-blue-l');
    expect(stored[0].quantity).toBe(1);
  });

  it('adds the quantity the buyer asked for', () => {
    window.localStorage.clear();
    render(<ProductBuy product={product} />);

    fireEvent.click(screen.getByRole('button', { name: 'أكثر' }));
    fireEvent.click(screen.getByRole('button', { name: 'أضف إلى السلة' }));

    const stored = JSON.parse(window.localStorage.getItem(CART_STORAGE_KEY) ?? '[]');
    expect(stored[0].quantity).toBe(2);
  });
});
