import { useEffect, useState } from 'react';
import { ApiError, api, type Enquiry } from './api';

/**
 * The people who filled the signup form, so nobody reads the table by hand.
 *
 * A short list, newest first, with the phone number as the thing to act on: the shop is opened
 * from the Shops tab once the call has happened, so this screen only shows who is waiting and
 * what they asked for.
 */

const when = (iso: string) =>
  new Date(iso).toLocaleString('en-GB', {
    day: 'numeric',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
  });

export default function Enquiries() {
  const [enquiries, setEnquiries] = useState<Enquiry[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        setEnquiries(await api.enquiries());
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the enquiries.');
      }
    })();
  }, []);

  return (
    <section>
      <div className="row">
        <h2>Enquiries</h2>
        <p className="muted">People who asked us to call them. Opening their shop is the Shops tab.</p>
      </div>

      {error === null ? null : <p className="bad">{error}</p>}

      <table>
        <thead>
          <tr>
            <th>Shop</th>
            <th>Who</th>
            <th>Phone</th>
            <th>Coupon</th>
            <th>Asked</th>
            <th>State</th>
          </tr>
        </thead>
        <tbody>
          {enquiries.map((enquiry) => (
            <tr key={enquiry.id}>
              <td>{enquiry.shopName}</td>
              <td>{enquiry.ownerName}</td>
              <td>
                <a href={`tel:${enquiry.phone}`}>{enquiry.phone}</a>
              </td>
              <td>
                {enquiry.couponCode === null
                  ? 'none'
                  : `${enquiry.couponCode} (${enquiry.discountPercent ?? 0}%)`}
              </td>
              <td>{when(enquiry.createdAt)}</td>
              <td>{enquiry.status}</td>
            </tr>
          ))}
          {enquiries.length === 0 ? (
            <tr>
              <td colSpan={6}>Nobody has asked yet.</td>
            </tr>
          ) : null}
        </tbody>
      </table>
    </section>
  );
}
