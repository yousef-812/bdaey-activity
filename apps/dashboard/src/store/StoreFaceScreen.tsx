import './store-face.css';

import { PALETTE_TOKENS, type StoreFace } from './useStoreFace';

/**
 * The shop's face: its logo and colours, the blocks a customer reads on the home page, what the
 * customer is told when paying, and what delivery costs to each governorate.
 *
 * The payment instructions are the field that makes a wallet or InstaPay order possible at all:
 * without them the customer is told to pay and not told where. Everything on this screen is a
 * field the API already has. The colours are the owner's pick and the API refuses a pair that
 * would not read, so a refusal is shown with the server's own sentence rather than corrected.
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
  const blocks = s.blockOf();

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

        <div className="face-upload">
          <h3>اللوجو</h3>
          <input
            type="file"
            accept="image/*"
            aria-label="رفع اللوجو"
            onChange={(event) => {
              const file = event.target.files?.[0];
              if (file) {
                void s.upload(file, 'logo');
              }
            }}
          />
          <p className="builder-note">
            {s.valueOf('name') !== '' && s.profile?.logoKey ? `اللوجو المحفوظ: ${s.profile.logoKey}` : 'مفيش لوجو محفوظ.'}
            {' '}الرفع بيرجّع مفتاح، والحفظ هو اللي بيثبته.
          </p>
        </div>

        {s.notice ? <p className={s.failed ? 'face-notice is-error' : 'face-notice'}>{s.notice}</p> : null}
      </section>

      <section className="face-colours">
        <h2>الألوان</h2>
        {PALETTE_TOKENS.map(({ token, label }) => (
          <label key={token} className="face-colour">
            {label}
            <input
              type="color"
              aria-label={label}
              value={s.colourOf(token)}
              onChange={(event) => s.editColour(token, event.target.value)}
            />
            <code>{s.colourOf(token)}</code>
          </label>
        ))}
        <p className="builder-note">
          لون نص الزرار مش بيتختار: بيتحسب من اللون الأساسي علشان يبان. لو لونين مش مقروئين مع بعض،
          الحفظ بيترفض وجاي معاه الجملة اللي بتقول إيه المشكلة.
        </p>
      </section>

      <section className="face-blocks">
        <h2>بلوكات الصفحة</h2>

        <div className="face-block">
          <h3>الشريط اللي فوق</h3>
          <label>
            النص
            <input
              value={blocks.announcement.text ?? ''}
              onChange={(event) =>
                s.editBlock((current) => ({
                  ...current,
                  announcement: { text: event.target.value, enabled: current.announcement.enabled },
                }))
              }
            />
          </label>
          <label className="face-check">
            <input
              type="checkbox"
              checked={blocks.announcement.enabled}
              onChange={(event) =>
                s.editBlock((current) => ({
                  ...current,
                  announcement: { ...current.announcement, enabled: event.target.checked },
                }))
              }
            />
            ظاهر للعميل
          </label>
        </div>

        <div className="face-block">
          <h3>الهيرو</h3>
          <label>
            السطر
            <input
              value={blocks.hero.line ?? ''}
              onChange={(event) =>
                s.editBlock((current) => ({ ...current, hero: { ...current.hero, line: event.target.value } }))
              }
            />
          </label>
          <label>
            نص الزرار
            <input
              value={blocks.hero.buttonLabel ?? ''}
              onChange={(event) =>
                s.editBlock((current) => ({ ...current, hero: { ...current.hero, buttonLabel: event.target.value } }))
              }
            />
          </label>
          <label>
            الزرار يودّي على
            <input
              value={blocks.hero.buttonHref ?? ''}
              placeholder="/shop"
              onChange={(event) =>
                s.editBlock((current) => ({ ...current, hero: { ...current.hero, buttonHref: event.target.value } }))
              }
            />
          </label>
          <input
            type="file"
            accept="image/*"
            aria-label="رفع صورة الهيرو"
            onChange={(event) => {
              const file = event.target.files?.[0];
              if (file) {
                void s.upload(file, 'hero');
              }
            }}
          />
        </div>

        <div className="face-block">
          <h3>بلوك الحكاية</h3>
          <label>
            العنوان
            <input
              value={blocks.editorial.heading ?? ''}
              onChange={(event) =>
                s.editBlock((current) => ({
                  ...current,
                  editorial: { ...current.editorial, heading: event.target.value },
                }))
              }
            />
          </label>
          <label>
            النص
            <textarea
              rows={3}
              value={blocks.editorial.body ?? ''}
              onChange={(event) =>
                s.editBlock((current) => ({ ...current, editorial: { ...current.editorial, body: event.target.value } }))
              }
            />
          </label>
          <input
            type="file"
            accept="image/*"
            aria-label="رفع صورة الحكاية"
            onChange={(event) => {
              const file = event.target.files?.[0];
              if (file) {
                void s.upload(file, 'editorial');
              }
            }}
          />
        </div>

        <div className="face-block">
          <h3>وعود الشحن والاستبدال</h3>
          {[0, 1, 2, 3].map((index) => (
            <input
              key={index}
              aria-label={`وعد ${index + 1}`}
              placeholder={`وعد ${index + 1}`}
              value={blocks.trust.lines[index] ?? ''}
              onChange={(event) =>
                s.editBlock((current) => {
                  const lines = [...current.trust.lines];
                  while (lines.length < 4) {
                    lines.push('');
                  }
                  lines[index] = event.target.value;
                  return { ...current, trust: { lines: lines.filter((line) => line.trim() !== '') } };
                })
              }
            />
          ))}
          <p className="builder-note">٤ سطور كتير: كل واحد ٦٠ حرف.</p>
        </div>

        <div className="face-block">
          <h3>إنستجرام والسطر بتاع التوصيل</h3>
          <label>
            إنستجرام
            <input
              value={blocks.social.instagram ?? ''}
              onChange={(event) =>
                s.editBlock((current) => ({ ...current, social: { instagram: event.target.value } }))
              }
            />
          </label>
          <label>
            سطر التوصيل
            <input
              value={blocks.delivery.estimate ?? ''}
              placeholder="مثال: التوصيل ٢-٣ أيام"
              onChange={(event) =>
                s.editBlock((current) => ({ ...current, delivery: { estimate: event.target.value } }))
              }
            />
          </label>
        </div>

        <button type="button" disabled={s.busy} onClick={() => void s.saveFace()}>
          حفظ الوجه
        </button>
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
                <th>الحالة</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {s.zones.map((zone) => (
                <tr key={zone.id} className={zone.isActive ? undefined : 'is-off'}>
                  <td>{zone.governorate}</td>
                  <td>
                    <input
                      type="number"
                      min={0}
                      value={s.fees[zone.governorate] ?? String(zone.fee)}
                      onChange={(event) => s.setFee(zone.governorate, event.target.value)}
                    />
                  </td>
                  <td>{zone.isActive ? 'شغالة' : 'مقفولة'}</td>
                  <td className="face-zone-actions">
                    <button type="button" disabled={s.busy} onClick={() => void s.saveFee(zone.governorate)}>
                      حفظ
                    </button>
                    {zone.isActive ? (
                      <button
                        type="button"
                        className="danger"
                        disabled={s.busy}
                        onClick={() => void s.switchOff(zone.governorate)}
                      >
                        إيقاف
                      </button>
                    ) : (
                      <button type="button" disabled={s.busy} onClick={() => void s.restore(zone.governorate)}>
                        رجّعها
                      </button>
                    )}
                    <button type="button" className="danger" disabled={s.busy} onClick={() => void s.deleteZone(zone)}>
                      حذف
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="builder-note">
          القائمة دي كل المحافظات، المقفولة كمان. «إيقاف» بيخفيها من العميل وبيسيبها هنا؛ «حذف» بيمسحها
          خالص لما تكون مش بتوصلها تاني.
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
