import { useEffect, useState } from 'react';
import { ApiError, api, type Invoice, type Service, type Subscription, type Tenant } from './api';

/**
 * A shop's money: what it is subscribed to, what that costs, when it next bills, and the invoices
 * the platform has issued it.
 *
 * Two things on this screen are read-only on purpose, and say so where they are shown:
 * the price comes from the service price list (the subscription has no price of its own, and the
 * API has no per-shop override), and the invoice's own state is the record of whether it is paid.
 * Changing the cycle or recording a payment both change money, so both ask first, in words that
 * name the shop and the amount.
 */

const CYCLES = ['monthly', 'yearly'];
const METHODS = ['bank_transfer', 'cash', 'wallet'];

type Ask =
  | { kind: 'cycle'; subscription: Subscription; cycle: string }
  | { kind: 'payment'; invoice: Invoice }
  | null;

function money(amount: number | null): string {
  return amount === null ? 'no price set' : `${amount.toFixed(2)} EGP`;
}

function day(iso: string | null): string {
  return iso === null ? '-' : iso.slice(0, 10);
}

export default function Billing({ initialTenantId }: { initialTenantId?: string } = {}) {
  const [tenants, setTenants] = useState<Tenant[]>([]);
  const [tenantId, setTenantId] = useState<string>('');
  const [services, setServices] = useState<Service[]>([]);
  const [subscriptions, setSubscriptions] = useState<Subscription[]>([]);
  const [invoices, setInvoices] = useState<Invoice[]>([]);
  const [draft, setDraft] = useState<Record<string, string>>({});
  const [ask, setAsk] = useState<Ask>(null);
  const [method, setMethod] = useState<string>('bank_transfer');
  const [reference, setReference] = useState<string>('');
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const [shops, catalogue] = await Promise.all([api.tenants(), api.services()]);
        setTenants(shops);
        setServices(catalogue);
        if (shops.length > 0) {
          setTenantId(shops.some((shop) => shop.id === initialTenantId) ? initialTenantId! : shops[0].id);
        }
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the shops.');
      }
    })();
  }, [initialTenantId]);

  useEffect(() => {
    if (tenantId === '') {
      return;
    }

    void (async () => {
      try {
        const [subs, bills] = await Promise.all([api.subscriptions(tenantId), api.invoices(tenantId)]);
        setSubscriptions(subs);
        setInvoices(bills);
        setDraft(Object.fromEntries(subs.map((sub) => [sub.serviceCode, sub.cycle])));
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the subscriptions.');
      }
    })();
  }, [tenantId]);

  const shop = tenants.find((tenant) => tenant.id === tenantId);

  function priceOf(serviceCode: string, cycle: string): number | null {
    const service = services.find((row) => row.code === serviceCode);
    if (service === undefined) {
      return null;
    }

    return cycle === 'yearly' ? service.yearlyPrice : service.monthlyPrice;
  }

  async function changeCycle(subscription: Subscription, cycle: string) {
    setError(null);
    setMessage(null);

    try {
      await api.saveSubscription(tenantId, subscription.serviceCode, {
        cycle,
        status: subscription.status,
        periodStart: subscription.periodStart,
        periodEnd: subscription.periodEnd,
      });
      const subs = await api.subscriptions(tenantId);
      setSubscriptions(subs);
      setDraft(Object.fromEntries(subs.map((sub) => [sub.serviceCode, sub.cycle])));
      setMessage(`${shop?.name ?? 'The shop'} now bills ${cycle}.`);
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not change the cycle.');
    } finally {
      setAsk(null);
    }
  }

  async function recordPayment(invoice: Invoice) {
    setError(null);
    setMessage(null);

    if (reference.trim() === '') {
      setError('A payment needs a reference: it is what makes it checkable.');
      return;
    }

    try {
      await api.payInvoice(invoice.id, { method, reference: reference.trim(), amount: invoice.total });
      setInvoices(await api.invoices(tenantId));
      setMessage(`Recorded ${money(invoice.total)} against invoice ${invoice.number}.`);
      setReference('');
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not record the payment.');
    } finally {
      setAsk(null);
    }
  }

  return (
    <section>
      <div className="row">
        <h2>Billing</h2>
        <label>
          Shop{' '}
          <select value={tenantId} onChange={(event) => setTenantId(event.target.value)}>
            {tenants.map((tenant) => (
              <option key={tenant.id} value={tenant.id}>
                {tenant.name}
              </option>
            ))}
          </select>
        </label>
      </div>

      {error !== null && <p className="bad">{error}</p>}
      {message !== null && <p className="ok">{message}</p>}

      <div className="panel">
        <h3>Subscription</h3>
        {subscriptions.length === 0 && <p className="muted">This shop has no subscription recorded.</p>}
        {subscriptions.length > 0 && (
          <table>
            <thead>
              <tr>
                <th>Service</th>
                <th>Cycle</th>
                <th>State</th>
                <th>This period</th>
                <th>Next bill</th>
                <th>Price</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {subscriptions.map((sub) => (
                <tr key={sub.id}>
                  <td>{sub.serviceCode}</td>
                  <td>
                    <select
                      aria-label={`Cycle for ${sub.serviceCode}`}
                      value={draft[sub.serviceCode] ?? sub.cycle}
                      onChange={(event) =>
                        setDraft({ ...draft, [sub.serviceCode]: event.target.value })
                      }
                    >
                      {CYCLES.map((cycle) => (
                        <option key={cycle} value={cycle}>
                          {cycle}
                        </option>
                      ))}
                    </select>
                  </td>
                  <td>{sub.status}</td>
                  <td>
                    {day(sub.periodStart)} to {day(sub.periodEnd)}
                  </td>
                  <td>{day(sub.periodEnd)}</td>
                  <td>{money(priceOf(sub.serviceCode, draft[sub.serviceCode] ?? sub.cycle))}</td>
                  <td>
                    {(draft[sub.serviceCode] ?? sub.cycle) !== sub.cycle && (
                      <button
                        type="button"
                        onClick={() => setAsk({ kind: 'cycle', subscription: sub, cycle: draft[sub.serviceCode] })}
                      >
                        Change
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="muted">
          The price is the one on the service price list for the cycle, not a price on this shop.
          There is no per-shop price override.
        </p>
      </div>

      {ask?.kind === 'cycle' && (
        <div className="panel confirm">
          <p>
            Change {shop?.name ?? 'this shop'}'s {ask.subscription.serviceCode} subscription from{' '}
            {ask.subscription.cycle} to {ask.cycle}? The next bill on {day(ask.subscription.periodEnd)} will be{' '}
            {money(priceOf(ask.subscription.serviceCode, ask.cycle))}.
          </p>
          <button type="button" onClick={() => void changeCycle(ask.subscription, ask.cycle)}>
            Yes, change it
          </button>{' '}
          <button type="button" onClick={() => setAsk(null)}>
            Cancel
          </button>
        </div>
      )}

      {ask?.kind === 'payment' && (
        <div className="panel confirm">
          <p>
            Record a payment of {money(ask.invoice.total)} for {shop?.name ?? 'this shop'}, invoice{' '}
            {ask.invoice.number}?
          </p>
          <label>
            Method{' '}
            <select aria-label="Payment method" value={method} onChange={(event) => setMethod(event.target.value)}>
              {METHODS.map((option) => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
          </label>{' '}
          <label>
            Reference{' '}
            <input value={reference} onChange={(event) => setReference(event.target.value)} />
          </label>
          <p>
            <button type="button" onClick={() => void recordPayment(ask.invoice)}>
              Yes, record it
            </button>{' '}
            <button type="button" onClick={() => setAsk(null)}>
              Cancel
            </button>
          </p>
        </div>
      )}

      <div className="panel">
        <h3>Invoices</h3>
        {invoices.length === 0 && <p className="muted">No invoices issued to this shop yet.</p>}
        {invoices.length > 0 && (
          <table>
            <thead>
              <tr>
                <th>Number</th>
                <th>Total</th>
                <th>Due</th>
                <th>State</th>
                <th>Paid</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {invoices.map((invoice) => (
                <tr key={invoice.id}>
                  <td>{invoice.number}</td>
                  <td>{money(invoice.total)}</td>
                  <td>{day(invoice.dueAt)}</td>
                  <td className={invoice.status === 'paid' ? 'ok' : undefined}>
                    {invoice.status === 'open' ? 'unpaid' : invoice.status}
                  </td>
                  <td>{day(invoice.paidAt)}</td>
                  <td>
                    {invoice.status === 'open' && (
                      <button type="button" onClick={() => setAsk({ kind: 'payment', invoice })}>
                        Record payment
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </section>
  );
}
