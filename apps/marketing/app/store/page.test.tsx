// @vitest-environment jsdom
import { render } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

// The page is a server component that uses Next's Link, which wants a router mounted above it.
// The tests are about the words and the numbers, so Link is reduced to the anchor it renders.
vi.mock('next/link', () => ({
  default: ({ href, children }: { href: string; children: React.ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));

import Store from './page';

/**
 * The store page, held to the numbers and the words that were settled.
 *
 * The prices are the ones the terms table bills, so a page that drifts from them is a promise
 * the system will not keep. The copy rules are the owner's: plain Egyptian Arabic, no exclamation
 * marks, no promises about setup time or about uploading a shop's products.
 */
describe('the store page', () => {
  it('says the four prices', () => {
    const { container } = render(<Store />);
    const text = container.textContent ?? '';

    expect(text).toContain('400 جنيه في الشهر');
    expect(text).toContain('2% على مبيعات الشهر بعد المرتجعات');
    expect(text).toContain('كل فرع زيادة 100 جنيه في الشهر');
    expect(text).toContain('موديول فيسبوك 500 جنيه في الشهر');
    expect(text).toContain('فرعين أوفلاين داخلين في السعر');
  });

  it('works the 2% through an example', () => {
    const { container } = render(<Store />);
    const text = container.textContent ?? '';

    expect(text).toContain('10,000');
    expect(text).toContain('1,000');
    expect(text).toContain('9,000');
    expect(text).toContain('180 جنيه');
  });

  it('opens the signup form, and the demo on its own host', () => {
    const { container } = render(<Store />);

    const joins = Array.from(container.querySelectorAll('a[href="/join"]')).map(
      (a) => a.textContent ?? '',
    );
    expect(joins.some((text) => text.includes('قولنا عن محلك'))).toBe(true);

    const demo = container.querySelector('a[href="https://demo.store.bdaey.com"]');
    expect(demo?.textContent).toContain('افتح الديمو');
  });

  it('describes every part of the system, not just the price', () => {
    const { container } = render(<Store />);
    const text = container.textContent ?? '';

    for (const feature of ['المتجر الأونلاين', 'المخزون لكل مقاس', 'الشحن', 'الكاشير', 'الصفحات']) {
      expect(text).toContain(feature);
    }
  });

  it('keeps the copy plain: no exclamation marks, no setup time, no uploading his products', () => {
    const { container } = render(<Store />);
    const text = container.textContent ?? '';

    expect(text).not.toContain('!');
    expect(text).not.toMatch(/خلال|في خلال|يوم عمل|أيام/);
    expect(text).not.toMatch(/بنرفع|نرفعلك|هنرفع/);
  });
});
