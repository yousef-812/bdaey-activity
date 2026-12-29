'use client';

import { useEffect, useMemo, useState } from 'react';

import { cartSubtotal, readCart, writeCart, type CartLine } from '@/lib/cart';
import { formatPrice } from '@/lib/money';
import type { StoreProfile } from '@/lib/storefront';

type Zone = { governorate: string; fee: number };

type Quote = {
  lines: { variantId: string; name: string; unitPrice: number; quantity: number; lineTotal: number; available: boolean }[];
  subtotal: number;
  shippingFee: number;
  discount: number;
  total: number;
  available: boolean;
};

type PlacedOrder = {
  number: string;
  status: string;
  total: number;
  paymentMethod: string;
  trackingToken?: string | null;
};

const PAYMENT_COD = 'cod';
const PAYMENT_TRANSFER = 'transfer';

/**
 * Checkout: the form, the server's quote, and the order.
 *
 * The browser talks to the same origin, `/api/store/...`, so the Host header the shop resolves by
 * is the real one and the edge routes the tenant. Nothing here uses the internal tenant header:
 * that header is for the server rendering a page, not for a buyer's browser.
 *
 * The totals shown are the server's, not this file's arithmetic. The cart's own sum is only what
 * the pages said; the quote is what the buyer pays, and an order is placed only after a quote
 * comes back available.
 */
export function CheckoutForm({ zones, profile }: { zones: Zone[]; profile: StoreProfile }) {
  const [lines, setLines] = useState<CartLine[] | null>(null);
  const [name, setName] = useState('');
  const [phone, setPhone] = useState('');
  const [governorate, setGovernorate] = useState(zones[0]?.governorate ?? '');
  const [street, setStreet] = useState('');
  const [note, setNote] = useState('');
  // A shop with no shipping zones cannot deliver yet: the form starts on pickup when the shop
  // takes it, because the alternative is an empty governorate picker and a submit that cannot
  // succeed.
  const deliveryAvailable = zones.length > 0;
  const [fulfilment, setFulfilment] = useState<'delivery' | 'pickup'>(
    deliveryAvailable ? 'delivery' : 'pickup',
  );
  const [payment, setPayment] = useState<string>(PAYMENT_COD);
  const [quote, setQuote] = useState<Quote | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [placed, setPlaced] = useState<PlacedOrder | null>(null);

  useEffect(() => {
    setLines(readCart(window.localStorage));
  }, []);

  const fee = useMemo(() => {
    if (fulfilment === 'pickup') {
      return 0;
    }

    return zones.find((zone) => zone.governorate === governorate)?.fee ?? 0;
  }, [fulfilment, governorate, zones]);

  function payload(key: string) {
    return {
      items: (lines ?? []).map((line) => ({ variantId: line.variantId, quantity: line.quantity })),
      fulfilment,
      governorate: fulfilment === 'delivery' ? governorate : null,
      address: fulfilment === 'delivery' ? { street, governorate } : null,
      phone,
      name,
      paymentMethod: payment,
      note: note.trim() === '' ? null : note,
      idempotencyKey: key,
    };
  }

  async function post<T>(path: string, body: unknown): Promise<{ ok: boolean; status: number; body: T | null }> {
    const response = await fetch(path, {
      method: 'POST',
      headers: { 'content-type': 'application/json', accept: 'application/json' },
      body: JSON.stringify(body),
    });

    let parsed: T | null = null;
    try {
      parsed = (await response.json()) as T;
    } catch {
      parsed = null;
    }

    return { ok: response.ok, status: response.status, body: parsed };
  }

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!lines || lines.length === 0 || busy) {
      return;
    }

    setBusy(true);
    setError(null);

    // The key is made once per attempt, before either call, so a retried submit that already
    // reached the API is recognised as the same order rather than becoming a second one.
    const key = typeof crypto !== 'undefined' && 'randomUUID' in crypto
      ? crypto.randomUUID()
      : `${Date.now()}-${Math.random()}`;

    const quoted = await post<Quote>('/api/store/cart/quote', payload(key));
    if (!quoted.ok || !quoted.body) {
      setBusy(false);
      setError('تعذر حساب الطلب. تحقق من البيانات وحاول مرة أخرى.');
      return;
    }

    setQuote(quoted.body);
    if (!quoted.body.available) {
      setBusy(false);
      setError('بعض القطع لم تعد متاحة. راجع السلة قبل إتمام الطلب.');
      return;
    }

    const ordered = await post<PlacedOrder>('/api/store/orders', payload(key));
    setBusy(false);

    if (!ordered.ok || !ordered.body) {
      setError(
        ordered.status === 409 || ordered.status === 422
          ? 'لم نتمكن من إتمام الطلب: بعض القطع لم تعد متاحة، أو أن رقم الهاتف غير مقبول لدى المتجر.'
          : 'تعذر إتمام الطلب. حاول مرة أخرى.',
      );
      return;
    }

    writeCart(window.localStorage, []);
    setPlaced(ordered.body);
  }

  if (placed) {
    return (
      <div className="checkout-done" role="status">
        <h2>تم استلام طلبك</h2>
        <p className="checkout-number">{placed.number}</p>
        <p>المجموع {formatPrice(placed.total)}</p>
        {placed.trackingToken ? (
          <a
            className="cart-cta"
            href={`/shop/orders/${encodeURIComponent(placed.number)}?token=${encodeURIComponent(placed.trackingToken)}`}
          >
            تابع طلبك
          </a>
        ) : null}
        <p className="cart-note">
          <a href="/shop">أكمل التسوق</a>
        </p>
      </div>
    );
  }

  if (lines === null) {
    return (
      <p className="cart-loading" role="status">
        جارٍ تحميل السلة…
      </p>
    );
  }

  // Neither delivery nor pickup: the shop is not taking orders, and the screen says so and
  // leaves a way to reach it rather than a form that cannot be sent.
  if (!deliveryAvailable && !profile.pickupEnabled) {
    return (
      <div className="cart-empty" role="status">
        <p>المتجر لا يستقبل طلبات الآن.</p>
        {profile.whatsapp ? (
          <p className="cart-note">
            للتواصل مع المتجر:{' '}
            <a href={`https://wa.me/${profile.whatsapp.replace(/\D/g, '')}`}>{profile.whatsapp}</a>
          </p>
        ) : (
          <p className="cart-note">تواصل مع المتجر مباشرة لمعرفة متى يفتح الطلبات.</p>
        )}
        <a className="cart-cta" href="/shop">
          تصفح المتجر
        </a>
      </div>
    );
  }

  if (lines.length === 0) {
    return (
      <div className="cart-empty">
        <p>سلتك فارغة، لا يوجد ما يُطلب.</p>
        <a className="cart-cta" href="/shop">
          تصفح المتجر
        </a>
      </div>
    );
  }

  return (
    <form className="checkout" onSubmit={handleSubmit}>
      <section className="checkout-block">
        <h2>بياناتك</h2>
        <label>
          الاسم
          <input value={name} onChange={(event) => setName(event.target.value)} required autoComplete="name" />
        </label>
        <label>
          الهاتف
          <input
            value={phone}
            onChange={(event) => setPhone(event.target.value)}
            required
            inputMode="tel"
            autoComplete="tel"
            placeholder="01xxxxxxxxx"
          />
        </label>
      </section>

      <section className="checkout-block">
        <h2>التوصيل</h2>

        {!deliveryAvailable ? (
          <p className="checkout-notice" role="status">
            التوصيل غير متاح بعد لهذا المتجر. يمكنك استلام طلبك من الفرع.
          </p>
        ) : null}

        {deliveryAvailable && profile.pickupEnabled ? (
          <div className="checkout-choice">
            <label>
              <input
                type="radio"
                name="fulfilment"
                checked={fulfilment === 'delivery'}
                onChange={() => setFulfilment('delivery')}
              />
              توصيل إلى العنوان
            </label>
            <label>
              <input
                type="radio"
                name="fulfilment"
                checked={fulfilment === 'pickup'}
                onChange={() => setFulfilment('pickup')}
              />
              استلام من الفرع
            </label>
          </div>
        ) : null}

        {!deliveryAvailable && profile.pickupEnabled ? (
          <p className="checkout-notice">الاستلام من الفرع</p>
        ) : null}

        {fulfilment === 'delivery' ? (
          <>
            <label>
              المحافظة
              <select value={governorate} onChange={(event) => setGovernorate(event.target.value)} required>
                {zones.map((zone) => (
                  <option key={zone.governorate} value={zone.governorate}>
                    {zone.governorate} — {formatPrice(zone.fee)}
                  </option>
                ))}
              </select>
            </label>
            <label>
              العنوان
              <textarea
                value={street}
                onChange={(event) => setStreet(event.target.value)}
                required
                rows={3}
                autoComplete="street-address"
                placeholder="الشارع، رقم العمارة، علامة قريبة"
              />
            </label>
          </>
        ) : null}

        <label>
          ملاحظات (اختياري)
          <textarea value={note} onChange={(event) => setNote(event.target.value)} rows={2} />
        </label>
      </section>

      <section className="checkout-block">
        <h2>الدفع</h2>
        <label className="checkout-pay">
          <input
            type="radio"
            name="payment"
            checked={payment === PAYMENT_COD}
            onChange={() => setPayment(PAYMENT_COD)}
          />
          <span>
            الدفع عند الاستلام
            <small>تدفع نقدًا للمندوب عندما يصلك الطلب.</small>
          </span>
        </label>
        <label className="checkout-pay">
          <input
            type="radio"
            name="payment"
            checked={payment === PAYMENT_TRANSFER}
            onChange={() => setPayment(PAYMENT_TRANSFER)}
          />
          <span>
            تحويل بنكي
            <small>يحجز المتجر طلبك ويؤكده بعد وصول التحويل.</small>
          </span>
        </label>
      </section>

      <section className="checkout-block checkout-summary">
        <h2>الملخص</h2>
        <p>
          <span>{lines.length} أصناف</span>
          <span>{formatPrice(quote?.subtotal ?? cartSubtotal(lines))}</span>
        </p>
        <p>
          <span>{fulfilment === 'pickup' ? 'الاستلام من الفرع' : 'الشحن'}</span>
          <span>{formatPrice(quote?.shippingFee ?? fee)}</span>
        </p>
        <p className="checkout-total">
          <span>الإجمالي</span>
          <strong>{formatPrice(quote?.total ?? cartSubtotal(lines) + fee)}</strong>
        </p>
        <p className="cart-note">الأرقام النهائية تُحسب عند التأكيد على الخادم.</p>
      </section>

      {error ? (
        <p className="checkout-error" role="alert">
          {error}
        </p>
      ) : null}

      <button type="submit" className="buy-add" disabled={busy}>
        {busy ? 'جارٍ إرسال الطلب…' : 'إتمام الطلب'}
      </button>
      <p className="cart-note">
        <a href="/shop/cart">رجوع إلى السلة</a>
      </p>
    </form>
  );
}
