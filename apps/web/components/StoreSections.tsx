import { formatPrice } from '@/lib/money';
import type { StoreCategory, StoreFace, StoreProduct, StoreProfile, StoreSection } from '@/lib/storefront';

/**
 * The shop's sections. Each one renders only when the shop has something for it to render, so a
 * shop that has set nothing still gets a page rather than a page full of empty frames.
 */

export function Hero({ face }: { face?: StoreFace }) {
  const hero = face?.hero;
  if (!hero || (!hero.imageKey && !hero.line)) {
    return null;
  }

  return (
    <section className="hero">
      {hero.imageKey ? <img src={`/images/${hero.imageKey}`} alt="" /> : null}
      {hero.line ? <p className="hero-line">{hero.line}</p> : null}
      {hero.buttonLabel && hero.buttonHref ? (
        <a className="hero-button" href={hero.buttonHref}>
          {hero.buttonLabel}
        </a>
      ) : null}
    </section>
  );
}

export function CategoryRow({ categories }: { categories: StoreCategory[] }) {
  if (categories.length === 0) {
    return null;
  }

  return (
    <nav className="category-row" aria-label="الأقسام">
      {categories.slice(0, 4).map((category) => (
        <a key={category.id} href={`/shop?category=${category.slug}`}>
          {category.nameAr}
        </a>
      ))}
    </nav>
  );
}

export function ProductRow({ section }: { section: StoreSection }) {
  if (section.products.length === 0) {
    return null;
  }

  return (
    <section className="product-row">
      {section.title ? <h2>{section.title}</h2> : null}
      <ul>
        {section.products.slice(0, 4).map((product) => (
          <li key={product.id}>
            <a href={`/shop/${product.slug}`}>
              {product.imageUrl ? (
                <img src={product.imageUrl} alt={product.nameAr} width={480} height={600} loading="lazy" />
              ) : null}
              {product.nameAr}
            </a>
            <span>{formatPrice(product.price)}</span>
            {product.available ? null : <span>غير متوفر</span>}
          </li>
        ))}
      </ul>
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
      {editorial.imageKey ? <img src={`/images/${editorial.imageKey}`} alt="" /> : null}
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
      {profile.returnPolicy ? <p>{profile.returnPolicy}</p> : null}
      {profile.paymentInstructions ? <p>{profile.paymentInstructions}</p> : null}
    </footer>
  );
}

export function DeliveryLine({ profile }: { profile: StoreProfile }) {
  const estimate = profile.face?.delivery?.estimate;
  return estimate ? <p className="delivery-line">{estimate}</p> : null;
}
