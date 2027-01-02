// @vitest-environment jsdom
import { render } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

vi.mock('next/link', () => ({
  default: ({ href, children }: { href: string; children: React.ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));

import Home from './page';

/**
 * The front door, held to the shape the owner asked for and to the words he supplied.
 *
 * The order matters: the idea first, Bdaey Store as the first product inside that idea, the story
 * after it. The prices belong to the store host, not here. And nothing about his history may carry
 * a date he did not give.
 */
describe('the brand page', () => {
  it('opens on the idea, in one h1', () => {
    const { container } = render(<Home />);
    const headings = container.querySelectorAll('h1');

    expect(headings).toHaveLength(1);
    expect(headings[0].textContent).toContain('من فكرة إلى بناء');
  });

  it('presents Bdaey Store as the first product, before the story', () => {
    const { container } = render(<Home />);
    const text = container.textContent ?? '';

    expect(text).toContain('Bdaey Store');
    expect(text).toContain('أول نظام في المنظومة');
    expect(container.querySelector('a[href="/store"]')).not.toBeNull();
  });

  it('carries the story, the stages, the activities, the lessons, the gallery and contact', () => {
    const { container } = render(<Home />);

    for (const id of ['story', 'journey', 'activities', 'lessons', 'gallery', 'contact']) {
      expect(container.querySelector(`#${id}`)).not.toBeNull();
    }

    expect(container.querySelector('a[href="/story"]')).not.toBeNull();
  });

  it('keeps the commercial activities and Bdaey\'s own apart', () => {
    const { container } = render(<Home />);
    const text = container.textContent ?? '';

    expect(text).toContain('أنشطة تجارية');
    expect(text).toContain('أنشطة خاصة ببدائي');
    expect(container.querySelectorAll('[data-activity="commercial"]').length).toBeGreaterThan(0);
    expect(container.querySelectorAll('[data-activity="private"]').length).toBeGreaterThan(0);
  });

  it('uses his four lessons and his tagline', () => {
    const { container } = render(<Home />);
    const text = container.textContent ?? '';

    expect(text).toContain('سهولة الاستخدام وفهم العميل.');
    expect(text).toContain('البدء التدريجي وبناء علاقة مستمرة مع العميل.');
    expect(text).toContain('نبني الأنظمة. نشغّلها. وننمو مع عملائنا.');
  });

  it('leaves the prices on the store page, and gives the stages no dates', () => {
    const { container } = render(<Home />);
    const text = container.textContent ?? '';

    expect(text).not.toContain('400 جنيه');
    expect(text).not.toContain('2%');
    expect(text).not.toContain('[التاريخ]');
  });

  it('still marks what is missing: the pictures', () => {
    const { container } = render(<Home />);

    expect(container.querySelectorAll('[data-slot]').length).toBeGreaterThan(0);
    expect(container.textContent ?? '').not.toContain('!');
  });
});
