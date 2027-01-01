// @vitest-environment jsdom
import { cleanup, render, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import App from '../App';
import { StoreFaceBar, StoreFaceBody } from './StoreFaceScreen';
import { useStoreFace } from './useStoreFace';

/**
 * The shop's face over the API it talks to. What matters here is that the sentence a customer
 * needs before paying can actually be saved, and that a delivery fee is sent as the API reads it
 * - one upsert per governorate - rather than as a screen that believes it can delete one.
 */

const profile = {
  name: 'متجر النور',
  logoKey: null,
  whatsapp: '01012345678',
  paymentInstructions: 'حوّل على 01012345678 وابعت صورة التحويل.',
  returnPolicy: 'الاسترجاع خلال ١٤ يوم.',
  pickupEnabled: true,
  colors: {},
  palette: {},
  face: {},
};

const zones = [
  { governorate: 'الدقهلية', fee: 50 },
  { governorate: 'القاهرة', fee: 65 },
];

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
  const face = useStoreFace({ active: true, onUnauthorized: () => {} });
  return (
    <div className="builder">
      <header className="builder-bar">
        <StoreFaceBar s={face} />
      </header>
      <StoreFaceBody s={face} />
    </div>
  );
}

function route(calls: Call[], writeResponse: () => Promise<Response> = () => jsonResponse(profile)) {
  return (url: string, init?: RequestInit) => {
    calls.push({ url, init });
    if (init?.method === 'PATCH' || init?.method === 'PUT') {
      return writeResponse();
    }
    return url.endsWith('/api/store/profile') ? jsonResponse(profile) : jsonResponse(zones);
  };
}

describe('the shop face screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
    vi.stubGlobal('fetch', vi.fn());
  });

  afterEach(() => {
    cleanup();
  });

  it('shows the payment instructions a customer reads and the fees by governorate', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);

    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(2));
    const instructions = container.querySelector('.face-profile textarea') as HTMLTextAreaElement;
    expect(instructions.value).toBe(profile.paymentInstructions);
    expect(container.textContent).toContain('الدقهلية');
    const feeInputs = container.querySelectorAll('.face-zones-table tbody td input');
    expect((feeInputs[0] as HTMLInputElement).value).toBe('50');
    expect((feeInputs[1] as HTMLInputElement).value).toBe('65');
  });

  it('saves only the field that changed', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(2));

    const instructions = container.querySelector('.face-profile textarea') as HTMLTextAreaElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')?.set;
    setter?.call(instructions, 'حوّل على 01099999999.');
    instructions.dispatchEvent(new Event('input', { bubbles: true }));

    (container.querySelector('.builder-bar button') as HTMLButtonElement).click();

    await waitFor(() => {
      const patch = calls.find((call) => call.init?.method === 'PATCH');
      expect(patch).toBeTruthy();
      const body = JSON.parse(String(patch?.init?.body)) as Record<string, unknown>;
      expect(body).toEqual({ paymentInstructions: 'حوّل على 01099999999.' });
    });
  });

  it('sends a changed fee as one upsert for that governorate', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(2));

    const feeInput = container.querySelector('.face-zones-table tbody tr td input') as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(feeInput, '70');
    feeInput.dispatchEvent(new Event('input', { bubbles: true }));

    (container.querySelector('.face-zone-actions button') as HTMLButtonElement).click();

    await waitFor(() => {
      const put = calls.find((call) => call.init?.method === 'PUT');
      expect(put).toBeTruthy();
      expect(JSON.parse(String(put?.init?.body))).toEqual({ governorate: 'الدقهلية', fee: 70, isActive: true });
    });
  });

  it('switches a governorate off and says it will leave the list', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(2));

    const off = container.querySelectorAll('.face-zone-actions button')[1] as HTMLButtonElement;
    off.click();

    await waitFor(() => {
      const put = calls.find((call) => call.init?.method === 'PUT');
      expect(put).toBeTruthy();
      expect(JSON.parse(String(put?.init?.body))).toEqual({ governorate: 'الدقهلية', fee: 50, isActive: false });
    });
    await waitFor(() => expect(container.textContent).toContain('مش هتظهر في القائمة'));
  });

  it('refuses a fee that is not a number instead of sending it', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(2));

    const feeInput = container.querySelector('.face-zones-table tbody tr td input') as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(feeInput, '');
    feeInput.dispatchEvent(new Event('input', { bubbles: true }));

    (container.querySelector('.face-zone-actions button') as HTMLButtonElement).click();

    await waitFor(() => expect(container.querySelector('.face-notice.is-error')).toBeTruthy());
    expect(calls.some((call) => call.init?.method === 'PUT')).toBe(false);
  });

  it('is reachable from the shell as its own screen', async () => {
    window.location.hash = '#store';
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      if (url.endsWith('/api/auth/me')) {
        return jsonResponse({ user: { email: 'owner@acme.localhost', role: 'owner' }, csrfToken: 'csrf' });
      }
      return url.endsWith('/api/store/profile') ? jsonResponse(profile) : jsonResponse(zones);
    });

    const { container } = render(<App />);

    await waitFor(() => expect(container.querySelector('.face-body')).toBeTruthy());
    expect(calls.some((call) => call.url.includes('/api/orders'))).toBe(false);
    expect(calls.some((call) => call.url.includes('/api/store-settings/pages/'))).toBe(false);
    window.location.hash = '';
  });
});
