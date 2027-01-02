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
 * The brand page, held to what it is for.
 *
 * bdaey.com is Bdaey's front door, not the store's: it says who Bdaey is, keeps the commercial and
 * the private activities apart, and leaves the price to store.bdaey.com. It also has to stay honest
 * about what nobody has written yet, so the draft markers are part of the contract.
 */
describe('the brand page', () => {
  it('opens with Bdaey, in one h1', () => {
    const { container } = render(<Home />);
    const headings = container.querySelectorAll('h1');

    expect(headings).toHaveLength(1);
    expect(headings[0].textContent).toContain('نبني أنظمة');
  });

  it('has the story, the journey, the activities, the gallery and the way to reach Bdaey', () => {
    const { container } = render(<Home />);

    for (const id of ['story', 'journey', 'activities', 'gallery', 'contact']) {
      expect(container.querySelector(`#${id}`)).not.toBeNull();
    }
  });

  it('keeps the commercial activities and Bdaey\'s own apart', () => {
    const { container } = render(<Home />);
    const text = container.textContent ?? '';

    expect(text).toContain('أنشطة تجارية');
    expect(text).toContain('أنشطة خاصة ببدائي');
    expect(container.querySelectorAll('.card.commercial').length).toBeGreaterThan(0);
    expect(container.querySelectorAll('.card.private').length).toBeGreaterThan(0);
  });

  it('sends the visitor to the store page instead of pricing the store here', () => {
    const { container } = render(<Home />);
    const text = container.textContent ?? '';

    expect(container.querySelector('a[href="/store"]')).not.toBeNull();
    expect(text).not.toContain('400 جنيه');
    expect(text).not.toContain('2%');
  });

  it('marks every part that still needs Bdaey\'s own words', () => {
    const { container } = render(<Home />);

    expect(container.querySelectorAll('[data-draft="true"]').length).toBeGreaterThan(0);
    expect(container.querySelectorAll('[data-slot]').length).toBeGreaterThan(0);
  });

  it('keeps the copy plain: no exclamation marks', () => {
    const { container } = render(<Home />);

    expect(container.textContent ?? '').not.toContain('!');
  });
});
