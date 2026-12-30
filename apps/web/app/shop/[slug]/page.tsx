import { notFound } from 'next/navigation';

import { AnnouncementStrip } from '@/components/AnnouncementStrip';
import { ProductBuy } from '@/components/ProductBuy';
import { ProductGallery } from '@/components/ProductGallery';
import { DeliveryLine, StoreFooter, StoreHeader } from '@/components/StoreSections';
import { fetchStore } from '@/lib/api';
import type { StoreCategory, StoreHome, StoreProductDetail } from '@/lib/storefront';

export const dynamic = 'force-dynamic';

/**
 * One product, rendered on the server for the host the visitor asked for.
 *
 * Everything on the page comes from the storefront API's own product view, which is narrower
 * than the staff one: a price, whether it can be bought, its images by key and its options.
 * The page never asks for a stock count, so it cannot print one.
 *
 * The frame is the home page's frame: the same announcement strip, the same header, the same
 * footer, from the same components. The text column carries the title, the English name, the
 * buy card and then the delivery estimate, in that order; the picture and its thumbnails are
 * the other column.
 */
export default async function ProductPage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params;
  const [product, home, categories] = await Promise.all([
    fetchStore<StoreProductDetail>(`/api/store/products/${encodeURIComponent(slug)}`),
    fetchStore<StoreHome>('/api/store/home'),
    fetchStore<StoreCategory[]>('/api/store/categories'),
  ]);

  if (!product) {
    notFound();
  }

  const profile = home?.profile ?? null;
  const announcement = profile?.face?.announcement;

  return (
    <>
      {announcement?.enabled && announcement.text ? <AnnouncementStrip text={announcement.text} /> : null}
      {profile ? <StoreHeader profile={profile} categories={categories ?? []} /> : null}

      <main className="product">
        <p className="crumbs">
          <a href="/shop">المتجر</a>
        </p>

        <ProductGallery images={product.images} name={product.nameAr} />

        <div className="product-info">
          {/* The English name is inside the heading, so it cannot render above the Arabic title. */}
          <h1>
            {product.nameAr}
            {product.nameEn ? <span className="product-name-en">{product.nameEn}</span> : null}
          </h1>

          {/* One price, once: the buy card prints it for the variant actually chosen. */}
          <ProductBuy product={product} />

          {/* Under the button, and gone when the shop has set no estimate. */}
          {profile ? <DeliveryLine profile={profile} /> : null}
        </div>

        {product.descriptionAr ? (
          <section className="product-description">
            <h2>الوصف</h2>
            <p>{product.descriptionAr}</p>
          </section>
        ) : null}
      </main>

      {profile ? <StoreFooter profile={profile} /> : null}
    </>
  );
}
