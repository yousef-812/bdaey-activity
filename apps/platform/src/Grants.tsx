import { useEffect, useState } from 'react';
import { ApiError, api, type Grant, type Tenant } from './api';
import { monthInWords } from './month';

/** The services the panel can grant, in the order a shop meets them. */
const CODES = ['base', 'storefront', 'branches', 'facebook'];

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
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const list = await api.tenants();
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
        ? `Suspend ${shop}? Its staff are refused on their next request: they cannot sign in, and the storefront refuses every visitor. Nothing here undoes that but setting the shop back to active.`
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

  async function save(code: string, enabled: boolean) {
    setError(null);
    setMessage(null);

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
          value={tenants.find((tenant) => tenant.id === tenantId)?.status ?? ''}
          onChange={(event) => void changeState(event.target.value)}
        >
          <option value="active">active - the shop works</option>
          <option value="read_only">read only - it reads, it cannot write</option>
          <option value="suspended">suspended - closed to everyone</option>
        </select>
      </label>
      <p>
        Read only is the state for a shop that is behind on its bill: it signs in and sees
        everything it has, and nothing it writes is accepted. Suspended closes the shop to
        everyone, and is for a shop that is gone rather than one that owes money.
      </p>

      <table>
        <thead>
          <tr>
            <th>Service</th>
            <th>State</th>
            <th>How many</th>
            <th>Paid to</th>
            <th>Stops</th>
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

      {message === null ? null : <p className="ok">{message}</p>}
      {error === null ? null : <p className="bad">{error}</p>}
    </section>
  );
}
