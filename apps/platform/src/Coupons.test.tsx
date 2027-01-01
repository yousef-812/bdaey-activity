import { cleanup, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import Coupons from './Coupons';

/**
 * The coupons screen: what has been handed out, and issuing one more.
 *
 * The rules live on the server - a percentage outside 1 to 100, a last day in the past, a code
 * already taken - so the screen's job is to send what was typed and show the sentence that
 * comes back. That is what these tests hold it to.
 */

const coupons = [
  {
    code: 'NOUR-25',
    discountPercent: 25,
    maxUses: 10,
    usedCount: 3,
    expiresOn: '2027-02-28',
    createdAt: '2027-01-01T10:00:00Z',
    note: 'Nour, the shop in Mansoura',
    state: 'active',
  },
  {
    code: 'OLD-10',
    discountPercent: 10,
    maxUses: 5,
    usedCount: 5,
    expiresOn: '2026-12-31',
    createdAt: '2026-12-01T10:00:00Z',
    note: null,
    state: 'used_up',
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

function type(input: HTMLInputElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
  setter?.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
}

describe('the coupons screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
  });

  it('lists the coupons with what is left of each and how it ended', async () => {
    vi.stubGlobal('fetch', vi.fn(() => respond(200, coupons)));

    const { container } = render(<Coupons />);

    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));

    const first = container.querySelector('tbody tr') as HTMLElement;
    expect(first.textContent).toContain('NOUR-25');
    expect(first.textContent).toContain('25%');
    expect(first.textContent).toContain('3 of 10');
    expect(first.textContent).toContain('active');

    expect(container.textContent).toContain('5 of 5');
    expect(container.textContent).toContain('used up');
  });

  it('sends the coupon that was typed, and says which code came back', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      if (init?.method === 'POST') {
        return respond(201, {
          code: 'NOUR-25',
          discountPercent: 25,
          maxUses: 4,
          usedCount: 0,
          expiresOn: '2027-02-28',
          createdAt: '2027-01-01T10:00:00Z',
          note: null,
          state: 'active',
        });
      }

      return respond(200, coupons);
    }));

    const { container } = render(<Coupons />);
    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));

    type(screen.getByLabelText('Code') as HTMLInputElement, 'NOUR-25');
    type(screen.getByLabelText('Discount, percent') as HTMLInputElement, '25');
    type(screen.getByLabelText('How many times it can be used') as HTMLInputElement, '4');
    type(screen.getByLabelText('Last day it works') as HTMLInputElement, '2027-02-28');

    screen.getByRole('button', { name: 'Issue it' }).click();

    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(1));
    const posted = calls.find((call) => call.init?.method === 'POST');
    expect(JSON.parse(String(posted?.init?.body))).toEqual({
      code: 'NOUR-25',
      discountPercent: 25,
      maxUses: 4,
      expiresOn: '2027-02-28',
    });

    await waitFor(() => expect(container.textContent).toContain('NOUR-25 is issued'));
  });

  it('shows the server refusal as it came, and adds nothing to the list', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      if (init?.method === 'POST') {
        return respond(400, { error: 'The discount has to be a whole number from 1 to 100.' });
      }

      return respond(200, coupons);
    }));

    const { container } = render(<Coupons />);
    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));

    type(screen.getByLabelText('Discount, percent') as HTMLInputElement, '150');
    screen.getByRole('button', { name: 'Issue it' }).click();

    await waitFor(() =>
      expect(container.textContent).toContain('The discount has to be a whole number from 1 to 100.'));
    expect(container.querySelectorAll('tbody tr')).toHaveLength(2);
  });
});
