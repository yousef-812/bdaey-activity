import { useEffect, useState } from 'react';
import { ApiError, api, type PendingDeletion } from './api';

/**
 * Shops that asked to leave.
 *
 * Nothing here deletes anything, and nothing deletes automatically: the list is a reminder of
 * who is waiting for a call, with the state the shop is in, because a suspended shop asking to
 * leave is a different conversation from a healthy one.
 */

const when = (iso: string) =>
  new Date(iso).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

export default function Leaving() {
  const [pending, setPending] = useState<PendingDeletion[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        setPending(await api.deletionRequests());
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the pending deletions.');
      }
    })();
  }, []);

  return (
    <section>
      <div className="row">
        <h2>Leaving</h2>
        <p className="muted">
          Shops that asked to be deleted. Nothing is deleted automatically: call them, then close the shop from
          the Shops tab when it is agreed.
        </p>
      </div>

      {error === null ? null : <p className="bad">{error}</p>}

      <table>
        <thead>
          <tr>
            <th>Shop</th>
            <th>State</th>
            <th>Why</th>
            <th>Asked</th>
          </tr>
        </thead>
        <tbody>
          {pending.map((request) => (
            <tr key={request.id}>
              <td>{request.tenantName}</td>
              <td>{request.tenantStatus}</td>
              <td>{request.reason ?? '—'}</td>
              <td>{when(request.createdAt)}</td>
            </tr>
          ))}
          {pending.length === 0 ? (
            <tr>
              <td colSpan={4}>Nobody has asked to leave.</td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </section>
  );
}
