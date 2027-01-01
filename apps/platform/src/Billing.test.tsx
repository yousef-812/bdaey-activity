import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import Billing from './Billing';

/**
 * This screen is where money moves. Two writes live on it: changing a subscription's cycle and
 * recording a payment against an invoice. Both have to ask first, in words that name the shop and
 * the amount, and neither may send anything before the question is answered. The price is read
 * from the service price list, because the subscription has no price of its own.
 */

const tenantId = '11111111-1111-1111-1111-111111111111';

const shops = [
  { id: tenantId, name: 'Acme', status: 'active', createdAt: '2026-12-01T10:00:00Z', domains: ['acme.bdaey.com'], userCount: 3 },
];

const services = [
  { code: 'base', name: 'Base', monthlyPrice: 250, yearlyPrice: 3000, isActive: true },
];

const subscriptions = [
  {
    id: 'aaaaaaaa-1111-1111-1111-111111111111',
    subjectTenantId: tenantId,
    serviceCode: 'base',
    cycle: 'monthly',
    status: 'active',
    periodStart: '2026-12-01T00:00:00Z',
    periodEnd: '2027-01-01T00:00:00Z',
  },
];

const invoices = [
  {
    id: 'bbbbbbbb-1111-1111-1111-111111111111',
    number: 'INV-1',
    subjectTenantId: tenantId,
    total: 500,
    dueAt: '2027-01-05T00:00:00Z',
    status: 'open',
    issuedAt: '2026-12-28T00:00:00Z',
    remindedAt: null,
    paidAt: null,
  },
];

function respond(status: number, body: unknown) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    statusText: '',
    text: () => Promise.resolve(JSON.stringify(body)),
  } as Response);
}

type Call = { url: string; init?: RequestInit };

/** Picks an option in a select the way a person would: the setter React is watching, then change. */
function choose(select: HTMLSelectElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')?.set;
  setter?.call(select, value);
  fireEvent.change(select);
}

/** Types into a controlled input the way a person would. */
function type(input: HTMLInputElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
  setter?.call(input, value);
  fireEvent.change(input);
}

function routes(calls: Call[], onWrite?: (url: string, init?: RequestInit) => void) {
  return vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    calls.push({ url, init });

    if (url.endsWith('/api/platform/tenants')) {
      return respond(200, shops);
    }

    if (url.endsWith('/api/platform/services')) {
      return respond(200, services);
    }

    if (url.includes('/api/platform/subscriptions?')) {
      return respond(200, subscriptions);
    }

    if (url.includes('/api/platform/invoices?')) {
      return respond(200, invoices);
    }

    if (init?.method !== undefined && init.method !== 'GET') {
      onWrite?.(url, init);
      return respond(200, subscriptions[0]);
    }

    return respond(404, { error: 'not found' });
  });
}

describe('the billing screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
  });

  it('shows the subscription, the price from the price list, and when it next bills', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));

    render(<Billing />);

    await waitFor(() => expect(screen.getByText('250.00 EGP')).toBeTruthy());
    expect(screen.getByText('2027-01-01')).toBeTruthy();
    expect(screen.getByText(/The price is the one on the service price list/)).toBeTruthy();
  });

  it('asks before it changes the cycle, and names the shop and the new price', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));

    render(<Billing />);
    await waitFor(() => expect(screen.getByText('250.00 EGP')).toBeTruthy());

    choose(screen.getByLabelText('Cycle for base') as HTMLSelectElement, 'yearly');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Change' })).toBeTruthy());
    expect(screen.getByText('3000.00 EGP')).toBeTruthy();

    screen.getByRole('button', { name: 'Change' }).click();
    await waitFor(() => expect(screen.getByText(/Change Acme's base subscription from monthly to yearly\?/)).toBeTruthy());
    expect(screen.getByText(/will be 3000.00 EGP/)).toBeTruthy();
    expect(calls.filter((call) => call.init?.method === 'PUT')).toHaveLength(0);

    screen.getByRole('button', { name: 'Yes, change it' }).click();

    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'PUT')).toHaveLength(1));
    const put = calls.find((call) => call.init?.method === 'PUT')!;
    expect(put.url).toContain(`/api/platform/subscriptions/${tenantId}/base`);
    expect(JSON.parse(String(put.init?.body))).toMatchObject({ cycle: 'yearly', status: 'active' });
  });

  it('asks before it records a payment, and names the shop, the invoice and the amount', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));

    render(<Billing />);
    await waitFor(() => expect(screen.getByText('INV-1')).toBeTruthy());
    expect(screen.getByText('unpaid')).toBeTruthy();

    screen.getByRole('button', { name: 'Record payment' }).click();
    await waitFor(() =>
      expect(screen.getByText(/Record a payment of 500.00 EGP for Acme, invoice INV-1\?/)).toBeTruthy(),
    );
    expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(0);

    type(screen.getByLabelText('Reference') as HTMLInputElement, 'TRX-99');
    screen.getByRole('button', { name: 'Yes, record it' }).click();

    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(1));
    const post = calls.find((call) => call.init?.method === 'POST')!;
    expect(post.url).toContain('/api/platform/invoices/bbbbbbbb-1111-1111-1111-111111111111/payments');
    expect(JSON.parse(String(post.init?.body))).toMatchObject({ amount: 500, reference: 'TRX-99' });
  });
});
