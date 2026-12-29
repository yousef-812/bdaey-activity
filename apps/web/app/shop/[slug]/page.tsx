import { notFound } from 'next/navigation';

import { ProductBuy } from '@/components/ProductBuy';
import { fetchStore } from '@/lib/api';
import { formatPrice } from '@/lib/money';
import type { StoreProductDetail } from '@/lib/storefront';

export const dynamic = 'force-dynamic';

/**
 * One product, rendered on the server for the host the visitor asked for.
 *
 * Everything on the page comes from the storefront API's own product view, which is narrower
 * than the staff one: a price, whether it can be bought, its images by key and its options.
 * The page never asks for a stock count, so it cannot print one.
 */
export default async function ProductPage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params;
  const product = await fetchStore<StoreProductDetail>(
    `/api/store/products/${encodeURIComponent(slug)}`,
  );

  if (!product) {
    notFound();
  }

  const cover = product.images[0];
  const lowest = product.variants.reduce<number | null>(
    (best, variant) => (best === null || variant.price < best ? variant.price : best),
    null,
  );

  return (
    <main className={cover ? 'product product-with-cover' : 'product'}>
      <p className="crumbs">
        <a href="/shop">المتجر</a>
      </p>

      {cover ? (
        <img className="product-cover" src={cover} alt={product.nameAr} width={720} height={720} />
      ) : null}

      <h1>{product.nameAr}</h1>
      {product.nameEn ? <p className="product-name-en">{product.nameEn}</p> : null}

      {lowest !== null ? (
        <p className="product-from">يبدأ من {formatPrice(lowest)}</p>
      ) : null}

      <ProductBuy product={product} />

      {product.descriptionAr ? (
        <section className="product-description">
          <h2>الوصف</h2>
          <p>{product.descriptionAr}</p>
        </section>
      ) : null}

      {product.images.length > 1 ? (
        <ul className="product-gallery">
          {product.images.slice(1).map((image) => (
            <li key={image}>
              <img src={image} alt={product.nameAr} width={240} height={240} loading="lazy" />
            </li>
          ))}
        </ul>
      ) : null}
    </main>
  );
}
