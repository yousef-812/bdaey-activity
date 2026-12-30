import { CartCount } from '@/components/AnnouncementStrip';
import { formatPrice } from '@/lib/money';
import type { StoreCategory, StoreFace, StoreProduct, StoreProfile, StoreSection } from '@/lib/storefront';

/**
 * The shop's sections. Each one renders only when the shop has something for it to render, so a
 * shop that has set nothing still gets a page rather than a page full of empty frames.
 */

/**
 * The frame every shop page wears: the shop's name, the way into the catalogue, and the cart.
 * The home page and a product page use this one component, so the two cannot drift apart.
 */
export function StoreHeader({
  profile,
  categories,
}: {
  profile: StoreProfile;
  categories: StoreCategory[];
}) {
  return (
    <header className="store-header">
      <a className="store-name" href="/shop">
        {profile.name}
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
  );
}

export function Hero({ face, fallbackImageUrl }: { face?: StoreFace; fallbackImageUrl?: string | null }) {
  const hero = face?.hero;
  // The shop's own banner is made to carry text on it. A product photograph standing in is not,
  // so it sits beside the words at a wide width and above them on a phone, never under them.
  const banner = hero?.imageUrl ?? null;
  const fallback = banner ? null : (fallbackImageUrl ?? null);
  const picture = banner ?? fallback;
  if (!hero || (!picture && !hero.line)) {
    return null;
  }

  const kind = banner ? 'hero hero-with-banner' : fallback ? 'hero hero-with-fallback' : 'hero';

  return (
    <section className={kind}>
      {picture ? <img src={picture} alt="" /> : null}
      <div className="hero-copy">
        {hero.line ? <p className="hero-line">{hero.line}</p> : null}
        {hero.buttonLabel && hero.buttonHref ? (
          <a className="hero-button" href={hero.buttonHref}>
            {hero.buttonLabel}
          </a>
        ) : null}
      </div>
    </section>
  );
}

export function CategoryRow({ categories }: { categories: StoreCategory[] }) {
  const shown = categories.filter((category) => !category.parentId).slice(0, 6);

  if (shown.length === 0) {
    return null;
  }

  return (
    <nav className="category-row" aria-label="الأقسام">
      {shown.map((category) => (
        <a key={category.id} className="category-tile" href={`/shop?category=${category.slug}`}>
          <span className="category-tile-media">
            {category.imageUrl ? (
              <img src={category.imageUrl} alt="" width={320} height={400} loading="lazy" />
            ) : (
              <span className="category-tile-empty" aria-hidden="true" />
            )}
          </span>
          <span className="category-tile-name">{category.nameAr}</span>
        </a>
      ))}
    </nav>
  );
}

export function ProductRow({
  section,
  limit = 4,
  showAllHref,
}: {
  section: StoreSection;
  /** How many the row shows before it offers the rest. The listing page passes its own count. */
  limit?: number;
  /** Where "شوف الكل" goes. A row that shows everything has no link. */
  showAllHref?: string;
}) {
  if (section.products.length === 0) {
    return null;
  }

  const shown = section.products.slice(0, limit);

  return (
    <section className="product-row">
      {section.title ? <h2>{section.title}</h2> : null}
      <ul>
        {shown.map((product) => (
          <li key={product.id}>
            <a className="card" href={`/shop/${product.slug}`}>
              <span className="card-media">
                {product.imageUrl ? (
                  <img src={product.imageUrl} alt={product.nameAr} width={480} height={600} loading="lazy" />
                ) : (
                  <span className="card-media-empty" aria-hidden="true" />
                )}
                {product.available ? null : <span className="card-badge">نفد</span>}
              </span>
              <span className="card-name">{product.nameAr}</span>
              <span className="card-price">{formatPrice(product.price)}</span>
            </a>
          </li>
        ))}
      </ul>
      {showAllHref && section.products.length > shown.length ? (
        <a className="row-more" href={showAllHref}>
          شوف الكل
        </a>
      ) : null}
    </section>
  );
}

export function EditorialBand({ face }: { face?: StoreFace }) {
  const editorial = face?.editorial;
  if (!editorial || (!editorial.heading && !editorial.body)) {
    return null;
  }

  return (
    <section className="editorial">
      {editorial.imageUrl ? <img src={editorial.imageUrl} alt="" /> : null}
      <div>
        {editorial.heading ? <h2>{editorial.heading}</h2> : null}
        {editorial.body ? <p>{editorial.body}</p> : null}
      </div>
    </section>
  );
}

export function TrustStrip({ face }: { face?: StoreFace }) {
  const lines = face?.trust?.lines ?? [];
  if (lines.length === 0) {
    return null;
  }

  return (
    <ul className="trust-strip">
      {lines.map((line) => (
        <li key={line}>{line}</li>
      ))}
    </ul>
  );
}

export function StoreFooter({ profile }: { profile: StoreProfile }) {
  const face = profile.face;
  const instagram = face?.social?.instagram;
  const hasSomething = profile.whatsapp || instagram || profile.returnPolicy || profile.paymentInstructions;

  if (!hasSomething) {
    return null;
  }

  return (
    <footer className="store-footer">
      <div className="footer-columns">
        {profile.whatsapp || instagram ? (
          <div className="footer-column">
            <h2>تواصل</h2>
            {profile.whatsapp ? (
              <p>
                <a href={`https://wa.me/${profile.whatsapp.replace(/[^0-9]/g, '')}`}>واتساب</a>
              </p>
            ) : null}
            {instagram ? (
              <p>
                <a href={`https://instagram.com/${instagram}`}>إنستجرام</a>
              </p>
            ) : null}
          </div>
        ) : null}

        {profile.returnPolicy ? (
          <div className="footer-column">
            <h2>الاسترجاع</h2>
            <p>{profile.returnPolicy}</p>
          </div>
        ) : null}

        {profile.paymentInstructions ? (
          <div className="footer-column">
            <h2>الدفع</h2>
            <p>{profile.paymentInstructions}</p>
          </div>
        ) : null}
      </div>

      <p className="footer-name">{profile.name}</p>
    </footer>
  );
}

export function DeliveryLine({ profile }: { profile: StoreProfile }) {
  const estimate = profile.face?.delivery?.estimate;
  return estimate ? <p className="delivery-line">{estimate}</p> : null;
}
