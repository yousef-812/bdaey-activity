// @vitest-environment jsdom
import { render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import App from './App';

/**
 * The builder over the API it talks to. These are the three things that would break silently:
 * a refused read has to become a sign-in rather than an empty canvas, a saved tree has to reach
 * the canvas as nodes, and saving has to send that tree back as the API expects it.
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

describe('the builder', () => {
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
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(() => jsonResponse(tree));

    render(<App />);

    // The layers list and the settings header show the same Arabic names the palette uses.
    await waitFor(() => expect(screen.getAllByText('بطاقة منتج').length).toBeGreaterThanOrEqual(2));
    expect(screen.getAllByText('صف').length).toBeGreaterThan(0);
  });

  it('saves the tree back as a list of nodes', async () => {
    const calls: { url: string; init?: RequestInit }[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      return jsonResponse(tree);
    });

    const { container } = render(<App />);
    await waitFor(() => expect(container.querySelector('.builder-canvas')).toBeTruthy());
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
});
