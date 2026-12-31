import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import { PageTree, buildTree, type PageNodeView } from '@bdaey/store-ui';
import type { StoreProduct } from '@/lib/storefront';

/**
 * The renderer's contract, which is the whole reason the tree is data: a node that is switched
 * off never reaches the DOM, a container with nothing left in it disappears rather than leaving a
 * gap, the order the owner set is the order the customer sees, and a type this shop cannot draw
 * yet is skipped instead of printed.
 */

function node(overrides: Partial<PageNodeView> & Pick<PageNodeView, 'id' | 'type'>): PageNodeView {
  return {
    parentId: null,
    kind: 'component',
    sort: 0,
    enabled: true,
    settings: '{}',
    ...overrides,
  };
}

const product = (slug: string, name: string): StoreProduct => ({
  id: slug,
  slug,
  nameAr: name,
  price: 100,
  available: true,
});

// Keyed by node id, because that is how the renderer looks a card's products up.
const products = new Map<string, StoreProduct[]>([
  ['a', [product('a', 'المنتج أ')]],
  ['b', [product('b', 'المنتج ب')]],
  ['card', [product('c', 'المنتج ج')]],
]);

describe('PageTree', () => {
  it('keeps the order the owner set, not the order the rows arrived in', () => {
    const roots = buildTree([
      node({ id: 'b', type: 'product_card', sort: 1, settings: '{"product":"b"}' }),
      node({ id: 'a', type: 'product_card', sort: 0, settings: '{"product":"a"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);
    const text = container.textContent ?? '';

    expect(text.indexOf('المنتج أ')).toBeGreaterThanOrEqual(0);
    expect(text.indexOf('المنتج أ')).toBeLessThan(text.indexOf('المنتج ب'));
  });

  it('leaves a disabled node out of the DOM entirely', () => {
    const roots = buildTree([
      node({ id: 'a', type: 'text', sort: 0, settings: '{"text":"مرئي"}' }),
      node({ id: 'b', type: 'text', sort: 1, enabled: false, settings: '{"text":"مخفي"}' }),
    ]);

    render(<PageTree roots={roots} products={products} categories={[]} />);

    expect(screen.getByText('مرئي')).toBeTruthy();
    expect(screen.queryByText('مخفي')).toBeNull();
  });

  it('drops a container whose children are all disabled, rather than leaving an empty frame', () => {
    const roots = buildTree([
      node({ id: 'box', kind: 'container', type: 'row', sort: 0, settings: '{"direction":"vertical"}' }),
      node({ id: 'child', parentId: 'box', type: 'text', sort: 0, enabled: false, settings: '{"text":"مخفي"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);

    expect(container.querySelector('.page-container')).toBeNull();
  });

  it('keeps a container that still has something visible in it', () => {
    const roots = buildTree([
      node({ id: 'box', kind: 'container', type: 'row', sort: 0, settings: '{"direction":"vertical"}' }),
      node({ id: 'child', parentId: 'box', type: 'text', sort: 0, settings: '{"text":"داخل الصندوق"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);

    expect(container.querySelector('.page-container')).toBeTruthy();
    expect(screen.getByText('داخل الصندوق')).toBeTruthy();
  });

  it('skips a component type it does not know instead of printing its raw settings', () => {
    const roots = buildTree([
      node({ id: 'x', type: 'not_a_component_yet', sort: 0, settings: '{"text":"لا يجب أن يظهر"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);

    expect(container.textContent).not.toContain('لا يجب أن يظهر');
    expect(container.textContent).not.toContain('not_a_component_yet');
  });

  it('renders a container as a grid when it says so, with its own columns and gap', () => {
    const roots = buildTree([
      node({
        id: 'grid',
        kind: 'container',
        type: 'grid',
        sort: 0,
        settings: '{"direction":"grid","columns":3,"gap":12,"padding":8}',
      }),
      node({ id: 'a', parentId: 'grid', type: 'product_card', sort: 0, settings: '{"product":"a"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);
    const grid = container.querySelector('.page-container') as HTMLElement;

    expect(grid.className).toContain('page-grid');
    expect(grid.style.getPropertyValue('--page-cols')).toBe('3');
    expect(grid.style.getPropertyValue('--page-gap')).toBe('12px');
    expect(grid.style.getPropertyValue('--page-padding')).toBe('8px');
  });

  it('collapses an unset phone layout instead of squeezing the desktop columns into it', () => {
    const roots = buildTree([
      node({ id: 'three', kind: 'container', type: 'grid', sort: 0, settings: '{"direction":"grid","columns":3}' }),
      node({ id: 'a', parentId: 'three', type: 'product_card', sort: 0, settings: '{"product":"a"}' }),
      node({ id: 'four', kind: 'container', type: 'grid', sort: 1, settings: '{"direction":"grid","columns":4}' }),
      node({ id: 'b', parentId: 'four', type: 'product_card', sort: 0, settings: '{"product":"b"}' }),
      node({
        id: 'own',
        kind: 'container',
        type: 'grid',
        sort: 2,
        settings: '{"direction":"grid","columns":3,"layout":{"mobile":{"columns":2}}}',
      }),
      node({ id: 'c', parentId: 'own', type: 'product_card', sort: 0, settings: '{"product":"c"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);
    const grids = Array.from(container.querySelectorAll('.page-grid')) as HTMLElement[];

    // No phone layout set: one column, two for a four-up row.
    expect(grids[0].style.getPropertyValue('--page-cols-phone')).toBe('1');
    expect(grids[1].style.getPropertyValue('--page-cols-phone')).toBe('2');
    // The owner's own phone value wins over the default.
    expect(grids[2].style.getPropertyValue('--page-cols-phone')).toBe('2');
    // The desktop count is untouched either way.
    expect(grids[0].style.getPropertyValue('--page-cols')).toBe('3');
  });

  it('renders a spec list as label and value pairs, skipping a row with neither', () => {
    const roots = buildTree([
      node({
        id: 'specs',
        type: 'specs',
        sort: 0,
        settings: JSON.stringify({
          items: [
            { label: 'الخامة', value: 'قطن' },
            { label: '', value: '' },
            { label: 'المقاس', value: 'M' },
          ],
        }),
      }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);
    const terms = [...container.querySelectorAll('.page-specs dt')].map((el) => el.textContent);

    expect(terms).toEqual(['الخامة', 'المقاس']);
  });

  it('opens the first accordion panel and leaves the rest closed', () => {
    const roots = buildTree([
      node({
        id: 'acc',
        type: 'accordion',
        sort: 0,
        settings: JSON.stringify({
          items: [
            { title: 'الشحن', body: 'خلال ثلاثة أيام' },
            { title: 'الاستبدال', body: 'خلال أسبوع' },
          ],
        }),
      }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);
    const panels = [...container.querySelectorAll('.page-accordion details')];

    expect(panels).toHaveLength(2);
    expect((panels[0] as HTMLDetailsElement).open).toBe(true);
    expect((panels[1] as HTMLDetailsElement).open).toBe(false);
  });

  it('draws nothing for an accordion with no titles', () => {
    const roots = buildTree([
      node({ id: 'acc', type: 'accordion', sort: 0, settings: JSON.stringify({ items: [{ title: '' }] }) }),
    ]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);

    expect(container.querySelector('.page-accordion')).toBeNull();
  });

  it('draws the buy block from the product it points at, with the delivery line', () => {
    const withOptions = new Map<string, StoreProduct[]>([
      ['buy', [{ ...product('a', 'المنتج أ'), optionValues: ['S', 'M'] }]],
    ]);
    const roots = buildTree([
      node({
        id: 'buy',
        type: 'buy_block',
        sort: 0,
        settings: '{"product":"a","delivery":"التوصيل خلال ٣ أيام"}',
      }),
    ]);

    const { container } = render(<PageTree roots={roots} products={withOptions} categories={[]} />);

    expect(container.querySelector('.page-buy-price')).toBeTruthy();
    expect(screen.getByText('التوصيل خلال ٣ أيام')).toBeTruthy();
    expect(screen.getByText('S')).toBeTruthy();
    expect(container.querySelector('.page-buy-now')).toBeTruthy();
  });

  it('draws no buy block when its product cannot be found', () => {
    const roots = buildTree([node({ id: 'buy', type: 'buy_block', sort: 0, settings: '{"product":"gone"}' })]);

    const { container } = render(<PageTree roots={roots} products={products} categories={[]} />);

    expect(container.querySelector('.page-buy')).toBeNull();
  });

  it('draws the phone buy bar with the price and the action, and nothing without a product', () => {
    const withOptions = new Map<string, StoreProduct[]>([['sticky', [product('a', 'المنتج أ')]]]);
    const roots = buildTree([
      node({ id: 'sticky', type: 'sticky_buy', sort: 0, settings: '{"product":"a","label":"أضيفي للسلة"}' }),
    ]);

    const { container } = render(<PageTree roots={roots} products={withOptions} categories={[]} />);

    expect(container.querySelector('.page-sticky-buy')).toBeTruthy();
    expect(screen.getByText('أضيفي للسلة')).toBeTruthy();

    const empty = render(<PageTree roots={roots} products={new Map()} categories={[]} />);
    expect(empty.container.querySelector('.page-sticky-buy')).toBeNull();
  });
});
