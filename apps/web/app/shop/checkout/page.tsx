import { CheckoutForm } from '@/components/CheckoutForm';
import { fetchStore } from '@/lib/api';
import type { StoreProfile } from '@/lib/storefront';

export const dynamic = 'force-dynamic';

type Zone = { governorate: string; fee: number };

/**
 * Checkout.
 *
 * The shop's own facts - its name, whether it takes pickup, and what delivery costs to each
 * governorate - are read on the server, so the form arrives with real choices in it. The cart
 * itself is the buyer's, in their browser, so the form below is where it is read and sent.
 */
export default async function CheckoutPage() {
  const [home, zones] = await Promise.all([
    fetchStore<{ profile: StoreProfile }>('/api/store/home', 0),
    fetchStore<Zone[]>('/api/store/zones', 0),
  ]);

  const profile: StoreProfile = home?.profile ?? {
    name: 'المتجر',
    pickupEnabled: false,
  };

  return (
    <main className="checkout-page">
      <p className="crumbs">
        <a href="/shop">المتجر</a>
      </p>
      <h1>إتمام الطلب</h1>
      <CheckoutForm zones={zones ?? []} profile={profile} />
    </main>
  );
}
