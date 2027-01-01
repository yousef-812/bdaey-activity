import './leaving.css';

import type { Leaving } from './useLeaving';

/**
 * The leaving screen: take what the shop owns, or tell us it wants to go.
 *
 * Nothing on this screen deletes anything. The download is the shop's own data as a file; the
 * request is a note to us that somebody should call, and the screen says so in as many words.
 */

const when = (iso: string) => new Date(iso).toLocaleDateString('ar-EG');

export function LeavingBar({ l }: { l: Leaving }) {
  return (
    <>
      <div className="builder-group">
        <a className="leaving-download" href={l.exportUrl} download>
          تحميل بيانات المحل
        </a>
      </div>
      <div className="builder-group">
        <button type="button" className={l.asking ? 'on' : ''} onClick={() => l.setAsking(!l.asking)}>
          أطلب حذف المحل
        </button>
      </div>
      <span className="builder-status">{l.notice}</span>
    </>
  );
}

export function LeavingBody({ l }: { l: Leaving }) {
  return (
    <div className="leaving-body">
      <section>
        <h2>بياناتك</h2>
        <p>
          الملف فيه كل اللي المحل بيملكه: المنتجات والمخزون والطلبات والعملاء والإعدادات. لو
          حابب تاخده معاك، ده الملف.
        </p>
        <p>
          <a href={l.exportUrl} download>
            تحميل بيانات المحل
          </a>
        </p>
      </section>

      <section>
        <h2>لو عايز تسيب bdaey</h2>
        <p>
          اطلب حذف المحل وهنكلمك. مش بنحذف أي حاجة لوحدنا، ولا في نفس اللحظة: الطلب بيتسجل عندنا،
          وبنراجعه معاك قبل أي خطوة.
        </p>

        {l.request === null ? (
          l.asking ? (
            <div className="leaving-ask">
              <label>
                تحب تقولنا السبب؟ (اختياري)
                <textarea
                  value={l.reason}
                  onChange={(event) => l.setReason(event.target.value)}
                  rows={3}
                />
              </label>
              <button type="button" disabled={l.busy} onClick={() => void l.ask()}>
                {l.busy ? 'بنسجل…' : 'أكد إنك عايز تسيب'}
              </button>
            </div>
          ) : null
        ) : (
          <p className="leaving-pending">
            طلبك مسجل يوم {when(l.request.createdAt)}، ومستني ردنا. لو غيّرت رأيك، كلمنا وهنشيله.
          </p>
        )}
      </section>
    </div>
  );
}
