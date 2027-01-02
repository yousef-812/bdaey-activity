'use client';

import { useEffect, useMemo, useState } from 'react';

import {
  cartCount,
  cartSubtotal,
  readCart,
  removeLine,
  setQuantity,
  writeCart,
  type CartLine,
} from '@/lib/cart';
import { unavailableVariantIds, type VariantAvailability } from '@/lib/availability';
import { formatPrice } from '@/lib/money';

/**
 * The cart, as the buyer holds it.
 *
 * It lives in their storage and nowhere else: there is no cart table and no server session, so
 * this screen reads what their own browser kept and writes it back when they change something.
 * The subtotal here is the sum of the prices the pages showed; what they actually pay is the
 * server's quote at checkout, which is why nothing on this screen claims to be the total.
 */
export function CartView() {
  // null means "not read yet". The cart is in storage, which only exists in the browser, so the
  // first render cannot know it; showing the empty state first would flash "your cart is empty"
  // at someone who has three things in it.
  const [lines, setLines] = useState<CartLine[] | null>(null);
  // What the shop still has, per product, as the storefront API answers it. A cart can be days
  // old, so the cart is not evidence that anything in it can still be bought.
  const [products, setProducts] = useState<Record<string, VariantAvailability | null>>({});

  useEffect(() => {
    const stored = readCart(window.localStorage);
    setLines(stored);
  }, []);

  useEffect(() => {
    if (lines === null || lines.length === 0) {
      return;
    }

    let cancelled = false;
    const slugs = Array.from(new Set(lines.map((line) => line.slug)));

    for (const slug of slugs) {
      fetch(`/api/store/products/${encodeURIComponent(slug)}`, { headers: { accept: 'application/json' } })
        .then((response) => (response.ok ? response.json() : null))
        .then((product: { variants?: { id: string; available: boolean }[] } | null) => {
          if (cancelled || !product?.variants) {
            return;
          }

          setProducts((current) => ({ ...current, [slug]: product as VariantAvailability }));
        })
        .catch(() => {
          // A shop that cannot answer is not a shop that has run out: leave the line as it is and
          // let the checkout refuse, rather than blocking a buyer on a failed request.
        });
    }

    return () => {
      cancelled = true;
    };
  }, [lines]);

  const unavailable = useMemo(
    () => unavailableVariantIds(lines ?? [], products),
    [lines, products],
  );
  const anyUnavailable = unavailable.length > 0;

  function apply(next: CartLine[]) {
    setLines(next);
    writeCart(window.localStorage, next);
  }

  if (lines === null) {
    return (
      <p className="cart-loading" role="status">
        جارٍ تحميل السلة…
      </p>
    );
  }

  if (lines.length === 0) {
    return (
      <div className="cart-empty">
        <p>سلتك فارغة.</p>
        <a className="cart-cta" href="/shop">
          تصفح المتجر
        </a>
      </div>
    );
  }

  return (
    <div className="cart">
      <ul className="cart-lines">
        {lines.map((line) => (
          <li className="cart-line" key={line.variantId}>
            {line.imageUrl ? (
              <img className="cart-thumb" src={line.imageUrl} alt="" width={72} height={72} />
            ) : null}

            <div className="cart-line-body">
              {unavailable.includes(line.variantId) ? (
                <p className="cart-line-out" role="status">
                  لم يعد متاحًا
                </p>
              ) : null}
              <a className="cart-line-name" href={`/shop/${line.slug}`}>
                {line.name}
              </a>
              {line.variantLabel ? <p className="cart-line-variant">{line.variantLabel}</p> : null}
              <p className="cart-line-price">{formatPrice(line.unitPrice)}</p>

              <div className="cart-line-actions">
                <div className="cart-stepper">
                  <button
                    type="button"
                    aria-label={`أقل من ${line.name}`}
                    onClick={() => apply(setQuantity(lines, line.variantId, line.quantity - 1))}
                  >
                    −
                  </button>
                  <span aria-live="polite">{line.quantity}</span>
                  <button
                    type="button"
                    aria-label={`أكثر من ${line.name}`}
                    onClick={() => apply(setQuantity(lines, line.variantId, line.quantity + 1))}
                  >
                    +
                  </button>
                </div>

                <button
                  type="button"
                  className="cart-remove"
                  aria-label={`احذف ${line.name}`}
                  onClick={() => apply(removeLine(lines, line.variantId))}
                >
                  احذف
                </button>
              </div>
            </div>
          </li>
        ))}
      </ul>

      <div className="cart-summary">
        <p>
          <span>المجموع الفرعي</span>
          <strong>{formatPrice(cartSubtotal(lines))}</strong>
        </p>
        <p className="cart-line-count">{cartCount(lines)} قطعة في السلة</p>
        <p className="cart-note">الشحن يُحسب في الخطوة التالية.</p>
        {/* The way on to checkout. Without it the cart offered only "continue shopping",
            so a buyer could fill a cart and had no button that took them to the order. */}
        <a className="cart-cta" href="/shop/checkout">
          إتمام الطلب
        </a>
        <a className="cart-cta cart-cta-secondary" href="/shop">
          أكمل التسوق
        </a>
      </div>
    </div>
  );
}
