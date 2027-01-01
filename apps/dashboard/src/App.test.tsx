// @vitest-environment jsdom
import { render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import App from './App';

/**
 * The dashboard over the API it talks to: the shell that decides who is signed in and which
 * screen is on show, and the builder that reads and saves one page tree.
 *
 * These are the things that would break silently: a refused read has to become a sign-in rather
 * than an empty canvas, a saved tree has to reach the canvas as nodes, saving has to send that
 * tree back as the API expects it, and a save has to carry the CSRF token the API requires.
 */

const tree = {
  page: 'home',
  nodes: [
    {
      id: '0b000000-0000-0000-0000-000000000001',
      parentId: null,
      kind: 'container',
      type: 'row',
      sort: 0,
      enabled: true,
      settings: '{"direction":"vertical","gap":36}',
    },
    {
      id: '0b000000-0000-0000-0000-000000000002',
      parentId: '0b000000-0000-0000-0000-000000000001',
      kind: 'component',
      type: 'product_card',
      sort: 0,
      enabled: true,
      settings: '{"product":"white-cotton-shirt","count":1}',
    },
    {
      id: '0b000000-0000-0000-0000-000000000003',
      parentId: '0b000000-0000-0000-0000-000000000001',
      kind: 'component',
      type: 'product_card',
      sort: 1,
      enabled: false,
      settings: '{"product":"black-tee","count":1}',
    },
  ],
};

function jsonResponse(body: unknown, status = 200) {
  return Promise.resolve({
    ok: status >= 200 && status < 300,
    status,
    json: () => Promise.resolve(body),
    text: () => Promise.resolve(JSON.stringify(body)),
  } as Response);
}

/** A signed-in session: /api/auth/me answers with the user and the CSRF token writes carry. */
const session = { user: { email: 'owner@acme.localhost', role: 'owner' }, csrfToken: 'csrf-from-me' };

type Call = { url: string; init?: RequestInit };

/** Routes the session read, and answers everything else with the tree it was given. */
function route(calls: Call[]) {
  return (url: string, init?: RequestInit) => {
    calls.push({ url, init });
    return url.endsWith('/api/auth/me') ? jsonResponse(session) : jsonResponse(tree);
  };
}

describe('the dashboard', () => {
  beforeEach(() => {
    vi.stubGlobal('fetch', vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('asks for a sign-in when the page cannot be read', async () => {
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(() => jsonResponse({ error: 'no' }, 401));

    render(<App />);

    await waitFor(() => expect(screen.getByRole('button', { name: 'دخول' })).toBeTruthy());
  });

  it('shows every saved node in the layers list, including a disabled one', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<App />);

    // The layers list is the tree: three rows, one of them the card the tree saved disabled.
    await waitFor(() => expect(container.querySelectorAll('.builder-layers li')).toHaveLength(3));
    const layers = container.querySelector('.builder-layers') as HTMLElement;
    expect(layers.textContent).toContain('صف');
    expect(layers.textContent).toContain('بطاقة منتج');
  });

  it('saves the tree back as a list of nodes', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<App />);
    // The tree has to be in before a save can carry it: wait for the layers it draws.
    await waitFor(() => expect(container.querySelectorAll('.builder-layers li')).toHaveLength(3));
    const saveButton = container.querySelector('.builder-bar button.save');
    expect(saveButton).toBeTruthy();
    (saveButton as HTMLButtonElement).click();

    await waitFor(() => {
      const put = calls.find((call) => call.init?.method === 'PUT');
      expect(put).toBeTruthy();
      const body = JSON.parse(String(put?.init?.body)) as { id: string; kind: string }[];
      expect(body).toHaveLength(3);
      expect(body[0].kind).toBe('container');
      expect(body.some((node) => node.id === '0b000000-0000-0000-0000-000000000003')).toBe(true);
    });
  });

  it('carries the CSRF token /me handed back on a save', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<App />);
    await waitFor(() => expect(container.querySelectorAll('.builder-layers li')).toHaveLength(3));
    (container.querySelector('.builder-bar button.save') as HTMLButtonElement).click();

    await waitFor(() => {
      const put = calls.find((call) => call.init?.method === 'PUT');
      expect(put).toBeTruthy();
      const sent = (put?.init?.headers ?? {}) as Record<string, string>;
      expect(sent['X-CSRF-Token']).toBe('csrf-from-me');
    });
  });

  it('keeps the screen choice and the screen own controls in one bar', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<App />);

    await waitFor(() => expect(container.querySelector('.builder-bar')).toBeTruthy());
    const bar = container.querySelector('.builder-bar') as HTMLElement;
    // The shell's screen switch and the builder's own save button sit in the same bar.
    expect(bar.textContent).toContain('المصمم');
    expect(bar.querySelector('button.save')).toBeTruthy();
    expect(bar.textContent).toContain('الصفحة الرئيسية');
  });
});
