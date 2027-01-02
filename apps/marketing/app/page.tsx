import type { Metadata } from 'next';
import Link from 'next/link';

import DraftBadge from '@/components/DraftBadge';
import PhotoSlot from '@/components/PhotoSlot';
import SiteFooter from '@/components/SiteFooter';
import SiteHeader from '@/components/SiteHeader';

/**
 * The front door, on bdaey.com.
 *
 * This is not a product page. Bdaey is one company with several activities, and only some of them
 * are sold. So the page opens with who Bdaey is, then its story, then the journey, then the two
 * kinds of activity kept apart, then the pictures, then the way to reach it. The store is one card
 * in the commercial group and a link in the header - never the first thing a visitor meets.
 *
 * Every sentence that only Bdaey can write is marked. `draft: true` on an entry, or a bracketed
 * `[ ... ]` inside a sentence, is a place where the words are not ours to invent. See
 * apps/marketing/README.md for the list of what still has to come from Bdaey.
 */

export const metadata: Metadata = {
  title: 'بدائي — أنظمة نصنعها، وأنشطة خاصة بنا',
  description:
    'بدائي بيت واحد فيه عمل تجاري نقدمه للعملاء، وأنشطة خاصة بنا لا نبيعها. حكايته، ورحلته، وما يعمل عليه.',
};

const journey = [
  {
    when: '[التاريخ]',
    draft: false,
    title: 'منصة تحفيظ القرآن',
    body: 'منصة تعليمية على الإنترنت: معلمون مجازون، جلسات فردية مباشرة، ومواعيد مرنة.',
  },
  {
    when: 'الآن',
    draft: false,
    title: 'بدائي ستور',
    body: 'نظام لمحل الملابس: متجر أونلاين، كاشير، مخزون، وشحن. يُباع بالشهر.',
    href: '/store',
    more: 'تفاصيل المتجر والأسعار',
  },
  {
    when: '[التاريخ]',
    draft: true,
    title: 'أنشطة خاصة ببدائي',
    body: '[أول نشاط خاص ببدائي، ولماذا بدأه].',
  },
  {
    when: '[التاريخ]',
    draft: true,
    title: 'ما بعد ذلك',
    body: '[المحطة القادمة في رحلة بدائي].',
  },
];

const commercial = [
  {
    num: '٠١',
    title: 'بدائي ستور',
    body: 'نظام كامل لمحل الملابس: متجر أونلاين، كاشير، مخزون، شحن، وموديول فيسبوك اختياري.',
    href: '/store',
    more: 'التفاصيل والأسعار',
    draft: false,
  },
  {
    num: '٠٢',
    title: '[اسم النشاط التجاري]',
    body: '[ما يقدمه للعميل] — [لمن] — [كيف يُسعّر].',
    draft: true,
  },
];

const privateWork = [
  {
    num: '٠١',
    title: '[اسم النشاط]',
    body: '[ما هو، وما يعنيه لبدائي].',
    draft: true,
  },
  {
    num: '٠٢',
    title: '[اسم النشاط]',
    body: '[ما هو، ومتى بدأ].',
    draft: true,
  },
];

const gallery = [
  { slot: 'logo', label: 'شعار بدائي', need: 'SVG أو PNG شفاف · ١:١', ratio: '1 / 1', span: 'span-2' },
  { slot: 'work-1', label: 'من العمل', need: 'صورة أفقية · ٤:٣', ratio: '4 / 3', span: 'span-4' },
  { slot: 'work-2', label: 'من العمل', need: 'صورة رأسية · ٣:٤', ratio: '3 / 4', span: 'span-2' },
  { slot: 'store-screen', label: 'بدائي ستور', need: 'لقطة من الشاشة · ١٦:١٠', ratio: '16 / 10', span: 'span-4' },
  { slot: 'place', label: 'مكان العمل', need: 'صورة أفقية · ٤:٣', ratio: '4 / 3', span: 'span-3' },
  { slot: 'detail', label: 'تفصيلة', need: 'مربعة · ١:١', ratio: '1 / 1', span: 'span-3' },
];

export default function Home() {
  return (
    <>
      <SiteHeader />

      <main>
        <section className="hero">
          <div className="page hero-inner">
            <p className="hero-eyebrow">بدائي · Bdaey</p>
            <h1>
              نبني أنظمة، <span className="accent">ونصنع أنشطتنا الخاصة.</span>
            </h1>
            <p className="hero-lead">
              بدائي بيت واحد فيه عملان: عمل تجاري نقدمه للعملاء، وأنشطة خاصة بنا لا نبيعها. هذه
              الصفحة تحكي من نحن، وما نعمل عليه.
            </p>
            <div className="btn-row">
              <a className="btn btn-gold" href="#story">
                اقرأ الحكاية
              </a>
              <a className="btn btn-ghost" href="#activities" style={{ color: 'var(--cream)', borderColor: 'rgba(217,185,120,0.45)' }}>
                الأنشطة
              </a>
            </div>
            <div className="hero-meta">
              <span>
                <span className="dot" aria-hidden="true" />
                أنشطة تجارية للعملاء
              </span>
              <span>
                <span className="dot" aria-hidden="true" />
                أنشطة خاصة ببدائي
              </span>
              <span>
                <span className="dot" aria-hidden="true" />
                بدائي ستور: نظام لمحل الملابس
              </span>
            </div>
          </div>
        </section>

        <section className="section" id="story">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠١ / الحكاية</p>
              <h2>كيف بدأ بدائي</h2>
            </div>

            <div className="story-grid">
              <div className="story-body">
                <div className="draft-note">
                  <strong>مسودة</strong>
                  <span>
                    هذا النص مكتوب من المعروف عن بدائي فقط. الأقواس أماكن محفوظة لكلمات بدائي، ولا
                    نكتبها عنه.
                  </span>
                </div>

                <p>
                  بدأ بدائي بعمل في التعليم: منصة لتحفيظ القرآن، بمعلمين مجازين وجلسات فردية مباشرة.
                </p>
                <p>
                  من ذلك العمل جاء السؤال الذي بنى بدائي عليه: كيف يعمل محل صغير بنظام واحد يجمع
                  المتجر والمخزون والكاشير؟{' '}
                  <span className="todo">[كيف انتقل بدائي من التعليم إلى بناء الأنظمة]</span>
                </p>
                <p>
                  اليوم لبدائي أنشطة تجارية يقدمها للعملاء، وأنشطة خاصة يصنعها لنفسه، ولا يعرضها
                  للبيع.
                </p>
              </div>

              <aside>
                <p className="pull">
                  «لبدائي عملان: ما نقدمه للعملاء، وما نصنعه لأنفسنا.»
                </p>
                <div className="draft-note" style={{ marginTop: '1.4rem', marginBottom: 0 }}>
                  <strong>مسودة</strong>
                  <span>الجملة أعلاه صياغة أولى لِما فهمناه من بدائي، وتحتاج موافقته أو بديله.</span>
                </div>
              </aside>
            </div>
          </div>
        </section>

        <section className="section" id="journey">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٢ / الرحلة</p>
              <h2>محطات في الطريق</h2>
              <p className="lede">
                ما نعرفه من رحلة بدائي حتى الآن. المحطات المعلّمة بمسودة تنتظر التاريخ والتفاصيل.
              </p>
            </div>

            <ol className="timeline">
              {journey.map((stop) => (
                <li key={stop.title} className={stop.draft ? 'is-draft' : undefined}>
                  <span className="when">{stop.when}</span>
                  <h3>
                    {stop.title}
                    {stop.draft ? <DraftBadge /> : null}
                  </h3>
                  <p>{stop.body}</p>
                  {stop.href ? (
                    <Link className="more" href={stop.href}>
                      {stop.more}
                    </Link>
                  ) : null}
                </li>
              ))}
            </ol>
          </div>
        </section>

        <section className="section" id="activities">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٣ / الأنشطة</p>
              <h2>ما نعمل عليه</h2>
              <p className="lede">
                لبدائي نوعان من العمل، ونفصلهما لأنهما ليسا شيئًا واحدًا: ما يُقدَّم مقابل أجر، وما
                يُصنع للنفس.
              </p>
            </div>

            <div className="activity-groups">
              <div>
                <div className="group-head">
                  <h3>أنشطة تجارية</h3>
                  <p>نقدمها للعملاء.</p>
                  <span className="group-tag">للعملاء</span>
                </div>

                <div className="cards">
                  {commercial.map((activity) => (
                    <article
                      key={activity.num}
                      className={`card commercial${activity.draft ? ' is-draft' : ''}`}
                    >
                      <span className="card-num">{activity.num}</span>
                      <h4>{activity.title}</h4>
                      <p>{activity.body}</p>
                      <div className="card-foot">
                        {activity.draft ? <DraftBadge /> : null}
                        {activity.href ? (
                          <Link className="card-link" href={activity.href}>
                            {activity.more}
                          </Link>
                        ) : null}
                      </div>
                    </article>
                  ))}
                </div>
              </div>

              <div>
                <div className="group-head">
                  <h3>أنشطة خاصة ببدائي</h3>
                  <p>ليست للبيع، ولا تُسعَّر.</p>
                  <span className="group-tag private">خاص</span>
                </div>

                <div className="cards">
                  {privateWork.map((activity) => (
                    <article key={activity.num} className="card private">
                      <span className="card-num">{activity.num}</span>
                      <h4>{activity.title}</h4>
                      <p>{activity.body}</p>
                      <div className="card-foot">
                        <DraftBadge />
                      </div>
                    </article>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </section>

        <section className="section" id="gallery">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٤ / المعرض</p>
              <h2>صور من بدائي</h2>
              <p className="lede">
                الأماكن الفارغة تنتظر صور بدائي. كل مكان مكتوب تحته ما يحتاجه من مقاس ونسبة.
              </p>
            </div>

            <div className="gallery">
              {gallery.map((item) => (
                <div key={item.slot} className={item.span}>
                  <PhotoSlot slot={item.slot} label={item.label} need={item.need} ratio={item.ratio} />
                </div>
              ))}
            </div>
          </div>
        </section>

        <section className="section" id="contact">
          <div className="page">
            <div className="contact">
              <h2>تواصل</h2>
              <p className="lede">لأي سؤال عن بدائي، أو عن أحد أنشطته.</p>

              <div className="contact-grid">
                <div className="contact-item">
                  <span className="k">المتجر</span>
                  <Link className="v" href="/join">
                    قولنا عن محلك
                  </Link>
                </div>
                <div className="contact-item">
                  <span className="k">البريد</span>
                  <span className="v todo-dark">[بريد بدائي]</span>
                </div>
                <div className="contact-item">
                  <span className="k">الهاتف</span>
                  <span className="v todo-dark">[رقم بدائي]</span>
                </div>
              </div>
            </div>
          </div>
        </section>
      </main>

      <SiteFooter />
    </>
  );
}
