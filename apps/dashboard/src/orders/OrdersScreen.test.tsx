// @vitest-environment jsdom
import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import App from '../App';
import { OrdersBar, OrdersBody } from './OrdersScreen';
import { useOrders } from './useOrders';

/**
 * The orders screen over the API it talks to. The shop's whole reason to open it is the two
 * things that would break silently: a payment recorded without being asked, and a refusal from
 * the API - a 409 on an order already paid - read as if it had worked.
 */

const pending = {
  id: '0c000000-0000-0000-0000-000000000001',
  number: 'ORD-1001',
  status: 'pending',
  paymentStatus: 'unpaid',
  fulfilment: 'delivery',
  phone: '01012345678',
  customerName: 'منى',
  total: 1550,
  createdAt: '2027-01-01T10:00:00Z',
};

const shipped = {
  ...pending,
  id: '0c000000-0000-0000-0000-000000000002',
  number: 'ORD-1002',
  status: 'shipped',
  paymentStatus: 'paid',
  customerName: null,
  total: 900,
};

const detail = {
  ...pending,
  paymentMethod: 'transfer',
  address: { city: 'المنصورة', street: 'شارع ٩' },
  items: [{ variantId: '0c000000-0000-0000-0000-0000000000aa', name: 'تي شيرت قطن', unitPrice: 750, quantity: 2, lineTotal: 1500 }],
  subtotal: 1500,
  shippingFee: 50,
  discount: 0,
  expiresAt: '2027-01-02T10:00:00Z',
  events: [{ kind: 'placed', note: null, actorUserId: null, createdAt: '2027-01-01T10:00:00Z' }],
};

function jsonResponse(body: unknown, status = 200) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    json: () => Promise.resolve(body),
    text: () => Promise.resolve(JSON.stringify(body)),
  } as Response);
}

type Call = { url: string; init?: RequestInit };

function Harness() {
  const orders = useOrders({ active: true, onUnauthorized: () => {} });
  return (
    <div className="builder">
      <header className="builder-bar">
        <OrdersBar o={orders} />
      </header>
      <OrdersBody o={orders} />
    </div>
  );
}

/** Answers the list, the one order, and every move with what the API returns. */
function route(calls: Call[], moveResponse: () => Promise<Response> = () => jsonResponse(detail)) {
  return (url: string, init?: RequestInit) => {
    calls.push({ url, init });
    if (init?.method === 'POST') {
      return moveResponse();
    }
    if (/\/api\/orders\/[0-9a-f-]{36}$/.test(url)) {
      return jsonResponse(detail);
    }
    return jsonResponse({ items: [pending, shipped], nextCursor: null });
  };
}

describe('the orders screen', () => {
  afterEach(() => {
    cleanup();
  });

  // The stub stays installed between tests: a screen can still have a fetch in flight when a
  // test ends, and an unstubbed global would send it to the network instead of the mock.
  beforeEach(() => {
    vi.unstubAllGlobals();
    vi.stubGlobal('fetch', vi.fn());
  });

  it('lists an order with its number, customer, total, order status and payment status', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);

    await waitFor(() => expect(container.querySelectorAll('.orders-table tbody tr')).toHaveLength(2));
    const first = container.querySelector('.orders-table tbody tr') as HTMLElement;
    expect(first.textContent).toContain('ORD-1001');
    expect(first.textContent).toContain('منى');
    expect(first.textContent).toContain('1550.00');
    expect(first.textContent).toContain('قيد الانتظار');
    expect(first.textContent).toContain('غير مدفوع');
    // The row the API sent without a name falls back to the phone it did send.
    expect(container.textContent).toContain('01012345678');
  });

  it('filters the list by status', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    render(<Harness />);
    await waitFor(() => expect(calls.some((call) => call.url === '/api/orders')).toBe(true));

    screen.getByRole('button', { name: 'قيد الانتظار' }).click();

    await waitFor(() => expect(calls.some((call) => call.url === '/api/orders?status=pending')).toBe(true));
  });

  it('opens one order to its lines, totals, address and payment method', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.orders-table tbody tr')).toHaveLength(2));

    (container.querySelector('.orders-table tbody tr') as HTMLElement).click();

    await waitFor(() => expect(container.querySelector('.orders-detail h2')?.textContent).toContain('ORD-1001'));
    const aside = container.querySelector('.orders-detail') as HTMLElement;
    expect(aside.textContent).toContain('تي شيرت قطن');
    expect(aside.textContent).toContain('تحويل أو محفظة');
    expect(aside.textContent).toContain('شارع ٩');
    expect(aside.textContent).toContain('المنصورة');
    expect(aside.textContent).toContain('1500.00');
    expect(aside.textContent).toContain('1550.00');
    expect(calls.some((call) => call.url === `/api/orders/${pending.id}`)).toBe(true);
  });

  it('asks before it marks an order paid, and posts only once asked', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.orders-table tbody tr')).toHaveLength(2));
    (container.querySelector('.orders-table tbody tr') as HTMLElement).click();
    await waitFor(() => expect(container.querySelector('.orders-detail h2')).toBeTruthy());

    screen.getByRole('button', { name: 'تسجيل الدفع' }).click();

    // The question is on the screen and nothing has been posted yet.
    await waitFor(() => expect(container.querySelector('.orders-confirm')).toBeTruthy());
    expect(calls.filter((call) => call.url.endsWith('/mark-paid'))).toHaveLength(0);

    await waitFor(() => expect(container.querySelector('.orders-confirm')).toBeTruthy());
    screen.getByRole('button', { name: 'أيوه، ادفع' }).click();

    await waitFor(() => expect(calls.filter((call) => call.url.endsWith('/mark-paid'))).toHaveLength(1));
    const posted = calls.find((call) => call.url.endsWith('/mark-paid'));
    expect(posted?.init?.method).toBe('POST');
  });

  it('shows the API saying the order is already paid instead of reporting a payment', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(
      route(calls, () => jsonResponse({ error: 'the order is already paid' }, 409)),
    );

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.orders-table tbody tr')).toHaveLength(2));
    (container.querySelector('.orders-table tbody tr') as HTMLElement).click();
    await waitFor(() => expect(container.querySelector('.orders-detail h2')).toBeTruthy());

    screen.getByRole('button', { name: 'تسجيل الدفع' }).click();
    await waitFor(() => expect(container.querySelector('.orders-confirm')).toBeTruthy());
    screen.getByRole('button', { name: 'أيوه، ادفع' }).click();

    await waitFor(() => expect(container.querySelector('.orders-notice.is-error')).toBeTruthy());
    const notice = container.querySelector('.orders-notice') as HTMLElement;
    expect(notice.textContent).toContain('409');
    expect(notice.textContent).toContain('the order is already paid');
    expect(notice.textContent).not.toContain('تم تسجيل الدفع');
  });

  it('offers only the moves the order can still make, and posts the one that is picked', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.orders-table tbody tr')).toHaveLength(2));
    (container.querySelector('.orders-table tbody tr') as HTMLElement).click();
    await waitFor(() => expect(container.querySelector('.orders-detail h2')).toBeTruthy());

    // A pending order can be confirmed or cancelled; it cannot be shipped or delivered yet.
    const actions = container.querySelector('.orders-actions') as HTMLElement;
    expect(actions.textContent).toContain('تأكيد الطلب');
    expect(actions.textContent).toContain('إلغاء');
    expect(actions.textContent).not.toContain('تم الشحن');
    expect(actions.textContent).not.toContain('تم التسليم');

    screen.getByRole('button', { name: 'تأكيد الطلب' }).click();

    await waitFor(() => expect(calls.some((call) => call.url.endsWith('/confirm'))).toBe(true));
  });

  it('is reachable from the shell as its own screen', async () => {
    window.location.hash = '#orders';
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      return url.endsWith('/api/auth/me')
        ? jsonResponse({ user: { email: 'owner@acme.localhost', role: 'owner' }, csrfToken: 'csrf' })
        : jsonResponse({ items: [pending], nextCursor: null });
    });

    const { container } = render(<App />);

    await waitFor(() => expect(container.querySelector('.orders-table')).toBeTruthy());
    // The builder is not on show, so it never asked for a page tree.
    expect(calls.some((call) => call.url.includes('/api/store-settings/pages/'))).toBe(false);
    window.location.hash = '';
  });
});
