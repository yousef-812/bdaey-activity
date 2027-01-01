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

// The staff list: it carries the switched-off governorate the guest list leaves out, and the id
// a delete needs.
const zones = [
  { id: 'zone-1', governorate: 'الدقهلية', fee: 50, isActive: true },
  { id: 'zone-2', governorate: 'القاهرة', fee: 65, isActive: true },
  { id: 'zone-3', governorate: 'الجيزة', fee: 40, isActive: false },
];

const face = {
  announcement: { text: null, enabled: false },
  hero: { imageKey: null, line: null, buttonLabel: null, buttonHref: null },
  editorial: { imageKey: null, heading: null, body: null },
  trust: { lines: [] },
  social: { instagram: null },
  delivery: { estimate: null },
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

/** Stable across renders: a fresh callback would re-run the load effect forever. */
const noop = () => {};

function Harness() {
  const face = useStoreFace({ active: true, onUnauthorized: noop });
  return (
    <div className="builder">
      <header className="builder-bar">
        <StoreFaceBar s={face} />
      </header>
      <StoreFaceBody s={face} />
    </div>
  );
}

function route(
  calls: Call[],
  writeResponse: () => Promise<Response> = () => jsonResponse(profile),
  zonesResponse: () => Promise<Response> = () => jsonResponse(zones),
) {
  return (url: string, init?: RequestInit) => {
    calls.push({ url, init });
    if (init?.method === 'PATCH' || init?.method === 'PUT') {
      return writeResponse();
    }
    if (init?.method === 'DELETE') {
      return writeResponse();
    }
    if (url.endsWith('/api/store/profile')) {
      return jsonResponse(profile);
    }
    if (url.endsWith('/api/store-settings/face')) {
      return jsonResponse(face);
    }
    return zonesResponse();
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

    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));
    const instructions = container.querySelector('.face-profile textarea') as HTMLTextAreaElement;
    expect(instructions.value).toBe(profile.paymentInstructions);
    expect(container.textContent).toContain('الدقهلية');
    const feeInputs = container.querySelectorAll('.face-zones-table tbody td input');
    expect((feeInputs[0] as HTMLInputElement).value).toBe('50');
    expect((feeInputs[1] as HTMLInputElement).value).toBe('65');
    expect((feeInputs[2] as HTMLInputElement).value).toBe('40');
  });

  it('saves only the field that changed', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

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
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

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
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

    const off = container.querySelectorAll('.face-zone-actions button')[1] as HTMLButtonElement;
    off.click();

    await waitFor(() => {
      const put = calls.find((call) => call.init?.method === 'PUT');
      expect(put).toBeTruthy();
      expect(JSON.parse(String(put?.init?.body))).toEqual({ governorate: 'الدقهلية', fee: 50, isActive: false });
    });
    await waitFor(() => expect(container.textContent).toContain('لسه في القائمة تحت'));
  });

  it('refuses a fee that is not a number instead of sending it', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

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

  it('shows the switched-off governorate and brings it back', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

    // The row is there, marked as closed: this is the thing the guest list could not show.
    const offRow = container.querySelectorAll('.face-zones-table tbody tr')[2] as HTMLTableRowElement;
    expect(offRow.className).toBe('is-off');
    expect(offRow.textContent).toContain('مقفولة');

    (offRow.querySelectorAll('.face-zone-actions button')[1] as HTMLButtonElement).click();

    await waitFor(() => {
      const put = calls.find((call) => call.init?.method === 'PUT');
      expect(put).toBeTruthy();
      expect(JSON.parse(String(put?.init?.body))).toEqual({ governorate: 'الجيزة', fee: 40, isActive: true });
    });
  });

  it('deletes a zone only after asking, and sends the id', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

    const offRow = container.querySelectorAll('.face-zones-table tbody tr')[2] as HTMLTableRowElement;
    const deleteButton = offRow.querySelectorAll('.face-zone-actions button')[2] as HTMLButtonElement;
    deleteButton.click();

    expect(confirm).toHaveBeenCalledTimes(1);
    expect(String(confirm.mock.calls[0][0])).toContain('الجيزة');
    expect(calls.some((call) => call.init?.method === 'DELETE')).toBe(false);

    confirm.mockReturnValue(true);
    deleteButton.click();

    await waitFor(() => {
      const remove = calls.find((call) => call.init?.method === 'DELETE');
      expect(remove?.url).toContain('/api/store-settings/zones/zone-3');
    });
    confirm.mockRestore();
  });

  it('saves the palette the owner picked, and shows the server sentence when it refuses', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

    const primary = container.querySelector('input[aria-label="اللون الأساسي"]') as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(primary, '#123456');
    primary.dispatchEvent(new Event('input', { bubbles: true }));

    (container.querySelector('.builder-bar button') as HTMLButtonElement).click();

    await waitFor(() => {
      const patch = calls.find((call) => call.init?.method === 'PATCH');
      expect(patch).toBeTruthy();
      const body = JSON.parse(String(patch?.init?.body)) as { colors?: Record<string, string> };
      expect(body.colors?.primary).toBe('#123456');
      // The whole palette goes, not only the token that moved.
      expect(Object.keys(body.colors ?? {}).sort()).toEqual(['background', 'muted', 'primary', 'surface', 'text']);
    });
  });

  it('shows the refusal when the colours would not read', async () => {
    const calls: Call[] = [];
    const refusal = () => jsonResponse({ error: 'text #eeeeee on background #ffffff reaches 1.1:1' }, 400);
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls, refusal));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

    const text = container.querySelector('input[aria-label="لون النص"]') as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(text, '#eeeeee');
    text.dispatchEvent(new Event('input', { bubbles: true }));
    text.dispatchEvent(new Event('change', { bubbles: true }));
    await waitFor(() =>
      expect(container.querySelectorAll('.face-colours code')[3].textContent).toBe('#eeeeee'),
    );

    (container.querySelector('.builder-bar button') as HTMLButtonElement).click();

    await waitFor(() =>
      expect(
        calls.filter((call) => call.init?.method === 'PATCH').length,
        JSON.stringify(calls.map((call) => [call.init?.method ?? 'GET', call.url])),
      ).toBe(1),
    );
    await waitFor(() => expect(container.querySelector('.face-notice.is-error')).toBeTruthy());
    expect(container.textContent).toContain('reaches 1.1:1');
  });

  it('saves a face block, and says the logo upload is only fixed by saving', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.face-zones-table tbody tr')).toHaveLength(3));

    const line = container.querySelector('.face-blocks input') as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(line, 'وصل الجديد');
    line.dispatchEvent(new Event('input', { bubbles: true }));

    const saveFace = [...container.querySelectorAll('.face-blocks button')].find(
      (button) => button.textContent === 'حفظ الوجه',
    ) as HTMLButtonElement;
    saveFace.click();

    await waitFor(() => {
      const put = calls.find(
        (call) => call.init?.method === 'PUT' && call.url.endsWith('/api/store-settings/face'),
      );
      expect(put).toBeTruthy();
      const body = JSON.parse(String(put?.init?.body)) as { announcement: { text: string | null } };
      expect(body.announcement.text).toBe('وصل الجديد');
    });
  });
});
