import { cleanup, render, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import Enquiries from './Enquiries';

/**
 * The enquiries screen is the answer to "who asked us to call them": the phone number has to be
 * on it, and a coupon has to show what it was worth, because that is what the person was told.
 */

const enquiries = [
  {
    id: '55555555-5555-5555-5555-555555555555',
    shopName: 'Nour',
    ownerName: 'Nour Hassan',
    phone: '01012345678',
    couponCode: 'NOUR-25',
    discountPercent: 25,
    status: 'new',
    createdAt: '2027-01-01T10:00:00Z',
  },
  {
    id: '66666666-6666-6666-6666-666666666666',
    shopName: 'Hoda',
    ownerName: 'Hoda Adel',
    phone: '01198765432',
    couponCode: null,
    discountPercent: null,
    status: 'new',
    createdAt: '2027-01-01T09:00:00Z',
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

describe('the enquiries screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
  });

  it('lists who asked, with the number to call and what their coupon was worth', async () => {
    vi.stubGlobal('fetch', vi.fn(() => respond(200, enquiries)));

    const { container } = render(<Enquiries />);

    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(2));

    const first = container.querySelector('tbody tr') as HTMLElement;
    expect(first.textContent).toContain('Nour');
    expect(first.textContent).toContain('01012345678');
    expect(first.textContent).toContain('NOUR-25 (25%)');

    expect(container.textContent).toContain('Hoda');
    expect(container.textContent).toContain('none');
  });

  it('says so when nobody has asked yet', async () => {
    vi.stubGlobal('fetch', vi.fn(() => respond(200, [])));

    const { container } = render(<Enquiries />);

    await waitFor(() => expect(container.textContent).toContain('Nobody has asked yet.'));
  });
});
