import { render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import App from './App';

function respond(status: number, body: unknown) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    statusText: '',
    text: () => Promise.resolve(JSON.stringify(body)),
  } as Response);
}

describe('App', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('asks for the password when there is no session', async () => {
    vi.stubGlobal('fetch', vi.fn(() => respond(401, { error: 'unauthorized' })));

    render(<App />);

    await waitFor(() => expect(screen.getByRole('heading', { name: 'Sign in' })).toBeTruthy());
    expect(screen.getByRole('heading', { level: 1 }).textContent).toContain('platform');
  });

  it('asks for the second factor once the password is accepted', async () => {
    const fetchMock = vi.fn((path: string) => {
      if (path === '/api/platform/auth/me') {
        return respond(401, { error: 'unauthorized' });
      }

      return respond(200, { mfaRequired: true, totpSetUp: true, csrfToken: 'csrf-1' });
    });
    vi.stubGlobal('fetch', fetchMock);

    render(<App />);

    await waitFor(() => expect(screen.getByRole('heading', { name: 'Sign in' })).toBeTruthy());

    const email = screen.getByLabelText('Email') as HTMLInputElement;
    const password = screen.getByLabelText('Password') as HTMLInputElement;
    email.value = 'owner@bdaey.com';
    password.value = 'a long password';
    email.dispatchEvent(new Event('input', { bubbles: true }));
    password.dispatchEvent(new Event('input', { bubbles: true }));

    screen.getByRole('button', { name: 'Continue' }).click();

    await waitFor(() => expect(screen.getByRole('heading', { name: 'Second factor' })).toBeTruthy());
  });
});
