import { CartView } from '@/components/CartView';

/**
 * The cart screen.
 *
 * The page itself is a server component with no data of its own: the cart is the buyer's, in
 * their browser, so the whole screen is the client view below it.
 */
export default function CartPage() {
  return (
    <main className="cart-page">
      <p className="crumbs">
        <a href="/shop">المتجر</a>
      </p>
      <h1>السلة</h1>
      <CartView />
    </main>
  );
}
