import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { CheckoutForm } from './CheckoutForm';
import { CART_STORAGE_KEY, type CartLine } from '@/lib/cart';
import type { StoreProfile } from '@/lib/storefront';

const profile: StoreProfile = { name: 'أكمي', pickupEnabled: true };
const zones = [
  { governorate: 'القاهرة', fee: 30 },
  { governorate: 'الجيزة', fee: 40 },
];

const line: CartLine = {
  variantId: 'v-shirt',
  productId: 'p-shirt',
  slug: 'cotton-shirt',
  name: 'قميص قطني',
  variantLabel: '',
  unitPrice: 450,
  quantity: 2,
  imageUrl: null,
};

const quote = {
  lines: [{ variantId: 'v-shirt', name: 'قميص قطني', unitPrice: 450, quantity: 2, lineTotal: 900, available: true }],
  subtotal: 900,
  shippingFee: 30,
  discount: 0,
  total: 930,
  available: true,
};

const placed = { number: 'ACM-1001', status: 'pending', total: 930, paymentMethod: 'cod', trackingToken: 'tok-1' };

function seed() {
  window.localStorage.setItem(CART_STORAGE_KEY, JSON.stringify([line]));
}

function fill() {
  fireEvent.change(screen.getByLabelText('الاسم'), { target: { value: 'يوسف' } });
  fireEvent.change(screen.getByLabelText('الهاتف'), { target: { value: '01000000000' } });
  fireEvent.change(screen.getByLabelText('العنوان'), { target: { value: 'شارع 9، عمارة 4' } });
}

describe('CheckoutForm', () => {
  beforeEach(() => {
    window.localStorage.clear();
    seed();
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('shows the cart total with the shipping fee for the chosen governorate', async () => {
    render(<CheckoutForm zones={zones} profile={profile} />);

    await waitFor(() => expect(screen.getByText('900 ج.م')).toBeTruthy());
    expect(screen.getByText('930 ج.م')).toBeTruthy();

    fireEvent.change(screen.getByLabelText('المحافظة'), { target: { value: 'الجيزة' } });

    expect(screen.getByText('940 ج.م')).toBeTruthy();
  });

  it('quotes first and then places the order, then clears the cart', async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce({ ok: true, status: 200, json: async () => quote })
      .mockResolvedValueOnce({ ok: true, status: 201, json: async () => placed });
    vi.stubGlobal('fetch', fetchMock);

    render(<CheckoutForm zones={zones} profile={profile} />);
    await waitFor(() => expect(screen.getByText('900 ج.م')).toBeTruthy());
    fill();
    fireEvent.click(screen.getByRole('button', { name: 'إتمام الطلب' }));

    await waitFor(() => expect(screen.getByText('ACM-1001')).toBeTruthy());
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/store/cart/quote');
    expect(fetchMock.mock.calls[1][0]).toBe('/api/store/orders');
    expect(JSON.parse(window.localStorage.getItem(CART_STORAGE_KEY) ?? 'null')).toEqual([]);

    // Both calls carry one idempotency key, so a retry cannot become a second order.
    const first = JSON.parse(fetchMock.mock.calls[0][1].body);
    const second = JSON.parse(fetchMock.mock.calls[1][1].body);
    expect(first.idempotencyKey).toBeTruthy();
    expect(second.idempotencyKey).toBe(first.idempotencyKey);
  });

  it('refuses to place an order the server says is not available', async () => {
    const fetchMock = vi.fn().mockResolvedValueOnce({
      ok: true,
      status: 200,
      json: async () => ({ ...quote, available: false }),
    });
    vi.stubGlobal('fetch', fetchMock);

    render(<CheckoutForm zones={zones} profile={profile} />);
    await waitFor(() => expect(screen.getByText('900 ج.م')).toBeTruthy());
    fill();
    fireEvent.click(screen.getByRole('button', { name: 'إتمام الطلب' }));

    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain('لم تعد متاحة'));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(JSON.parse(window.localStorage.getItem(CART_STORAGE_KEY) ?? '[]')).toHaveLength(1);
  });

  it('shows the refusal when the order itself is rejected', async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce({ ok: true, status: 200, json: async () => quote })
      .mockResolvedValueOnce({ ok: false, status: 409, json: async () => ({ error: 'phone blocked' }) });
    vi.stubGlobal('fetch', fetchMock);

    render(<CheckoutForm zones={zones} profile={profile} />);
    await waitFor(() => expect(screen.getByText('900 ج.م')).toBeTruthy());
    fill();
    fireEvent.click(screen.getByRole('button', { name: 'إتمام الطلب' }));

    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain('لم نتمكن'));
  });

  it('offers pickup only when the shop does', async () => {
    render(<CheckoutForm zones={zones} profile={{ ...profile, pickupEnabled: false }} />);

    await waitFor(() => expect(screen.getByText('900 ج.م')).toBeTruthy());
    expect(screen.queryByLabelText('استلام من الفرع')).toBeNull();
  });

  it('takes the order as pickup when the shop has no shipping zones', async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce({ ok: true, status: 200, json: async () => ({ ...quote, shippingFee: 0, total: 900 }) })
      .mockResolvedValueOnce({ ok: true, status: 201, json: async () => ({ ...placed, total: 900 }) });
    vi.stubGlobal('fetch', fetchMock);

    render(<CheckoutForm zones={[]} profile={profile} />);

    await waitFor(() => expect(screen.getByText(/التوصيل غير متاح بعد/)).toBeTruthy());
    expect(screen.queryByLabelText('المحافظة')).toBeNull();
    expect(screen.queryByLabelText('العنوان')).toBeNull();

    fireEvent.change(screen.getByLabelText('الاسم'), { target: { value: 'يوسف' } });
    fireEvent.change(screen.getByLabelText('الهاتف'), { target: { value: '01000000000' } });
    fireEvent.click(screen.getByRole('button', { name: 'إتمام الطلب' }));

    await waitFor(() => expect(screen.getByText('ACM-1001')).toBeTruthy());
    const sent = JSON.parse(fetchMock.mock.calls[1][1].body);
    expect(sent.fulfilment).toBe('pickup');
    expect(sent.address).toBeNull();
  });

  it('says the shop is not taking orders when it delivers nowhere and has no pickup', async () => {
    render(<CheckoutForm zones={[]} profile={{ ...profile, pickupEnabled: false, whatsapp: '01000000000' }} />);

    await waitFor(() => expect(screen.getByText(/لا يستقبل طلبات الآن/)).toBeTruthy());
    expect(screen.queryByRole('button', { name: 'إتمام الطلب' })).toBeNull();
    const link = screen.getByRole('link', { name: '01000000000' }) as HTMLAnchorElement;
    expect(link.href).toContain('wa.me/01000000000');
  });
});
