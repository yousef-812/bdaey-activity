import { fetchStore } from '@/lib/api';
import type { StoreCategory, StoreProduct } from '@/lib/storefront';

import { buildTree, loadProducts, type PageTreeNode, type PageTreeView } from '@bdaey/store-ui';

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
): Promise<{ roots: PageTreeNode[]; products: Map<string, StoreProduct[]> } | null> {
  const tree = await fetchStore<PageTreeView>(`/api/store/page/${page}`);
  if (!tree || tree.nodes.length === 0) {
    return null;
  }

  const roots = buildTree(tree.nodes);
  const products = await loadProducts(
    tree.nodes,
    (slug) => fetchStore<StoreProduct>(`/api/store/products/${slug}`),
    async (categoryId, limit) => {
      const page = await fetchStore<{ items: StoreProduct[] }>(
        `/api/store/products?category=${categoryId}&limit=${limit}`,
      );
      return page?.items ?? [];
    },
    categories,
  );

  return { roots, products };
}
