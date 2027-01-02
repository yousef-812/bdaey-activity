import type { StoreCategory, StoreProduct } from '@bdaey/store-ui';

import { newId, type Node, type PageKey } from './model';

/**
 * The page a shop starts with, as a tree.
 *
 * A shop that has never opened the builder still has a page: the storefront draws it from the
 * shop's own sections. The builder has to show that same page, or the owner opens an empty canvas
 * beside a shop that is not empty. So the tree here is the one the shop already has, written as
 * nodes: the same rows in the same order, the same pictures, the same choices.
 *
 * Nothing is saved until the owner saves. Until then the storefront keeps drawing its own
 * arrangement, which is the same arrangement, and the first save turns this into the shop's config.
 */

export type ShopShape = {
  name: string;
  /** The shop's catalogue, so the canvas draws the shop's own products. */
  products?: StoreProduct[];
  /** The rows the shop already shows on its home page, in order. */
  rows: { title: string | null; products: string[] }[];
  categories: StoreCategory[];
};

function node(
  type: string,
  kind: 'container' | 'component',
  sort: number,
  settings: Record<string, unknown> = {},
  parentId: string | null = null,
): Node {
  return { id: newId(), parentId, kind, type, sort, enabled: true, settings };
}

export function homeDefaults(shop: ShopShape): Node[] {
  const nodes: Node[] = [];
  let sort = 0;

  // No banner: the storefront draws the shop's name as the page's own heading, so a seeded
  // banner repeated it. A shop that has a banner adds one from the palette.
  nodes.push(node('category_row', 'component', sort++));

  for (const row of shop.rows) {
    // A row the shop filled by hand names its products; a row that is a category says so and the
    // row fills itself. The shop's home payload carries one product per category row, so seeding
    // every row from those products would have made each row a single card.
    const category = row.title
      ? shop.categories.find((candidate) => candidate.nameAr === row.title)
      : undefined;
    nodes.push(
      node(
        'product_card',
        'component',
        sort++,
        category
          ? { variant: 'default', count: 8, category: category.slug }
          : { variant: 'default', count: Math.max(1, row.products.length), products: row.products },
      ),
    );
  }

  nodes.push(
    node('footer_columns', 'component', sort++, {
      columns: [
        {
          title: shop.name,
          links: [
            { label: 'كل المنتجات', href: '/shop/all' },
            { label: 'السلة', href: '/shop/cart' },
          ],
        },
      ],
    }),
  );

  return nodes;
}

export function listingDefaults(): Node[] {
  return [
    node('breadcrumb', 'component', 0, {
      items: [{ label: 'المتجر', href: '/shop' }, { label: 'كل المنتجات' }],
    }),
    node('filter_bar', 'component', 1),
    node('sort_control', 'component', 2),
    node('product_grid', 'component', 3, { count: 24 }),
    node('pagination', 'component', 4),
  ];
}

export function productDefaults(): Node[] {
  // Every block that shows "the product" is bound to the page rather than to a slug: one tree
  // serves every product, and the shop hands it the product the guest asked for.
  // The picture and the decision side by side, the way a product page reads. A two-column grid
  // rather than a row: a row's direction defaults to vertical, and the grid states the columns at
  // both widths, which is what the owner then edits.
  const top = node('grid', 'container', 0, {
    layout: { desktop: { columns: 2 }, mobile: { columns: 1 } },
  });
  return [
    node('breadcrumb', 'component', 0, {
      items: [{ label: 'المتجر', href: '/shop' }, { label: 'المنتج' }],
    }),
    top,
    node('gallery', 'component', 0, { bind: 'current' }, top.id),
    node('buy_block', 'component', 1, { bind: 'current' }, top.id),
    node('sticky_buy', 'component', 3, { bind: 'current' }),
    node('specs', 'component', 4, {
      items: [
        { label: 'القماش', value: 'قطن' },
        { label: 'العناية', value: 'غسيل بارد، كي على حرارة منخفضة' },
      ],
    }),
    node('accordion', 'component', 5, {
      items: [
        { title: 'الشحن والاستبدال', body: 'الشحن داخل القاهرة والجيزة 45 ج.م، والإسكندرية 60 ج.م.' },
        { title: 'المقاسات', body: 'لو بين مقاسين، خد الأكبر.' },
      ],
    }),
  ];
}

/**
 * The product page was not seeded before this binding existed: its blocks show the product the guest is looking at, and the
 * renderer has no way to say "whatever product this page is for" - a gallery node names one product
 * by slug. Seeding it would either point every product at the same photograph or draw nothing, so
 * the page keeps the storefront's own arrangement until that binding exists.
 */
export function defaultsFor(page: PageKey, shop: ShopShape): Node[] {
  if (page === 'home') {
    return homeDefaults(shop);
  }
  if (page === 'listing') {
    return listingDefaults();
  }
  return productDefaults();
}
