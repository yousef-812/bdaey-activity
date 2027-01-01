import type { PageNodeView, StoreCategory, StoreProduct } from '@bdaey/store-ui';

import { num, str, type Node } from './model';

/**
 * The tree the package renders, in the shape it expects: settings as JSON text.
 *
 * The page's own hero has no picture yet, and a hero without one falls back to words on a band of
 * colour - the variant the owner is not choosing between. The canvas shows the picture variant with
 * a real image from this shop's own media, and the settings panel says the picture is a preview
 * rather than letting the canvas imply the page already has one.
 */
const PREVIEW_HERO_IMAGES: Record<string, string> = {
  picture:
    '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/657665b7-5cfe-4f87-9f7b-b1aac263e0c8.jpg',
  banner:
    '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/4c97ad67-102a-4351-8bf8-5729d9e0aa4e.jpg',
};

function previewSettings(node: Node): Record<string, unknown> {
  if ((node.type === 'banner' || node.type === 'hero') && !str(node.settings, 'imageUrl')) {
    const variant = str(node.settings, 'variant', 'picture');
    // Words-only stays words-only; the two picture variants get different photographs so the
    // palette reads as three banners rather than the same one repeated.
    const image = PREVIEW_HERO_IMAGES[variant];
    if (image) {
      return { ...node.settings, imageUrl: image };
    }
  }
  return node.settings;
}

export function wireNodes(nodes: Node[]): PageNodeView[] {
  return nodes.map((node) => ({
    id: node.id,
    parentId: node.parentId,
    kind: node.kind,
    type: node.type,
    sort: node.sort,
    enabled: node.enabled,
    settings: JSON.stringify(previewSettings(node)),
  }));
}

/**
 * The products the canvas draws. These are real rows from the store's own API - the same names,
 * prices and photographs a customer sees - because a card with no photograph is not the card the
 * owner is judging. Only the mapping from a node to a product is a stand-in, and the settings
 * panel says so where a node has a product.
 */
const DEMO_PRODUCTS: StoreProduct[] = [
  {
    id: 'demo-shirt',
    slug: 'white-cotton-shirt',
    nameAr: 'تي شيرت قطن أبيض',
    price: 750,
    available: true,
    description: 'قميص من القطن المصري بقصة مستقيمة، يلبس مفتوحًا أو مغلقًا.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/4c97ad67-102a-4351-8bf8-5729d9e0aa4e.jpg',
    hoverImageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/79f4f978-a142-46a5-819e-e17d4e4b609f.jpg',
  },
  {
    id: 'demo-blazer',
    slug: 'winter-jacket',
    nameAr: 'بليزر بيج',
    price: 1800,
    available: true,
    description: 'جاكيت بطبقة عازلة وياقة مرتفعة، للشتاء في المدينة.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/657665b7-5cfe-4f87-9f7b-b1aac263e0c8.jpg',
    hoverImageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/f3da95e1-5fac-4434-88f0-7e855c424fbe.jpg',
  },
  {
    id: 'demo-bag',
    slug: 'leather-bag',
    nameAr: 'حقيبة جلد أسود',
    price: 1200,
    available: true,
    description: 'حقيبة جلد طبيعي بسيور قابلة للتعديل.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/f95a0ae2-31c9-436c-a969-539c458f1d12/b0682430-2000-4c07-8d50-0fab333bfbef.jpg',
    hoverImageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/f95a0ae2-31c9-436c-a969-539c458f1d12/a93c25ad-34c6-4fac-8a99-02f3c7cf6b47.jpg',
  },
  {
    id: 'demo-linen',
    slug: 'cotton-shirt',
    nameAr: 'قميص كتان',
    price: 450,
    available: true,
    description: 'قميص كتان خفيف، مناسب للصيف.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/549afd05-37ad-4b1e-ac6d-c32dfdfb9c60/ae0e24d9-d0b9-40e7-b25e-e0b361b8cdfc.jpg',
  },
];

export function fixtures(nodes: Node[]): Map<string, StoreProduct[]> {
  const map = new Map<string, StoreProduct[]>();
  let index = 0;
  for (const node of nodes) {
    if (node.type !== 'product_card' && node.type !== 'buy_block' && node.type !== 'sticky_buy') {
      continue;
    }
    const product = DEMO_PRODUCTS[index % DEMO_PRODUCTS.length];
    index += 1;
    map.set(node.id, [
      {
        ...product,
        id: node.id,
        price: num(node.settings, 'price', product.price),
      },
    ]);
  }
  return map;
}

/**
 * The shop's categories, with real pictures. The canvas draws the categories row from these, and a
 * tile node picks its own out of them by slug; a row with no categories would draw nothing at all,
 * so the fixtures are the shop's actual sections rather than an empty list.
 */
const DEMO_CATEGORIES: StoreCategory[] = [
  { id: 'demo-clothing', nameAr: 'ملابس', slug: 'clothing', sort: 0, imageUrl: DEMO_PRODUCTS[0].imageUrl },
  { id: 'demo-bags', nameAr: 'شنط', slug: 'bags', sort: 1, imageUrl: DEMO_PRODUCTS[2].imageUrl },
  { id: 'demo-shoes', nameAr: 'أحذية', slug: 'shoes', sort: 2, imageUrl: DEMO_PRODUCTS[1].imageUrl },
  { id: 'demo-outer', nameAr: 'جاكيتات', slug: 'outerwear', sort: 3, imageUrl: DEMO_PRODUCTS[3].imageUrl },
];

export function categoryFixtures(nodes: Node[]): StoreCategory[] {
  const named = nodes
    .filter((node) => node.type === 'category_tile' && str(node.settings, 'category'))
    .map((node) => str(node.settings, 'category'));

  if (named.length === 0) {
    return DEMO_CATEGORIES;
  }

  return named.map((slug, index) => ({
    id: `tile-${slug}`,
    nameAr: DEMO_CATEGORIES.find((category) => category.slug === slug)?.nameAr ?? slug,
    slug,
    sort: index,
    imageUrl: DEMO_CATEGORIES[index % DEMO_CATEGORIES.length].imageUrl,
  }));
}
