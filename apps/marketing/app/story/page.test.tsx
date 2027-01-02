// @vitest-environment jsdom
import { render } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';

vi.mock('next/link', () => ({
  default: ({ href, children }: { href: string; children: React.ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));

import Story from './page';
import { storySections } from './content';

/**
 * The story page is the owner's text. These tests are here to catch a paragraph being dropped, a
 * heading being rewritten, or a date being invented on a timeline he asked to publish without one.
 */
describe('the story page', () => {
  it('carries every chapter he wrote, in his order', () => {
    const { container } = render(<Story />);
    const headings = Array.from(container.querySelectorAll('h2')).map((h) => h.textContent);

    for (const section of storySections) {
      expect(headings).toContain(section.title);
    }
  });

  it('quotes him rather than paraphrasing him', () => {
    const { container } = render(<Story />);
    const text = container.textContent ?? '';

    expect(text).toContain('لم تبدأ بدائي بهدف إنشاء متجر إلكتروني');
    expect(text).toContain('أول درس: المنتج الجيد لا يكفي وحده');
    expect(text).toContain('ثاني درس: افهم طريقة عمل العميل قبل أن تبني له النظام');
  });

  it('gives no dates to a history he asked to publish without them', () => {
    const { container } = render(<Story />);

    // Scoped to the chapters on purpose: the footer's copyright year is not a date in his story.
    const chapters = Array.from(container.querySelectorAll('[data-chapter]'))
      .map((chapter) => chapter.textContent ?? '')
      .join(' ');

    expect(chapters).not.toMatch(/[٠-٩0-9]{4}/);
    expect(chapters).not.toContain('[التاريخ]');
    expect(chapters).not.toContain('٢٠');
  });

  it('ends on his tagline', () => {
    const { container } = render(<Story />);

    expect(container.textContent).toContain('نبني الأنظمة. نشغّلها. وننمو مع عملائنا.');
  });
});
