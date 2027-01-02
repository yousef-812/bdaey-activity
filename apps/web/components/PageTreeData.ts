import { fetchStore } from '@/lib/api';
import type { StoreCategory, StoreProduct } from '@/lib/storefront';

import {
  buildTree,
  loadProducts,
  type ListingView,
  type PageTreeNode,
  type PageTreeView,
} from '@bdaey/store-ui';

/**
 * The page the builder saved for this shop, or null when nothing has been built yet.
 *
 * This is the only part of the renderer that talks to the API, and it is kept apart from the
 * components on purpose: the tree itself renders from plain data, so it can be tested without a
 * server and without the request context `fetchStore` needs.
 */
export async function loadPageTree(
  categories: StoreCategory[],
  page = 'home',
  listing?: ListingView,
  current?: string,
): Promise<{ roots: PageTreeNode[]; products: Map<string, StoreProduct[]> } | null> {
  const tree = await fetchStore<PageTreeView>(`/api/store/page/${page}`);
  if (!tree || tree.nodes.length === 0) {
    return null;
  }

  const roots = buildTree(tree.nodes);

  // The single-product endpoint answers with the product page's shape (variants, images, options),
  // not the card's: no price, no availability, no photograph. The cards and the buy block need
  // the list shape, so the catalogue is read once and looked up by slug.
  const catalogue =
    (await fetchStore<{ items: StoreProduct[] }>('/api/store/products?limit=100'))?.items ?? [];
  const bySlug = new Map(catalogue.map((product) => [product.slug, product]));

  const products = await loadProducts(
    tree.nodes,
    async (slug) => bySlug.get(slug) ?? null,
    async (categoryId, limit) => {
      const page = await fetchStore<{ items: StoreProduct[] }>(
        `/api/store/products?category=${categoryId}&limit=${limit}`,
      );
      return page?.items ?? [];
    },
    categories,
    // A listing grid asks for the whole catalogue when the address names no category: the
    // catalogue read above is already the answer, so the shop is not asked twice.
    async (limit) => catalogue.slice(0, limit),
    listing,
    current,
  );

  return { roots, products };
}
