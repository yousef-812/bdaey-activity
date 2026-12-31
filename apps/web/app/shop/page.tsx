import { fetchStore } from '@/lib/api';
import { AnnouncementStrip } from '@/components/AnnouncementStrip';
import {
  CategoryRow,
  EditorialBand,
  Hero,
  ProductRow,
  StoreFooter,
  StoreHeader,
  TrustStrip,
} from '@/components/StoreSections';
import type { StoreCategory, StoreHome } from '@/lib/storefront';
import { PageTree } from '@/components/PageTree';
import { loadPageTree } from '@/components/PageTreeData';

export const dynamic = 'force-dynamic';

/**
 * The shop, rendered on the server for the host the visitor asked for. Everything here comes
 * from the storefront API, which answers with storefront types only: there is no cost and no
 * stock count in anything this page can receive.
 *
 * The page is a sequence of sections, and each one renders only when the shop has something for
 * it: a shop that has set nothing yet still gets a shop, not a page of empty frames.
 */
export default async function ShopPage() {
  const home = await fetchStore<StoreHome>('/api/store/home');

  if (!home) {
    return (
      <main>
        <h1>المتجر غير متاح</h1>
      </main>
    );
  }

  const categories = (await fetchStore<StoreCategory[]>('/api/store/categories')) ?? [];
  // When the shop has built its page, the tree decides the arrangement and the sections
  // below are the fallback for a shop that has not.
  const built = await loadPageTree(categories);
  const face = home.profile.face;
  const announcement = face?.announcement;

  return (
    <>
      {announcement?.enabled && announcement.text ? <AnnouncementStrip text={announcement.text} /> : null}

      <StoreHeader profile={home.profile} categories={categories} />

      <main>
        {/* The shop's name is a link in the header, so the page needs its own heading. */}
        <h1 className="page-title">{home.profile.name}</h1>
        {/* Until the shop sends a banner of its own, the newest product's photograph fills the
            band, cropped wide, so the hero is never an empty strip of text. */}
        {built ? (
          <PageTree roots={built.roots} products={built.products} categories={categories} />
        ) : (
          <>
            <Hero face={face} fallbackImageUrl={home.sections[0]?.products[0]?.imageUrl ?? null} />
            <CategoryRow categories={categories} />

            {home.sections[0] ? <ProductRow section={home.sections[0]} showAllHref="/shop/all" /> : null}
            <EditorialBand face={face} />
            <TrustStrip face={face} />
            {home.sections[1] ? <ProductRow section={home.sections[1]} showAllHref="/shop/all" /> : null}
            {home.sections.slice(2).map((section, index) => (
              <ProductRow key={`${section.kind}-${index}`} section={section} showAllHref="/shop/all" />
            ))}
          </>
        )}
      </main>

      <StoreFooter profile={home.profile} />
    </>
  );
}
