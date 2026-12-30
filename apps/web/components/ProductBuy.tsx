'use client';

import { useEffect, useMemo, useRef, useState } from 'react';

import { addLine, cartCount, MAX_LINE_QUANTITY, readCart, writeCart } from '@/lib/cart';
import { formatPrice } from '@/lib/money';
import { variantFor, type StoreProductDetail } from '@/lib/storefront';

/**
 * The part of a product page a buyer touches: the options, the quantity, and the two ways to buy.
 *
 * It is the only client component on the page. The product itself is rendered on the server
 * from the storefront API, so the page has a price and a description before any script runs,
 * which is what makes it usable on a phone with a slow connection.
 *
 * When the buy area scrolls out of view a bar follows the page with the same state, so the
 * button and the bar can never disagree about what is selected.
 */
export function ProductBuy({ product }: { product: StoreProductDetail }) {
  const [chosen, setChosen] = useState<string[]>(() =>
    product.options.map((option) => option.values[0] ?? ''),
  );
  const [quantity, setQuantity] = useState(1);
  const [added, setAdded] = useState<number | null>(null);
  const [stuck, setStuck] = useState(false);
  const buyAreaRef = useRef<HTMLDivElement | null>(null);

  const variant = useMemo(
    () => variantFor(product.variants, product.options, chosen),
    [product.variants, product.options, chosen],
  );

  const price = variant?.price ?? product.variants[0]?.price ?? 0;
  const compareAt = variant?.compareAtPrice ?? null;
  const buyable = variant !== undefined && variant.available;

  useEffect(() => {
    const element = buyAreaRef.current;
    if (!element || typeof IntersectionObserver === 'undefined') {
      return;
    }

    const observer = new IntersectionObserver(
      (entries) => setStuck(!entries[0]?.isIntersecting),
      { threshold: 0 },
    );
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  function choose(index: number, value: string) {
    setChosen((current) => current.map((existing, at) => (at === index ? value : existing)));
    setAdded(null);
  }

  function putInCart() {
    if (!variant || !variant.available) {
      return false;
    }

    const storage = typeof window === 'undefined' ? null : window.localStorage;
    const next = addLine(readCart(storage), {
      variantId: variant.id,
      productId: product.id,
      slug: product.slug,
      name: product.nameAr,
      variantLabel: variant.values.join(' / '),
      unitPrice: variant.price,
      quantity,
      imageUrl: product.images[0] ?? null,
    });

    writeCart(storage, next);
    setAdded(cartCount(next));
    return true;
  }

  function handleAdd() {
    putInCart();
  }

  function handleBuyNow() {
    if (putInCart()) {
      window.location.assign('/shop/checkout');
    }
  }

  const variantLabel = variant ? variant.values.join(' / ') : null;

  return (
    <>
      <div className="buy" ref={buyAreaRef}>
        <p className="buy-price">
          <strong>{formatPrice(price)}</strong>
          {compareAt !== null && compareAt > price ? (
            <span className="buy-compare">{formatPrice(compareAt)}</span>
          ) : null}
        </p>

        {product.options.map((option, index) => (
          <fieldset className="buy-option" key={option.name}>
            <legend>{option.name}</legend>
            <div className="buy-values">
              {option.values.map((value) => (
                <button
                  key={value}
                  type="button"
                  className={chosen[index] === value ? 'chip chip-on' : 'chip'}
                  aria-pressed={chosen[index] === value}
                  onClick={() => choose(index, value)}
                >
                  {value}
                </button>
              ))}
            </div>
          </fieldset>
        ))}

        <div className="buy-actions">
          <div className="buy-quantity">
            <button
              type="button"
              onClick={() => setQuantity((current) => Math.max(1, current - 1))}
              aria-label="أقل"
              disabled={quantity <= 1}
            >
              −
            </button>
            <span aria-live="polite" aria-label="الكمية">
              {quantity}
            </span>
            <button
              type="button"
              onClick={() => setQuantity((current) => Math.min(MAX_LINE_QUANTITY, current + 1))}
              aria-label="أكثر"
              disabled={quantity >= MAX_LINE_QUANTITY}
            >
              +
            </button>
          </div>

          <button type="button" className="buy-add" onClick={handleAdd} disabled={!buyable}>
            {buyable ? 'أضف إلى السلة' : 'غير متوفر'}
          </button>

          <button type="button" className="buy-now" onClick={handleBuyNow} disabled={!buyable}>
            اشترِ الآن
          </button>
        </div>

        {added !== null ? (
          <p className="buy-added" role="status">
            أضيف إلى السلة. في سلتك {added} قطعة.
          </p>
        ) : null}
      </div>

      {stuck ? (
        <div className="buy-stuck" role="region" aria-label="الشراء">
          <div className="buy-stuck-text">
            <span className="buy-stuck-name">{product.nameAr}</span>
            <span className="buy-stuck-meta">
              {variantLabel ? `${variantLabel} · ` : null}
              {quantity} · {formatPrice(price)}
            </span>
          </div>
          <button type="button" className="buy-stuck-add" onClick={handleAdd} disabled={!buyable}>
            {buyable ? 'أضف إلى السلة' : 'غير متوفر'}
          </button>
        </div>
      ) : null}
    </>
  );
}
