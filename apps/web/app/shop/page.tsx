import { fetchStore } from '@/lib/api';
import { CartCount } from '@/components/AnnouncementStrip';
import { AnnouncementStrip } from '@/components/AnnouncementStrip';
import {
  CategoryRow,
  EditorialBand,
  Hero,
  ProductRow,
  StoreFooter,
  TrustStrip,
} from '@/components/StoreSections';
import type { StoreCategory, StoreHome } from '@/lib/storefront';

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
  const face = home.profile.face;
  const announcement = face?.announcement;

  return (
    <>
      {announcement?.enabled && announcement.text ? <AnnouncementStrip text={announcement.text} /> : null}

      <header className="store-header">
        <a className="store-name" href="/shop">
          {home.profile.name}
        </a>
        <nav aria-label="روابط المتجر">
          <a href="/shop/all">الكل</a>
          {categories.slice(0, 3).map((category) => (
            <a key={category.id} href={`/shop?category=${category.slug}`}>
              {category.nameAr}
            </a>
          ))}
        </nav>
        <a className="cart-link" href="/shop/cart">
          السلة
          <CartCount />
        </a>
      </header>

      <main>
        {/* The shop's name is a link in the header, so the page needs its own heading. */}
        <h1 className="page-title">{home.profile.name}</h1>
        <Hero face={face} />
        <CategoryRow categories={categories} />

        {home.sections[0] ? <ProductRow section={home.sections[0]} showAllHref="/shop/all" /> : null}
        <EditorialBand face={face} />
        <TrustStrip face={face} />
        {home.sections[1] ? <ProductRow section={home.sections[1]} showAllHref="/shop/all" /> : null}
        {home.sections.slice(2).map((section, index) => (
          <ProductRow key={`${section.kind}-${index}`} section={section} showAllHref="/shop/all" />
        ))}
      </main>

      <StoreFooter profile={home.profile} />
    </>
  );
}
