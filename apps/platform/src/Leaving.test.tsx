import { cleanup, render, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import Leaving from './Leaving';

/**
 * The leaving list: who asked, in what state their shop is, and why they said so. It is the only
 * place a pending deletion is visible, so it has to name the shop and the state plainly.
 */

const pending = [
  {
    id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    tenantId: '11111111-1111-1111-1111-111111111111',
    tenantName: 'Nour',
    tenantStatus: 'read_only',
    reason: 'بنقفل المحل',
    createdAt: '2027-01-01T10:00:00Z',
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

describe('the leaving screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    cleanup();
  });

  it('lists who asked to leave, with the state of their shop and their reason', async () => {
    vi.stubGlobal('fetch', vi.fn(() => respond(200, pending)));

    const { container } = render(<Leaving />);

    await waitFor(() => expect(container.querySelectorAll('tbody tr')).toHaveLength(1));
    const row = container.querySelector('tbody tr') as HTMLElement;
    expect(row.textContent).toContain('Nour');
    expect(row.textContent).toContain('read_only');
    expect(row.textContent).toContain('بنقفل المحل');
  });

  it('says so when nobody has asked', async () => {
    vi.stubGlobal('fetch', vi.fn(() => respond(200, [])));

    const { container } = render(<Leaving />);

    await waitFor(() => expect(container.textContent).toContain('Nobody has asked to leave.'));
  });
});
