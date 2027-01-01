import './store-face.css';

import type { StoreFace } from './useStoreFace';

/**
 * The shop's face: what the customer reads, and what delivery costs.
 *
 * The payment instructions are the field that makes a wallet or InstaPay order possible at all:
 * without them the customer is told to pay and not told where. Everything on this screen is a
 * field the API already has, and the two things it cannot do - delete a zone, list a zone that is
 * switched off - are said on the screen rather than left for the owner to discover.
 */

export function StoreFaceBar({ s }: { s: StoreFace }) {
  return (
    <>
      <span className="builder-status">{s.notice}</span>
      <button type="button" className={s.dirty ? 'save' : ''} disabled={s.busy} onClick={() => void s.saveProfile()}>
        حفظ
      </button>
    </>
  );
}

export function StoreFaceBody({ s }: { s: StoreFace }) {
  return (
    <div className="face-body">
      <section className="face-profile">
        <h2>المتجر</h2>

        <label>
          الاسم
          <input value={s.valueOf('name')} onChange={(event) => s.edit('name', event.target.value)} />
        </label>

        <label>
          واتساب
          <input
            value={s.valueOf('whatsapp') ?? ''}
            placeholder="01xxxxxxxxx"
            onChange={(event) => s.edit('whatsapp', event.target.value)}
          />
        </label>

        <label>
          تعليمات الدفع
          <textarea
            rows={4}
            value={s.valueOf('paymentInstructions') ?? ''}
            placeholder="مثال: حوّل على 01012345678 (فودافون كاش) وابعت صورة التحويل على واتساب."
            onChange={(event) => s.edit('paymentInstructions', event.target.value)}
          />
        </label>
        <p className="builder-note">
          السطر ده هو اللي العميل بيقراه قبل ما يحوّل. من غيره الطلب بالتحويل أو المحفظة بيقف.
        </p>

        <label>
          سياسة الاسترجاع
          <textarea
            rows={3}
            value={s.valueOf('returnPolicy') ?? ''}
            onChange={(event) => s.edit('returnPolicy', event.target.value)}
          />
        </label>

        <label className="face-check">
          <input
            type="checkbox"
            checked={s.valueOf('pickupEnabled')}
            onChange={(event) => s.edit('pickupEnabled', event.target.checked)}
          />
          استلام من الفرع متاح
        </label>

        {s.notice ? <p className={s.failed ? 'face-notice is-error' : 'face-notice'}>{s.notice}</p> : null}
      </section>

      <section className="face-zones">
        <h2>الشحن</h2>
        {s.zones.length === 0 ? (
          <p className="builder-note">مفيش محافظات متسجلة: الطلبات للتوصيل مش هتلاقي سعر شحن.</p>
        ) : (
          <table className="face-zones-table">
            <thead>
              <tr>
                <th>المحافظة</th>
                <th>الشحن</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {s.zones.map((zone) => (
                <tr key={zone.governorate}>
                  <td>{zone.governorate}</td>
                  <td>
                    <input
                      type="number"
                      min={0}
                      value={s.fees[zone.governorate] ?? String(zone.fee)}
                      onChange={(event) => s.setFee(zone.governorate, event.target.value)}
                    />
                  </td>
                  <td className="face-zone-actions">
                    <button type="button" disabled={s.busy} onClick={() => void s.saveFee(zone.governorate)}>
                      حفظ
                    </button>
                    <button type="button" className="danger" disabled={s.busy} onClick={() => void s.switchOff(zone.governorate)}>
                      إيقاف
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="builder-note">
          القائمة دي المحافظات الشغالة بس، والـ API مالوش حذف: «إيقاف» بيخفي المحافظة من هنا، وترجّعها
          بتكتب اسمها تاني بنفس السعر.
        </p>

        <div className="face-new-zone">
          <h3>أضف محافظة</h3>
          <input
            placeholder="المحافظة"
            value={s.newZone.governorate}
            onChange={(event) => s.setNewZone({ ...s.newZone, governorate: event.target.value })}
          />
          <input
            type="number"
            min={0}
            placeholder="الشحن"
            value={s.newZone.fee}
            onChange={(event) => s.setNewZone({ ...s.newZone, fee: event.target.value })}
          />
          <button type="button" disabled={s.busy} onClick={() => void s.addZone()}>
            إضافة
          </button>
        </div>
      </section>
    </div>
  );
}
