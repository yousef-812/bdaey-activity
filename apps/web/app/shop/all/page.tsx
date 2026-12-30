import { fetchStore } from '@/lib/api';
import { ProductRow } from '@/components/StoreSections';
import type { StoreCategory, StoreHome } from '@/lib/storefront';

export const dynamic = 'force-dynamic';

/**
 * Everything the shop sells, on one page, so no product is reachable only by guessing its
 * address. The category filter is the one the header and the category row already link to.
 */
export default async function AllProductsPage({
  searchParams,
}: {
  searchParams: Promise<{ category?: string }>;
}) {
  const { category } = await searchParams;
  const home = await fetchStore<StoreHome>('/api/store/home');

  if (!home) {
    return (
      <main>
        <h1>المتجر غير متاح</h1>
      </main>
    );
  }

  const categories = (await fetchStore<StoreCategory[]>('/api/store/categories')) ?? [];
  const chosen = category ? categories.find((entry) => entry.slug === category) : undefined;

  // The storefront home carries the sections it was given; the listing shows every product in
  // them once, so a product that appears in two sections is not listed twice.
  const seen = new Set<string>();
  const products = home.sections
    .flatMap((section) => section.products)
    .filter((product) => {
      if (seen.has(product.id)) {
        return false;
      }
      seen.add(product.id);
      return true;
    });

  return (
    <main>
      <h1>{chosen ? chosen.nameAr : 'كل المنتجات'}</h1>
      <p className="listing-count">{products.length} منتج</p>
      <ProductRow section={{ kind: 'all', title: null, products }} limit={products.length} />
      <p>
        <a href="/shop">رجوع للمتجر</a>
      </p>
    </main>
  );
}
