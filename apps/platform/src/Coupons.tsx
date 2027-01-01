import { useEffect, useState } from 'react';
import { ApiError, api, type Coupon } from './api';

/**
 * Coupons: the codes handed out for a percentage off the first month.
 *
 * Issuing one is a small form, and the server has the last word: a percentage outside 1 to 100,
 * a last day in the past, or a code that already exists comes back as a sentence, and the
 * sentence is what the screen shows. The list is what tells an administrator whether a code
 * they handed out is still worth anything: how many of its uses are gone, and whether its last
 * day has passed.
 */

const STATE_WORDS: Record<string, string> = {
  active: 'active',
  used_up: 'used up',
  expired: 'expired',
};

const day = (value: string) =>
  new Date(`${value}T00:00:00`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });

/** The date input's own format, a month out, so the form opens on something sensible. */
function defaultExpiry(): string {
  const date = new Date();
  date.setDate(date.getDate() + 30);
  return date.toISOString().slice(0, 10);
}

export default function Coupons() {
  const [coupons, setCoupons] = useState<Coupon[]>([]);
  const [form, setForm] = useState({
    code: '',
    discountPercent: '10',
    maxUses: '1',
    expiresOn: defaultExpiry(),
    note: '',
  });
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    void (async () => {
      try {
        setCoupons(await api.coupons());
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the coupons.');
      }
    })();
  }, []);

  async function issue() {
    setBusy(true);
    setError(null);
    setNotice(null);

    try {
      const issued = await api.issueCoupon({
        code: form.code.trim().length > 0 ? form.code.trim() : undefined,
        discountPercent: Number(form.discountPercent),
        maxUses: Number(form.maxUses),
        expiresOn: form.expiresOn,
        note: form.note.trim().length > 0 ? form.note.trim() : undefined,
      });

      setCoupons(await api.coupons());
      setNotice(`${issued.code} is issued: ${issued.discountPercent}% off, ${issued.maxUses} use${issued.maxUses === 1 ? '' : 's'}, until ${day(issued.expiresOn)}.`);
      setForm({ ...form, code: '', note: '' });
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not issue the coupon.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <section>
      <div className="row">
        <h2>Coupons</h2>
      </div>

      <div className="panel">
        <h3>Issue a coupon</h3>
        <label>
          Code
          <input
            value={form.code}
            placeholder="Leave it empty and we make one"
            onChange={(event) => setForm({ ...form, code: event.target.value })}
          />
        </label>
        <label>
          Discount, percent
          <input
            type="number"
            min={1}
            max={100}
            value={form.discountPercent}
            onChange={(event) => setForm({ ...form, discountPercent: event.target.value })}
          />
        </label>
        <label>
          How many times it can be used
          <input
            type="number"
            min={1}
            value={form.maxUses}
            onChange={(event) => setForm({ ...form, maxUses: event.target.value })}
          />
        </label>
        <label>
          Last day it works
          <input
            type="date"
            value={form.expiresOn}
            onChange={(event) => setForm({ ...form, expiresOn: event.target.value })}
          />
        </label>
        <label>
          Note
          <input
            value={form.note}
            placeholder="Who it is for, if anyone"
            onChange={(event) => setForm({ ...form, note: event.target.value })}
          />
        </label>
        <button type="button" disabled={busy} onClick={issue}>
          Issue it
        </button>
        {error === null ? null : <p className="bad">{error}</p>}
        {notice === null ? null : <p className="muted">{notice}</p>}
      </div>

      <table>
        <thead>
          <tr>
            <th>Code</th>
            <th>Discount</th>
            <th>Used</th>
            <th>Last day</th>
            <th>State</th>
            <th>Note</th>
          </tr>
        </thead>
        <tbody>
          {coupons.map((coupon) => (
            <tr key={coupon.code}>
              <td>
                <code>{coupon.code}</code>
              </td>
              <td>{coupon.discountPercent}%</td>
              <td>
                {coupon.usedCount} of {coupon.maxUses}
              </td>
              <td>{day(coupon.expiresOn)}</td>
              <td>{STATE_WORDS[coupon.state] ?? coupon.state}</td>
              <td>{coupon.note ?? ''}</td>
            </tr>
          ))}
          {coupons.length === 0 ? (
            <tr>
              <td colSpan={6}>No coupons yet.</td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </section>
  );
}
