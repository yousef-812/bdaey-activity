import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import Grants from './Grants';

/**
 * Grants change access and, for branches and Facebook, what the shop is billed. So every grant and
 * every revocation asks first, in words that name the shop, the grant and the money - and nothing
 * is sent before the question is answered. The expiry is shown but not set: the invoice cycle owns
 * it, and the screen says so.
 */

const tenantId = '11111111-1111-1111-1111-111111111111';

const shops = [
  { id: tenantId, name: 'Acme', status: 'active', createdAt: '2026-12-01T10:00:00Z', domains: ['acme.bdaey.com'], userCount: 3 },
];

const terms = {
  id: 't1',
  effectiveMonth: '2026-12',
  baseMonthlyPrice: 250,
  commissionRatePercent: 2,
  extraBranchMonthlyPrice: 150,
  facebookMonthlyPrice: 100,
  onlineGraceDays: 5,
  offlineGraceDays: 10,
  createdAt: '2026-12-01T00:00:00Z',
};

const grants = [
  { code: 'base', name: 'Base', enabled: true, state: 'granted', quantity: null, periodEnd: '2027-01-01T00:00:00Z', expiresAt: '2027-01-06T00:00:00Z', graceDays: 5 },
  { code: 'storefront', name: 'Storefront', enabled: true, state: 'granted', quantity: null, periodEnd: '2027-01-01T00:00:00Z', expiresAt: '2027-01-06T00:00:00Z', graceDays: 5 },
  { code: 'branches', name: 'Branches', enabled: true, state: 'granted', quantity: 4, periodEnd: '2027-01-01T00:00:00Z', expiresAt: '2027-01-11T00:00:00Z', graceDays: 10 },
  { code: 'facebook', name: 'Facebook', enabled: false, state: 'revoked', quantity: null, periodEnd: null, expiresAt: null, graceDays: null },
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

function routes(calls: Call[]) {
  return vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    calls.push({ url, init });

    if (url.endsWith('/api/platform/tenants')) {
      return respond(200, shops);
    }

    if (url.endsWith('/api/platform/billing/versions/current')) {
      return respond(200, terms);
    }

    if (url.endsWith(`/api/platform/tenants/${tenantId}/grants`)) {
      return respond(200, grants);
    }

    if (init?.method === 'PUT') {
      return respond(200, {});
    }

    return respond(404, { error: 'not found' });
  });
}

describe('the grants screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it('asks before it grants, and names the shop, the branches and the price', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    render(<Grants />);
    await waitFor(() => expect(screen.getByText('Branches')).toBeTruthy());

    const grantButtons = screen.getAllByRole('button', { name: 'Grant' });
    grantButtons[2].click();

    expect(confirm).toHaveBeenCalledTimes(1);
    const asked = confirm.mock.calls[0][0] as string;
    expect(asked).toContain('Acme');
    expect(asked).toContain('4 branches');
    expect(asked).toContain('150.00 EGP a month each');
    expect(asked).toContain('2 are included');

    // Cancelled: nothing is sent.
    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'PUT')).toHaveLength(0));
  });

  it('sends the grant once the question is answered, and names the price on the next invoice', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);

    render(<Grants />);
    await waitFor(() => expect(screen.getByText('Facebook')).toBeTruthy());

    const grantButtons = screen.getAllByRole('button', { name: 'Grant' });
    grantButtons[3].click();

    const asked = confirm.mock.calls[0][0] as string;
    expect(asked).toContain('Turn on Facebook for Acme?');
    expect(asked).toContain('100.00 EGP a month');

    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'PUT')).toHaveLength(1));
    const put = calls.find((call) => call.init?.method === 'PUT')!;
    expect(put.url).toContain(`/api/platform/tenants/${tenantId}/services/facebook`);
    expect(JSON.parse(String(put.init?.body))).toMatchObject({ enabled: true });
  });

  it('asks before it revokes, and says the shop loses it at its next request', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    render(<Grants />);
    await waitFor(() => expect(screen.getByText('Facebook')).toBeTruthy());

    screen.getAllByRole('button', { name: 'Revoke' })[3].click();

    const asked = confirm.mock.calls[0][0] as string;
    expect(asked).toContain('Turn off Facebook for Acme?');
    expect(asked).toContain('next request');
    expect(calls.filter((call) => call.init?.method === 'PUT')).toHaveLength(0);
  });

  it('shows the expiry and says the invoice cycle sets it, not this screen', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));

    render(<Grants />);
    await waitFor(() => expect(screen.getByText('Access stops')).toBeTruthy());
    expect(screen.getByText(/the invoice cycle sets it/)).toBeTruthy();
    expect(screen.getByText(/2 are included in the base subscription/)).toBeTruthy();
  });

  it('suspends as its own action, and says what the customer will see', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', routes(calls));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    render(<Grants />);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Suspend this shop' })).toBeTruthy());

    screen.getByRole('button', { name: 'Suspend this shop' }).click();

    expect(confirm).toHaveBeenCalledTimes(1);
    const asked = confirm.mock.calls[0][0] as string;
    expect(asked).toContain('Suspend Acme?');
    expect(asked).toContain('403');
    expect(asked).toContain('Forbidden');
    expect(asked).toContain('cannot sign in');
    expect(asked).toContain('nothing but setting it back to active undoes this');

    // Cancelled: the shop keeps its state.
    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'PATCH')).toHaveLength(0));
  });

  it('shows a suspended shop, and offers the way back', async () => {
    const calls: Call[] = [];
    const suspended = [{ ...shops[0], status: 'suspended' }];
    vi.stubGlobal(
      'fetch',
      vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
        const url = String(input);
        calls.push({ url, init });
        if (url.endsWith('/api/platform/tenants')) {
          return respond(200, suspended);
        }
        if (url.endsWith('/api/platform/billing/versions/current')) {
          return respond(200, terms);
        }
        if (url.endsWith(`/api/platform/tenants/${tenantId}/grants`)) {
          return respond(200, grants);
        }
        return respond(404, { error: 'not found' });
      }),
    );

    render(<Grants />);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Set it back to active' })).toBeTruthy());
    expect(screen.getByText(/bare 403 page, not the shop/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Suspend this shop' })).toBeNull();
  });
});
