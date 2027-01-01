import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import JoinForm from './JoinForm';

/**
 * The signup form, held to the two things it promises: the discount it shows came from the
 * server rather than from the page, and the sentence a refusal comes back as is what the person
 * reads.
 */

type Call = { url: string; init?: RequestInit };

function respond(status: number, body: unknown) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    statusText: '',
    json: () => Promise.resolve(body),
  } as Response);
}

function type(input: HTMLInputElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
  setter?.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
}

describe('the signup form', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('asks the server what a coupon is worth before anything is submitted', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      return respond(200, { code: 'NOUR-25', discountPercent: 25 });
    }));

    const { container } = render(<JoinForm />);

    const coupon = screen.getByLabelText('كود الخصم (لو معاك)') as HTMLInputElement;
    type(coupon, 'NOUR-25');
    // React listens for focusout, which is the bubbling half of leaving a field: a bare blur
    // event never reaches its handler.
    fireEvent.focusOut(coupon);

    await waitFor(() => expect(container.textContent).toContain('25%'));
    expect(calls.some((call) => call.url.includes('/api/public/coupons/check'))).toBe(true);
    expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(0);
  });

  it('sends the four fields, and shows the message the server answered with', async () => {
    const calls: Call[] = [];
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      calls.push({ url, init });

      if (init?.method === 'POST') {
        return respond(201, {
          id: '77777777-7777-7777-7777-777777777777',
          discountPercent: 25,
          message: 'شكرًا. هنكلمك على 01012345678 بخصوص نور.',
        });
      }

      return respond(200, { discountPercent: 25 });
    }));

    const { container } = render(<JoinForm />);

    type(screen.getByLabelText('اسم المحل') as HTMLInputElement, 'نور');
    type(screen.getByLabelText('اسمك') as HTMLInputElement, 'نور حسن');
    type(screen.getByLabelText('رقم الموبايل') as HTMLInputElement, '01012345678');
    type(screen.getByLabelText('كود الخصم (لو معاك)') as HTMLInputElement, 'NOUR-25');

    screen.getByRole('button', { name: 'ابعت' }).click();

    await waitFor(() => expect(calls.filter((call) => call.init?.method === 'POST')).toHaveLength(1));

    const posted = calls.find((call) => call.init?.method === 'POST');
    expect(posted?.url).toBe('/api/public/enquiries');
    expect(JSON.parse(String(posted?.init?.body))).toEqual({
      shopName: 'نور',
      ownerName: 'نور حسن',
      phone: '01012345678',
      couponCode: 'NOUR-25',
    });

    await waitFor(() => expect(container.textContent).toContain('هنكلمك على 01012345678'));
  });

  it('shows the refusal the server sent, under the form', async () => {
    vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
      if (init?.method === 'POST') {
        return respond(400, {
          error: 'رقم الموبايل شكله مش مظبوط. اكتبه بكود البلد، زي 01012345678 أو +201012345678.',
        });
      }

      return respond(200, { discountPercent: 10 });
    }));

    const { container } = render(<JoinForm />);

    type(screen.getByLabelText('اسم المحل') as HTMLInputElement, 'نور');
    type(screen.getByLabelText('اسمك') as HTMLInputElement, 'نور حسن');
    type(screen.getByLabelText('رقم الموبايل') as HTMLInputElement, '12345');

    screen.getByRole('button', { name: 'ابعت' }).click();

    await waitFor(() => expect(container.textContent).toContain('رقم الموبايل شكله مش مظبوط'));
    expect(container.querySelector('form')).not.toBeNull();
  });
});
