// @vitest-environment jsdom
import { cleanup, render, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import App from '../App';
import { ProductsBar, ProductsBody } from './ProductsScreen';
import { useProducts } from './useProducts';

/**
 * The catalogue screen over the API it talks to. Two things here can lose a shop's data quietly:
 * a save that does not carry the variant set it loaded (which retires what it leaves out) and a
 * save that ignores the version it read (which overwrites somebody else's edit). Both are tested.
 */

const listItem = {
  id: '0d000000-0000-0000-0000-000000000001',
  categoryId: null,
  nameAr: 'تي شيرت قطن',
  nameEn: null,
  slug: 'white-tee',
  status: 'active',
  version: 1,
  variantCount: 2,
  minPrice: 750,
  maxPrice: 800,
  updatedAt: '2027-01-01T10:00:00Z',
};

const valueM = { id: '0d000000-0000-0000-0000-0000000000a1', value: 'M', sort: 0 };
const valueL = { id: '0d000000-0000-0000-0000-0000000000a2', value: 'L', sort: 1 };

const product = {
  id: listItem.id,
  categoryId: null,
  nameAr: 'تي شيرت قطن',
  nameEn: null,
  slug: 'white-tee',
  descriptionAr: 'قطن',
  descriptionEn: null,
  status: 'active',
  version: 7,
  options: [{ id: '0d000000-0000-0000-0000-0000000000b1', name: 'المقاس', sort: 0, values: [valueM, valueL] }],
  variants: [
    { id: '0d000000-0000-0000-0000-0000000000c1', productId: listItem.id, sku: 'tee-M', barcode: null, price: 750, compareAtPrice: null, isActive: true, optionValueIds: [valueM.id] },
    { id: '0d000000-0000-0000-0000-0000000000c2', productId: listItem.id, sku: 'tee-L', barcode: null, price: 800, compareAtPrice: null, isActive: true, optionValueIds: [valueL.id] },
  ],
  images: [],
};

const branches = [{ id: '0d000000-0000-0000-0000-0000000000d1', name: 'Main', isActive: true, isOnline: true, safetyReserve: 0 }];
const stock = {
  items: [
    { branchId: branches[0].id, variantId: product.variants[0].id, sku: 'tee-M', onHand: 5, reserved: 1, available: 4 },
  ],
  nextCursor: null,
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

/** Stable across renders: a new callback each render would re-run the screen's load forever. */
const noop = () => {};

function Harness() {
  const products = useProducts({ active: true, onUnauthorized: noop });
  return (
    <div className="builder">
      <header className="builder-bar">
        <ProductsBar p={products} />
      </header>
      <ProductsBody p={products} />
    </div>
  );
}

function route(calls: Call[], saveResponse: () => Promise<Response> = () => jsonResponse({ ...product, version: 8 })) {
  return (url: string, init?: RequestInit) => {
    calls.push({ url, init });
    if (init?.method === 'PATCH') {
      return saveResponse();
    }
    if (/\/api\/products\/[0-9a-f-]{36}$/.test(url)) {
      return jsonResponse(product);
    }
    if (url.includes('/api/products')) {
      return jsonResponse({ items: [listItem], nextCursor: null });
    }
    if (url.includes('/api/branches')) {
      return jsonResponse(branches);
    }
    // Stock is read one variant at a time, so answer with that variant's row only.
    const asked = url.split('variantId=')[1];
    return jsonResponse({
      items: stock.items.filter((row) => !asked || row.variantId === asked),
      nextCursor: null,
    });
  };
}

describe('the products screen', () => {
  beforeEach(() => {
    vi.unstubAllGlobals();
    vi.stubGlobal('fetch', vi.fn());
  });

  afterEach(() => {
    cleanup();
  });

  it('lists a product with its status, sizes and price range', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);

    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));
    const row = container.querySelector('.products-table tbody tr') as HTMLElement;
    expect(row.textContent).toContain('تي شيرت قطن');
    expect(row.textContent).toContain('معروض');
    expect(row.textContent).toContain('2');
    expect(row.textContent).toContain('750.00');
  });

  it('searches on the server', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));

    const search = container.querySelector('.products-search') as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(search, 'tee');
    search.dispatchEvent(new Event('input', { bubbles: true }));
    (container.querySelector('.builder-bar button') as HTMLButtonElement).click();

    await waitFor(() => expect(calls.some((call) => call.url.includes('q=tee'))).toBe(true));
  });

  it('opens a product with its sizes and the version it read', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));

    (container.querySelector('.products-table tbody tr') as HTMLElement).click();

    await waitFor(() => expect(container.querySelectorAll('.products-variants tbody tr')).toHaveLength(2));
    expect(container.querySelector('.products-version')?.textContent).toContain('7');
  });

  it('saves the whole variant set it loaded, with the version it read', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));
    (container.querySelector('.products-table tbody tr') as HTMLElement).click();
    await waitFor(() => expect(container.querySelectorAll('.products-variants tbody tr')).toHaveLength(2));

    const priceInput = container.querySelectorAll('.products-variants tbody tr')[0].querySelectorAll('input')[1] as HTMLInputElement;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
    setter?.call(priceInput, '760');
    priceInput.dispatchEvent(new Event('input', { bubbles: true }));

    (container.querySelector('.products-actions button.save') as HTMLButtonElement).click();

    await waitFor(() => {
      const patch = calls.find((call) => call.init?.method === 'PATCH');
      expect(patch).toBeTruthy();
      const body = JSON.parse(String(patch?.init?.body)) as {
        version: number;
        variants: { id?: string; sku: string; price: number; selection: { option: number; value: number }[] }[];
        options: { name: string; values: string[] }[];
      };
      // The version that was read, both variants, and the option set unchanged.
      expect(body.version).toBe(7);
      expect(body.variants).toHaveLength(2);
      expect(body.variants[0].id).toBe(product.variants[0].id);
      expect(body.variants[0].price).toBe(760);
      expect(body.variants[1].sku).toBe('tee-L');
      expect(body.options[0]).toEqual({ name: 'المقاس', values: ['M', 'L'] });
      // Named by position into those options, never by value id: the PATCH replaces the values.
      expect(body.variants[0].selection).toEqual([{ option: 0, value: 0 }]);
      expect(body.variants[1].selection).toEqual([{ option: 0, value: 1 }]);
      expect(Object.keys(body.variants[0])).not.toContain('optionValueIds');
    });
  });

  it('shows the API refusing a stale save instead of reporting success', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(
      route(calls, () =>
        jsonResponse({ error: 'the product is at version 9; reload it and try again' }, 409),
      ),
    );

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));
    (container.querySelector('.products-table tbody tr') as HTMLElement).click();
    await waitFor(() => expect(container.querySelectorAll('.products-variants tbody tr')).toHaveLength(2));

    (container.querySelector('.products-actions button.save') as HTMLButtonElement).click();

    await waitFor(() => expect(container.querySelector('.products-notice.is-error')).toBeTruthy());
    const notice = container.querySelector('.products-notice') as HTMLElement;
    expect(notice.textContent).toContain('409');
    expect(notice.textContent).toContain('version 9');
    expect(notice.textContent).not.toContain('تم الحفظ');
  });

  it('uploads a picture as a file, without a JSON content type', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));
    (container.querySelector('.products-table tbody tr') as HTMLElement).click();
    await waitFor(() => expect(container.querySelectorAll('.products-variants tbody tr')).toHaveLength(2));

    const input = container.querySelector('.products-upload input') as HTMLInputElement;
    const file = new File(['x'], 'tee.png', { type: 'image/png' });
    Object.defineProperty(input, 'files', { value: [file] });
    input.dispatchEvent(new Event('change', { bubbles: true }));

    await waitFor(() => {
      const post = calls.find((call) => call.url.endsWith('/images') && call.init?.method === 'POST');
      expect(post).toBeTruthy();
      expect(post?.init?.body instanceof FormData).toBe(true);
      const sent = (post?.init?.headers ?? {}) as Record<string, string>;
      expect(sent['content-type']).toBeUndefined();
    });
  });

  it('shows the stock it read for the open product', async () => {
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation(route(calls));

    const { container } = render(<Harness />);
    await waitFor(() => expect(container.querySelectorAll('.products-table tbody tr')).toHaveLength(1));
    (container.querySelector('.products-table tbody tr') as HTMLElement).click();

    await waitFor(() => expect(container.querySelectorAll('.products-stock tbody tr')).toHaveLength(1));
    const row = container.querySelector('.products-stock tbody tr') as HTMLElement;
    expect(row.textContent).toContain('Main');
    expect(row.textContent).toContain('tee-M');
    expect(row.textContent).toContain('4');
  });

  it('is reachable from the shell as its own screen', async () => {
    window.location.hash = '#products';
    const calls: Call[] = [];
    (fetch as unknown as ReturnType<typeof vi.fn>).mockImplementation((url: string, init?: RequestInit) => {
      calls.push({ url, init });
      if (url.endsWith('/api/auth/me')) {
        return jsonResponse({ user: { email: 'owner@acme.localhost', role: 'owner' }, csrfToken: 'csrf' });
      }
      if (url.includes('/api/products')) {
        return jsonResponse({ items: [listItem], nextCursor: null });
      }
      return jsonResponse(stock);
    });

    const { container } = render(<App />);

    await waitFor(() => expect(container.querySelector('.products-body')).toBeTruthy());
    expect(calls.some((call) => call.url.includes('/api/orders'))).toBe(false);
    window.location.hash = '';
  });
});
