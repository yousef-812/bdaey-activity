import { fetchStore } from '@/lib/api';
import { formatPrice } from '@/lib/money';

export const dynamic = 'force-dynamic';

type Profile = {
  name: string;
  whatsapp?: string;
  pickupEnabled: boolean;
  paymentInstructions?: string;
};

type Product = {
  id: string;
  slug: string;
  nameAr: string;
  nameEn?: string;
  price: number;
  available: boolean;
  imageUrl?: string;
};

type Home = {
  profile: Profile;
  sections: { kind: string; title?: string; products: Product[] }[];
};

/**
 * The shop, rendered on the server for the host the visitor asked for. Everything here comes
 * from the storefront API, which answers with storefront types only: there is no cost and no
 * stock count in anything this page can receive.
 */
export default async function ShopPage() {
  const home = await fetchStore<Home>('/api/store/home');

  if (!home) {
    return (
      <main>
        <h1>المتجر غير متاح</h1>
      </main>
    );
  }

  return (
    <main>
      <h1>{home.profile.name}</h1>
      {home.profile.pickupEnabled ? <p>الاستلام من الفرع متاح</p> : null}
      {home.sections.map((section, index) => (
        <section key={`${section.kind}-${index}`}>
          {section.title ? <h2>{section.title}</h2> : null}
          <ul>
            {section.products.map((product) => (
              <li key={product.id}>
                <a href={`/shop/${product.slug}`}>{product.nameAr}</a>
                <span>{formatPrice(product.price)}</span>
                {product.available ? null : <span>غير متوفر</span>}
              </li>
            ))}
          </ul>
        </section>
      ))}
    </main>
  );
}
