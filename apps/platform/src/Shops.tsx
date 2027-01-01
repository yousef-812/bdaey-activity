import { useEffect, useState } from 'react';
import { ApiError, api, type OpenedShop, type Tenant } from './api';

/**
 * The shops: what exists, what state each is in, and opening a new one.
 *
 * Opening a shop is the most consequential button in the platform - it creates a tenant, a
 * subdomain and the first owner's account, and the API hands back that owner's first password
 * exactly once - so the question names the shop, the host it will answer on and the person who
 * will be able to sign in, and nothing is sent until it is answered.
 */

const STATUS_WORDS: Record<string, string> = {
  active: 'active',
  read_only: 'read only',
  suspended: 'suspended',
};

const when = (iso: string) => new Date(iso).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });

export default function Shops({
  onOpenGrants,
  onOpenBilling,
}: {
  onOpenGrants: (tenantId: string) => void;
  onOpenBilling: (tenantId: string) => void;
}) {
  const [shops, setShops] = useState<Tenant[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [form, setForm] = useState({ name: '', subdomain: '', domain: 'bdaey.com', ownerEmail: '' });
  const [asking, setAsking] = useState(false);
  const [opened, setOpened] = useState<OpenedShop | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const host = form.subdomain.trim().toLowerCase().length > 0
    ? `${form.subdomain.trim().toLowerCase()}.${form.domain.trim().toLowerCase()}`
    : '';

  useEffect(() => {
    void (async () => {
      try {
        setShops(await api.tenants());
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the shops.');
      }
    })();
  }, []);

  /** The question is the last thing before the write: it names the shop, its host and its owner. */
  function ask() {
    setError(null);
    setNotice(null);

    if (form.name.trim().length === 0 || host === '' || form.ownerEmail.trim().length === 0) {
      setError('A name, a subdomain and the owner email are all needed.');
      return;
    }

    setAsking(true);
  }

  async function open() {
    setAsking(false);
    setBusy(true);
    setError(null);

    try {
      const result = await api.openShop({
        name: form.name.trim(),
        status: 'active',
        host,
        ownerEmail: form.ownerEmail.trim(),
      });
      setOpened(result);
      setShops(await api.tenants());
      setSelected(result.tenant.id);
      setCreating(false);
      setForm({ name: '', subdomain: '', domain: 'bdaey.com', ownerEmail: '' });
      setNotice(`${result.tenant.name} is open on ${result.tenant.domains.join(', ')}.`);
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not open the shop.');
    } finally {
      setBusy(false);
    }
  }

  const shop = shops.find((candidate) => candidate.id === selected) ?? null;

  return (
    <section>
      <div className="row">
        <h2>Shops</h2>
        <button type="button" onClick={() => setCreating(!creating)}>
          {creating ? 'Close' : 'Open a shop'}
        </button>
      </div>

      {creating ? (
        <div className="panel">
          <h3>Open a shop</h3>
          <label>
            Shop name
            <input value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
          </label>
          <label>
            Subdomain
            <span className="host-row">
              <input
                value={form.subdomain}
                onChange={(event) => setForm({ ...form, subdomain: event.target.value })}
                aria-label="Subdomain"
              />
              <span>.</span>
              <input
                value={form.domain}
                onChange={(event) => setForm({ ...form, domain: event.target.value })}
                aria-label="Domain"
              />
            </span>
          </label>
          <label>
            First owner&apos;s email
            <input
              type="email"
              value={form.ownerEmail}
              onChange={(event) => setForm({ ...form, ownerEmail: event.target.value })}
            />
          </label>
          <p className="muted">
            The shop answers on <strong>{host === '' ? 'the subdomain you type' : host}</strong>. The owner gets a
            temporary password here, once, and has to change it when they first sign in.
          </p>

          {asking ? (
            <div className="panel confirm">
              <p>
                Open <strong>{form.name.trim()}</strong> on <strong>{host}</strong>, with{' '}
                <strong>{form.ownerEmail.trim()}</strong> as its first owner? That creates the shop, the subdomain and
                that account, and the account can sign in as soon as you hand over the password.
              </p>
              <div className="row">
                <button type="button" disabled={busy} onClick={() => void open()}>
                  Yes, open it
                </button>
                <button type="button" onClick={() => setAsking(false)}>
                  Not yet
                </button>
              </div>
            </div>
          ) : (
            <button type="button" onClick={ask}>
              Open it
            </button>
          )}
        </div>
      ) : null}

      {opened === null ? null : (
        <div className="panel confirm">
          <h3>{opened.tenant.name} is open</h3>
          <p>
            Owner: <strong>{form.ownerEmail.trim() === '' ? 'the account you named' : 'the account you named'}</strong>.
            This password is shown once and cannot be read again:
          </p>
          <p>
            <code>{opened.owner.temporaryPassword}</code>
          </p>
          <p className="muted">
            Hand it over, and say that the first sign-in asks them to change it. If it is lost before then, the account
            needs a new reset link from this panel.
          </p>
          <button type="button" onClick={() => setOpened(null)}>
            I have written it down
          </button>
        </div>
      )}

      <table>
        <thead>
          <tr>
            <th>Shop</th>
            <th>State</th>
            <th>Answers on</th>
            <th>People</th>
            <th>Open since</th>
          </tr>
        </thead>
        <tbody>
          {shops.map((candidate) => (
            <tr
              key={candidate.id}
              className={candidate.id === selected ? 'on' : ''}
              onClick={() => setSelected(candidate.id)}
            >
              <td>{candidate.name}</td>
              <td>{STATUS_WORDS[candidate.status] ?? candidate.status}</td>
              <td>{candidate.domains.join(', ')}</td>
              <td>{candidate.userCount}</td>
              <td>{when(candidate.createdAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>

      {shop === null ? (
        <p className="muted">Choose a shop to see it.</p>
      ) : (
        <div className="panel">
          <h3>{shop.name}</h3>
          <p>
            {STATUS_WORDS[shop.status] ?? shop.status} · {shop.domains.join(', ')} · {shop.userCount} people
          </p>
          <div className="row">
            <div>
              <button type="button" onClick={() => onOpenBilling(shop.id)}>
                Its subscription and invoices
              </button>{' '}
              <button type="button" onClick={() => onOpenGrants(shop.id)}>
                Its grants and state
              </button>
            </div>
          </div>
        </div>
      )}

      {notice === null ? null : <p className="ok">{notice}</p>}
      {error === null ? null : <p className="bad">{error}</p>}
    </section>
  );
}
