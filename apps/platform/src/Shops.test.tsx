import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import Shops from './Shops';

/**
 * Opening a shop is the button that creates a tenant, a subdomain and an owner account, and the
 * API hands the owner's first password back exactly once. So the two things worth proving are
 * that nothing is created before the question is answered, and that the password is on screen
 * afterwards - it cannot be read again.
 */

const shops = [
  {
    id: '11111111-1111-1111-1111-111111111111',
    name: 'Acme',
    status: 'active',
    createdAt: '2026-12-01T10:00:00Z',
    domains: ['acme.bdaey.com'],
    userCount: 3,
  },
  {
    id: '22222222-2222-2222-2222-222222222222',
    name: 'Nour',
    status: 'read_only',
    createdAt: '2026-12-20T10:00:00Z',
    domains: ['nour.bdaey.com'],
    userCount: 1,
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

/** Types into a controlled input the way a person would: the setter React is watching. */
function type(input: HTMLInputElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
  setter?.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
}

describe('the shops screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
  });

  it('lists the shops with their state, host and people', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      return respond(200, shops);
    }));

    const { container } = render(<Shops onOpenGrants={() => {}} onOpenBilling={() => {}} />);

    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));
    const first = container.querySelector('tbody tr') as HTMLElement;
    expect(first.textContent).toContain('Acme');
    expect(first.textContent).toContain('active');
    expect(first.textContent).toContain('acme.bdaey.com');
    expect(first.textContent).toContain('3');
    expect(container.textContent).toContain('read only');
  });

  it('asks before it opens a shop, and names the shop, the host and the owner', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      if (init?.method === 'POST') {
        return respond(201, {
          tenant: { ...shops[0], id: '33333333-3333-3333-3333-333333333333', name: 'New Shop', domains: ['new.bdaey.com'] },
          owner: { id: 'owner-1', temporaryPassword: 'temp-pass-9f2', mustChangePassword: true },
        });
      }
      return respond(200, shops);
    }));

    const { container } = render(<Shops onOpenGrants={() => {}} onOpenBilling={() => {}} />);
    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));

    screen.getByRole('button', { name: 'Open a shop' }).click();
    await waitFor(() => expect(screen.getByLabelText('Shop name')).toBeTruthy());
    type(screen.getByLabelText('Shop name') as HTMLInputElement, 'New Shop');
    type(screen.getByLabelText('Subdomain') as HTMLInputElement, 'new');
    type(screen.getByLabelText("First owner's email") as HTMLInputElement, 'owner@new.example');

    screen.getByRole('button', { name: 'Open it' }).click();

    // The question is on screen, it names the shop, the host and the owner, and nothing is posted.
    await waitFor(() => expect(container.querySelector('.confirm')).toBeTruthy());
    const question = container.querySelector('.confirm') as HTMLElement;
    expect(question.textContent).toContain('New Shop');
    expect(question.textContent).toContain('new.bdaey.com');
    expect(question.textContent).toContain('owner@new.example');
    expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(0);

    screen.getByRole('button', { name: 'Yes, open it' }).click();

    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(1));
    const posted = calls.find((call) => call.init?.method === 'POST');
    expect(JSON.parse(String(posted?.init?.body))).toEqual({
      name: 'New Shop',
      status: 'active',
      host: 'new.bdaey.com',
      ownerEmail: 'owner@new.example',
    });
  });

  it('shows the owner password once, and says it cannot be read again', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      if (init?.method === 'POST') {
        return respond(201, {
          tenant: { ...shops[0], name: 'New Shop', domains: ['new.bdaey.com'] },
          owner: { id: 'owner-1', temporaryPassword: 'temp-pass-9f2', mustChangePassword: true },
        });
      }
      return respond(200, shops);
    }));

    const { container } = render(<Shops onOpenGrants={() => {}} onOpenBilling={() => {}} />);
    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));

    screen.getByRole('button', { name: 'Open a shop' }).click();
    await waitFor(() => expect(screen.getByLabelText('Shop name')).toBeTruthy());
    type(screen.getByLabelText('Shop name') as HTMLInputElement, 'New Shop');
    type(screen.getByLabelText('Subdomain') as HTMLInputElement, 'new');
    type(screen.getByLabelText("First owner's email") as HTMLInputElement, 'owner@new.example');
    screen.getByRole('button', { name: 'Open it' }).click();
    await waitFor(() => expect(container.querySelector('.confirm')).toBeTruthy());
    screen.getByRole('button', { name: 'Yes, open it' }).click();

    await waitFor(() => expect(container.querySelector('code')?.textContent).toBe('temp-pass-9f2'));
    expect(container.textContent).toContain('cannot be read again');
  });
});
