import './orders.css';

import {
  METHOD_LABELS,
  ORDER_STATUSES,
  PAYMENT_LABELS,
  STATUS_LABELS,
  STEP_LABELS,
  addressLines,
  nextSteps,
  type Orders,
} from './useOrders';

/**
 * The orders screen: the list the shop works from, and one order opened to be acted on.
 *
 * The actions are the API's own moves and nothing else, so the screen cannot offer a step the
 * server would refuse for being out of order. Marking an order paid asks first: it is the money
 * action, and the answer the API gives when the order is already paid - a 409 - is shown as the
 * server worded it rather than swallowed.
 */

const money = (value: number) => `${value.toFixed(2)} ج.م`;

const when = (iso: string) => new Date(iso).toLocaleString('ar-EG', { dateStyle: 'short', timeStyle: 'short' });

export function OrdersBar({ o }: { o: Orders }) {
  return (
    <>
      <div className="builder-group">
        <button type="button" className={o.filter === null ? 'on' : ''} onClick={() => o.setFilter(null)}>
          الكل
        </button>
        {ORDER_STATUSES.map((status) => (
          <button
            key={status}
            type="button"
            className={o.filter === status ? 'on' : ''}
            onClick={() => o.setFilter(status)}
          >
            {STATUS_LABELS[status]}
          </button>
        ))}
      </div>
      <span className="builder-status">{o.notice}</span>
      <button type="button" onClick={() => void o.reload()}>
        تحديث
      </button>
    </>
  );
}

export function OrdersBody({ o }: { o: Orders }) {
  const detail = o.detail;
  const steps = detail ? nextSteps(detail.status) : [];
  const canMarkPaid = detail !== null && detail.paymentStatus === 'unpaid' && detail.status !== 'cancelled';

  return (
    <div className="orders-body">
      <section className="orders-list">
        {o.orders.length === 0 ? (
          <p className="orders-empty">{o.filter ? 'لا توجد طلبات بالحالة دي.' : 'لا توجد طلبات بعد.'}</p>
        ) : (
          <table className="orders-table">
            <thead>
              <tr>
                <th>رقم الطلب</th>
                <th>العميل</th>
                <th>التاريخ</th>
                <th>الإجمالي</th>
                <th>الطلب</th>
                <th>الدفع</th>
              </tr>
            </thead>
            <tbody>
              {o.orders.map((order) => (
                <tr
                  key={order.id}
                  className={order.id === o.openId ? 'on' : ''}
                  onClick={() => void o.open(order.id)}
                >
                  <td>{order.number}</td>
                  <td>{order.customerName ?? order.phone}</td>
                  <td>{when(order.createdAt)}</td>
                  <td>{money(order.total)}</td>
                  <td>{STATUS_LABELS[order.status] ?? order.status}</td>
                  <td className={order.paymentStatus === 'paid' ? 'paid' : 'unpaid'}>
                    {PAYMENT_LABELS[order.paymentStatus] ?? order.paymentStatus}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <aside className="orders-detail">
        {detail === null ? (
          <p>اختر طلباً من القائمة.</p>
        ) : (
          <>
            <h2>طلب {detail.number}</h2>
            <p className="orders-meta">
              {STATUS_LABELS[detail.status] ?? detail.status} ·{' '}
              {PAYMENT_LABELS[detail.paymentStatus] ?? detail.paymentStatus} ·{' '}
              {METHOD_LABELS[detail.paymentMethod] ?? detail.paymentMethod}
            </p>
            <p className="orders-meta">
              {detail.customerName ?? 'بدون اسم'} · {detail.phone} · {when(detail.createdAt)}
            </p>
            {detail.paymentStatus === 'unpaid' && detail.expiresAt ? (
              <p className="builder-note">
                الطلب غير المدفوع ينتهي في {when(detail.expiresAt)}: بعد كده يرجع المخزون للرف.
              </p>
            ) : null}

            <table className="orders-lines">
              <thead>
                <tr>
                  <th>الصنف</th>
                  <th>الكمية</th>
                  <th>السعر</th>
                  <th>الإجمالي</th>
                </tr>
              </thead>
              <tbody>
                {detail.items.map((item) => (
                  <tr key={item.variantId}>
                    <td>{item.name}</td>
                    <td>{item.quantity}</td>
                    <td>{money(item.unitPrice)}</td>
                    <td>{money(item.lineTotal)}</td>
                  </tr>
                ))}
              </tbody>
            </table>

            <dl className="orders-totals">
              <dt>المنتجات</dt>
              <dd>{money(detail.subtotal)}</dd>
              <dt>الشحن</dt>
              <dd>{money(detail.shippingFee)}</dd>
              <dt>الخصم</dt>
              <dd>{money(detail.discount)}</dd>
              <dt>الإجمالي</dt>
              <dd>{money(detail.total)}</dd>
            </dl>

            {addressLines(detail.address).length > 0 ? (
              <div className="orders-address">
                <h3>العنوان</h3>
                <ul>
                  {addressLines(detail.address).map((line) => (
                    <li key={line}>{line}</li>
                  ))}
                </ul>
              </div>
            ) : (
              <p className="builder-note">لا يوجد عنوان محفوظ: الطلب استلام من الفرع.</p>
            )}

            <div className="builder-group orders-actions">
              {steps.map((step) => (
                <button
                  key={step}
                  type="button"
                  className={step === 'cancel' || step === 'return' ? 'danger' : ''}
                  disabled={o.busy !== null}
                  onClick={() => void o.move(detail.id, step)}
                >
                  {STEP_LABELS[step] ?? step}
                </button>
              ))}
              {canMarkPaid ? (
                <button
                  type="button"
                  className="save"
                  disabled={o.busy !== null}
                  onClick={() => o.askPaid(detail.id)}
                >
                  تسجيل الدفع
                </button>
              ) : null}
            </div>

            {o.asking === detail.id ? (
              <div className="orders-confirm" role="alertdialog" aria-label="تأكيد الدفع">
                <p>
                  تأكيد إن العميل دفع {money(detail.total)}؟ التسجيل هنا لا يمكن الرجوع فيه من الشاشة،
                  والطلب المدفوع لا ينتهي تلقائياً.
                </p>
                <div className="builder-group">
                  <button type="button" className="save" onClick={() => void o.confirmPaid()}>
                    أيوه، ادفع
                  </button>
                  <button type="button" onClick={o.cancelPaid}>
                    رجوع
                  </button>
                </div>
              </div>
            ) : null}

            {o.notice ? (
              <p className={o.failed ? 'orders-notice is-error' : 'orders-notice'}>{o.notice}</p>
            ) : null}

            {detail.events.length > 0 ? (
              <ul className="orders-events">
                {detail.events.map((event, index) => (
                  <li key={`${event.kind}-${index}`}>
                    {event.kind} · {when(event.createdAt)}
                    {event.note ? ` · ${event.note}` : ''}
                  </li>
                ))}
              </ul>
            ) : null}
          </>
        )}
      </aside>
    </div>
  );
}
