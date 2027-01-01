import { useEffect, useState } from 'react';
import { ApiError, api, type Grant, type Tenant, type Terms } from './api';
import { monthInWords } from './month';

/** The services the panel can grant, in the order a shop meets them. */
const CODES = ['base', 'storefront', 'branches', 'facebook'];

/** What the branch grant means: the allowance, against the branches the terms include free. */
const INCLUDED_BRANCHES = 2;

function price(terms: Terms | null, code: string): string {
  if (terms === null) {
    return 'the price on the terms';
  }

  if (code === 'branches') {
    return `${terms.extraBranchMonthlyPrice.toFixed(2)} EGP a month each`;
  }

  if (code === 'facebook') {
    return `${terms.facebookMonthlyPrice.toFixed(2)} EGP a month`;
  }

  if (code === 'base') {
    return `${terms.baseMonthlyPrice.toFixed(2)} EGP a month`;
  }

  return 'the price on the terms';
}

function stateWords(grant: Grant): string {
  if (grant.state === null) {
    return 'never granted';
  }

  return grant.state === 'granted' ? 'granted' : 'revoked';
}

export default function Grants({ initialTenantId }: { initialTenantId?: string } = {}) {
  const [tenants, setTenants] = useState<Tenant[]>([]);
  const [tenantId, setTenantId] = useState<string>('');
  const [grants, setGrants] = useState<Grant[]>([]);
  const [quantities, setQuantities] = useState<Record<string, string>>({});
  const [terms, setTerms] = useState<Terms | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const [list, current] = await Promise.all([
          api.tenants(),
          // The prices a grant will bill at come from the terms in force, so the question before
          // a grant can name the money. If they cannot be read, the question still names the
          // grant and says the price is on the terms.
          api.currentTerms().catch(() => null),
        ]);
        setTerms(current);
        setTenants(list);
        if (list.length > 0) {
          // The shop picked on the shops tab wins; otherwise the first one.
          setTenantId(list.some((tenant) => tenant.id === initialTenantId) ? initialTenantId! : list[0].id);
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
        const rows = await api.grants(tenantId);
        setGrants(rows);
        setQuantities(
          Object.fromEntries(rows.map((row) => [row.code, row.quantity === null ? '' : String(row.quantity)])),
        );
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the grants.');
      }
    })();
  }, [tenantId]);

  async function changeState(next: string) {
    setError(null);
    setMessage(null);

    const shop = tenants.find((tenant) => tenant.id === tenantId)?.name ?? 'this shop';

    // The select fires on change, and a state change takes effect on the shop's very next
    // request: a mis-click would close a shop to its staff with nothing in this panel to undo
    // it but the opposite click. So say what will happen, in the shop's own terms, first.
    const consequence =
      next === 'suspended'
        ? `Suspend ${shop}? From its next request, every visitor to its storefront gets the server's bare 403 "Forbidden" page - no shop, no products, no checkout - and its staff cannot sign in at all. Nothing is deleted, and nothing but setting it back to active undoes this.`
        : next === 'read_only'
          ? `Put ${shop} in read only? Its staff keep signing in and reading everything they have, and every write they attempt is refused from their next request.`
          : `Set ${shop} back to active? It works normally again from its next request.`;

    if (!window.confirm(consequence)) {
      return;
    }

    try {
      await api.updateTenant(tenantId, { status: next });
      setTenants(await api.tenants());
      setMessage(`State: ${next}.`);
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not change the state.');
    }
  }

  /** The question a grant or a revocation asks, in the shop's own terms, with the money in it. */
  function askGrant(code: string, enabled: boolean): string {
    const shop = tenants.find((tenant) => tenant.id === tenantId)?.name ?? 'this shop';
    const name = grants.find((row) => row.code === code)?.name ?? code;
    const quantity = quantities[code];

    if (code === 'branches') {
      const allowed = quantity === undefined || quantity === '' ? null : Number(quantity);
      return enabled
        ? `Let ${shop} have ${allowed === null ? 'extra branches' : `${allowed} branches`}? ${INCLUDED_BRANCHES} are included and free; it is billed ${price(terms, 'branches')} for each branch it actually opens beyond those ${INCLUDED_BRANCHES}, from the next invoice. Permission alone bills nothing.`
        : `Take the branch permission away from ${shop}? It keeps the ${INCLUDED_BRANCHES} included branches; any branch beyond them stops working at its next request, and the invoices stop billing for them from the next month.`;
    }

    if (enabled) {
      return `Turn on ${name} for ${shop}? It bills ${price(terms, code)}, starting with the next invoice.`;
    }

    return `Turn off ${name} for ${shop}? It stops working at the shop's next request, and the next invoice no longer bills for it.`;
  }

  async function save(code: string, enabled: boolean) {
    setError(null);
    setMessage(null);

    // A grant changes access and, for branches and Facebook, what the shop is billed. So it asks
    // first, naming the shop, the grant and the money.
    if (!window.confirm(askGrant(code, enabled))) {
      return;
    }

    const quantity = quantities[code];
    const body: { enabled: boolean; quota?: string; quantity?: number } = { enabled };

    if (quantity !== undefined && quantity !== '') {
      body.quantity = Number(quantity);
      body.quota = JSON.stringify({ branches: Number(quantity) });
    }

    try {
      await api.setGrant(tenantId, code, body);
      setGrants(await api.grants(tenantId));
      setMessage(
        enabled
          ? `${code}: granted${body.quantity === undefined ? '' : ` for ${body.quantity}`}.`
          : `${code}: revoked. The shop loses it at its next request.`,
      );
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not save that grant.');
    }
  }

  // The shop's current state drives the suspension panel: a suspended shop offers the way back,
  // an active one offers the way in.
  const state = tenants.find((tenant) => tenant.id === tenantId)?.status ?? 'active';

  return (
    <section>
      <h2>Grants</h2>

      <label>
        Shop
        <select value={tenantId} onChange={(event) => setTenantId(event.target.value)}>
          {tenants.map((tenant) => (
            <option key={tenant.id} value={tenant.id}>
              {tenant.name} ({tenant.status})
            </option>
          ))}
        </select>
      </label>

      <label>
        State
        <select
          value={state === 'suspended' || state === 'closed' ? 'suspended' : state}
          onChange={(event) => void changeState(event.target.value)}
        >
          <option value="active">active - the shop works</option>
          <option value="read_only">read only - it reads, it cannot write</option>
        </select>
      </label>
      <p>
        Read only is the state for a shop that is behind on its bill: it signs in and sees
        everything it has, and nothing it writes is accepted. Suspending closes the shop to
        everyone; it is separate, below, because of what it does to the shop&apos;s customers.
      </p>

      <div className="panel">
        <h3>Suspension</h3>
        {state === 'suspended' || state === 'closed' ? (
          <>
            <p>
              This shop is <strong>{state === 'closed' ? 'closed' : 'suspended'}</strong>. Every request to its host is
              refused before anything runs: a visitor sees the server&apos;s bare 403 page, not the shop, and its staff
              cannot sign in. Its data is untouched.
            </p>
            <button type="button" onClick={() => void changeState('active')}>
              Set it back to active
            </button>
          </>
        ) : (
          <>
            <p>
              Suspending is for a shop that is gone or has to be stopped now, not one that owes money - that is read
              only above.
            </p>
            <button type="button" onClick={() => void changeState('suspended')}>
              Suspend this shop
            </button>
          </>
        )}
      </div>

      <table>
        <thead>
          <tr>
            <th>Service</th>
            <th>State</th>
            <th>Branches allowed</th>
            <th>Cycle paid to</th>
            <th>Access stops</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {CODES.map((code) => {
            const grant = grants.find((row) => row.code === code);
            if (grant === undefined) {
              return null;
            }

            return (
              <tr key={code}>
                <td>{grant.name}</td>
                <td>{stateWords(grant)}</td>
                <td>
                  <input
                    type="number"
                    min="0"
                    value={quantities[code] ?? ''}
                    onChange={(event) => setQuantities({ ...quantities, [code]: event.target.value })}
                    aria-label={`How many ${code}`}
                  />
                </td>
                <td>{grant.periodEnd === null ? '—' : monthInWords(grant.periodEnd)}</td>
                <td>{grant.expiresAt === null ? '—' : new Date(grant.expiresAt).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' })}</td>
                <td>
                  <button type="button" onClick={() => void save(code, true)}>
                    Grant
                  </button>
                  <button type="button" onClick={() => void save(code, false)}>
                    Revoke
                  </button>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>

      <p className="muted">
        A grant writes the platform&apos;s record and the row the modules check, together. Leaving the number empty keeps
        what the shop already has, so granting a service again never takes branches away from it.
      </p>

      <p className="muted">
        Branches: {INCLUDED_BRANCHES} are included in the base subscription. The number here is how many the shop may
        have; the invoice bills the branches it actually opens beyond {INCLUDED_BRANCHES}, not the ones it is allowed.
      </p>

      <p className="muted">
        Access stops on the date in that column, and it is not set here: the invoice cycle sets it, as the period the
        shop paid to plus the grace days on the terms. To move it, change what the shop is billed for, or the terms.
      </p>

      {message === null ? null : <p className="ok">{message}</p>}
      {error === null ? null : <p className="bad">{error}</p>}
    </section>
  );
}
