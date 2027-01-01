'use client';

import { useState } from 'react';

/**
 * The signup form.
 *
 * Two calls, both to the API's public routes and both from here rather than from the page: the
 * coupon check asks the server what a code is worth before the person submits, and the
 * submission asks the server again when it stores the enquiry. Nothing about the discount is
 * decided in this file - the number on the screen always came back from the server, which is
 * the point of asking at all.
 */

type Coupon = { state: 'idle' | 'checking' | 'known' | 'refused'; discountPercent: number | null; message: string | null };

export default function JoinForm() {
  const [shopName, setShopName] = useState('');
  const [ownerName, setOwnerName] = useState('');
  const [phone, setPhone] = useState('');
  const [couponCode, setCouponCode] = useState('');
  const [coupon, setCoupon] = useState<Coupon>({ state: 'idle', discountPercent: null, message: null });
  const [sending, setSending] = useState(false);
  const [sent, setSent] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function checkCoupon() {
    const code = couponCode.trim();
    if (code.length === 0) {
      setCoupon({ state: 'idle', discountPercent: null, message: null });
      return;
    }

    setCoupon({ state: 'checking', discountPercent: null, message: null });

    try {
      const response = await fetch(`/api/public/coupons/check?code=${encodeURIComponent(code)}`, {
        headers: { Accept: 'application/json' },
      });
      const body = (await response.json()) as { discountPercent?: number; error?: string };

      if (response.ok && typeof body.discountPercent === 'number') {
        setCoupon({ state: 'known', discountPercent: body.discountPercent, message: null });
        return;
      }

      setCoupon({
        state: 'refused',
        discountPercent: null,
        message: body.error ?? 'الكود ده مش مظبوط.',
      });
    } catch {
      setCoupon({ state: 'refused', discountPercent: null, message: 'معرفناش نتأكد من الكود دلوقتي.' });
    }
  }

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    setSending(true);
    setError(null);
    setSent(null);

    try {
      const response = await fetch('/api/public/enquiries', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({
          shopName,
          ownerName,
          phone,
          couponCode: couponCode.trim().length > 0 ? couponCode.trim() : null,
        }),
      });

      const body = (await response.json()) as {
        message?: string;
        discountPercent?: number | null;
        error?: string;
      };

      if (!response.ok) {
        setError(body.error ?? 'مقدرناش نبعت الطلب. جرب تاني.');
        return;
      }

      setSent(body.message ?? 'شكرًا. هنكلمك قريب.');
      if (typeof body.discountPercent === 'number') {
        setCoupon({ state: 'known', discountPercent: body.discountPercent, message: null });
      }
    } catch {
      setError('مقدرناش نبعت الطلب. جرب تاني.');
    } finally {
      setSending(false);
    }
  }

  if (sent !== null) {
    return (
      <div className="panel" role="status">
        <p className="good">{sent}</p>
        {coupon.discountPercent === null ? null : (
          <p className="muted">الخصم اللي اتسجل: {coupon.discountPercent}% من أول شهر.</p>
        )}
      </div>
    );
  }

  return (
    <form onSubmit={submit}>
      <label>
        اسم المحل
        <input value={shopName} onChange={(event) => setShopName(event.target.value)} required />
      </label>
      <label>
        اسمك
        <input value={ownerName} onChange={(event) => setOwnerName(event.target.value)} required />
      </label>
      <label>
        رقم الموبايل
        <input
          inputMode="tel"
          placeholder="01012345678"
          value={phone}
          onChange={(event) => setPhone(event.target.value)}
          required
        />
      </label>
      <label>
        كود الخصم (لو معاك)
        <input
          value={couponCode}
          onChange={(event) => setCouponCode(event.target.value)}
          onBlur={checkCoupon}
          placeholder="ABCD-1234"
        />
      </label>

      {coupon.state === 'checking' ? <p className="muted">بنتأكد من الكود…</p> : null}
      {coupon.state === 'known' && coupon.discountPercent !== null ? (
        <p className="good">الكود بياخد {coupon.discountPercent}% من أول شهر.</p>
      ) : null}
      {coupon.state === 'refused' && coupon.message !== null ? <p className="bad">{coupon.message}</p> : null}

      <button type="submit" disabled={sending}>
        {sending ? 'بنبعت…' : 'ابعت'}
      </button>

      {error === null ? null : <p className="bad">{error}</p>}
    </form>
  );
}
