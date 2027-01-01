/**
 * The dashboard's API, from the browser that is already on the shop's host.
 *
 * Every call carries the session cookie; anything that writes also carries the CSRF token the
 * login handed back, or that /api/auth/me refreshes after a reload. The API refuses a write
 * without it, so a screen that saves has to hold one.
 */

export const API = (import.meta.env.VITE_API_BASE as string | undefined) ?? '';

let csrfToken: string | null = null;

export function setCsrfToken(token: string | null): void {
  csrfToken = token;
}

/** Headers for a call: JSON when it has a body, and the CSRF token when there is one. */
export function headers(json = false): Record<string, string> {
  const out: Record<string, string> = {};
  if (json) {
    out['content-type'] = 'application/json';
  }
  if (csrfToken !== null) {
    out['X-CSRF-Token'] = csrfToken;
  }
  return out;
}

export type Session = { email: string; role: string };

/** Who this browser is signed in as, and the token to write with. Null when nobody is. */
export async function currentSession(): Promise<Session | null> {
  const response = await fetch(`${API}/api/auth/me`, { credentials: 'include' });
  if (!response.ok) {
    return null;
  }
  const body = (await response.json()) as { user?: { email?: string; role?: string }; csrfToken?: string };
  setCsrfToken(body.csrfToken ?? null);
  return { email: body.user?.email ?? '', role: body.user?.role ?? '' };
}

/** Signs in, and keeps the CSRF token the login answers with. */
export async function signIn(email: string, password: string): Promise<number> {
  const response = await fetch(`${API}/api/auth/login`, {
    method: 'POST',
    credentials: 'include',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ email, password }),
  });
  if (!response.ok) {
    return response.status;
  }
  const body = (await response.json()) as { csrfToken?: string };
  setCsrfToken(body.csrfToken ?? null);
  return response.status;
}
