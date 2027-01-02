import type { Metadata } from 'next';
import Link from 'next/link';

import PhotoSlot from '@/components/PhotoSlot';
import SiteFooter from '@/components/SiteFooter';
import SiteHeader from '@/components/SiteHeader';
import { lessons, lessonsNote, tagline } from './story/content';

/**
 * The front door, on bdaey.com.
 *
 * The order is the owner's: the idea first (Bdaey builds systems that grow with a business), then
 * Bdaey Store as the first product in that idea, then the story, then the stages it went through,
 * then the activities split into what Bdaey runs for clients and what is its own, then the lessons,
 * the pictures, and the way to reach it.
 *
 * The words are his. Sentences lifted from his own account of Bdaey are reproduced as he wrote
 * them; the whole narrative lives at /story, and this page quotes from it rather than summarising.
 * The only things still marked as gaps are the pictures and the contact details.
 */

export const metadata: Metadata = {
  title: 'بدائي — نبني الأنظمة، ونشغّلها، وننمو مع عملائنا',
  description:
    'بدائي تبني أنظمة متخصصة، وتشغّلها، وتبيع استخدامها بنظام الاشتراكات. وأول نظام في المنظومة هو Bdaey Store.',
};

// The stages, in order, with no dates: the owner asked for the sequence without years.
const stages = [
  {
    marker: 'المرحلة الأولى',
    title: 'منصة تحفيظ القرآن',
    body: 'منصة تجمع المعلمين والمعلمات المجازين بالطلاب وأولياء الأمور، وسجّلت أكثر من 20 معلمًا ومعلمة. أغلقت بدائي النشاط مؤقتًا، مع الاحتفاظ بإمكانية إعادته مستقبلًا كنظام تجاري مخصص للأكاديميات.',
  },
  {
    marker: 'المرحلة الثانية',
    title: 'تطوير المواقع وتطبيقات الويب',
    body: 'مشاريع رقمية للعملاء، والعديد من المشاريع، ورضا العملاء عن الخدمات المقدمة.',
  },
  {
    marker: 'المرحلة الثالثة',
    title: 'أنظمة إدارة الشركات والمصانع',
    body: 'نظام متكامل يُباع بنظام الاشتراك الشهري، اشتركت فيه حوالي أربع شركات، ثم انتقلت إلى أنظمة أخرى.',
  },
  {
    marker: 'المرحلة الرابعة',
    title: 'المحلات التجارية الصغيرة',
    body: 'بدلًا من البدء بالشركات الكبيرة والمصانع، استهدفت بدائي محلات الملابس التي تعتمد على البيع التقليدي داخل الفروع. ومن هنا ظهرت فكرة Bdaey Store.',
  },
  {
    marker: 'اليوم',
    title: 'بناء الأنظمة وتشغيلها',
    body: 'نبني أنظمة متخصصة، ونشغّلها، ونبيع استخدامها بنظام الاشتراكات. وأول نظام ضمن هذه المنظومة هو Bdaey Store.',
  },
];

const commercial = [
  {
    num: '٠١',
    title: 'Bdaey Store',
    body: 'نظام يساعد صاحب المحل على إدارة نشاطه التجاري التقليدي والإلكتروني من خلال منظومة واحدة.',
    state: 'أول نظام في المنظومة',
    href: '/store',
    more: 'التفاصيل والأسعار',
  },
];

const privateWork = [
  {
    num: '٠١',
    title: 'منصة تحفيظ القرآن',
    body: 'أولى تجارب بدائي: منصة تجمع المعلمين المجازين بالطلاب وأولياء الأمور.',
    state: 'مغلقة مؤقتًا · قد تعود كنظام للأكاديميات',
  },
  {
    num: '٠٢',
    title: 'نظام إدارة الشركات والمصانع',
    body: 'نظام ERP متكامل، بيع بنظام الاشتراك الشهري.',
    state: 'موقوف مؤقتًا · لم يُترك',
  },
];

const gallery = [
  { slot: 'logo', label: 'شعار بدائي', need: 'SVG أو PNG شفاف · ١:١', ratio: '1 / 1' },
  { slot: 'work-1', label: 'من العمل', need: 'صورة أفقية · ٤:٣', ratio: '4 / 3' },
  { slot: 'work-2', label: 'من العمل', need: 'صورة رأسية · ٣:٤', ratio: '3 / 4' },
  { slot: 'store-screen', label: 'Bdaey Store', need: 'لقطة من الشاشة · ١٦:١٠', ratio: '16 / 10' },
  { slot: 'place', label: 'مكان العمل', need: 'صورة أفقية · ٤:٣', ratio: '4 / 3' },
  { slot: 'detail', label: 'تفصيلة', need: 'مربعة · ١:١', ratio: '1 / 1' },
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
              من فكرة إلى بناء <span className="accent">أنظمة رقمية تخدم الأعمال.</span>
            </h1>
            <p className="hero-lead">
              نبني أنظمة متخصصة، ونشغّلها، ونبيع استخدامها بنظام الاشتراكات. وتكون منصة بدائي هي
              الجهة المسؤولة عن تشغيل هذه الأنظمة وإدارة المحلات والعملاء والاشتراكات والخدمات.
            </p>
            <div className="btn-row">
              <a className="btn btn-gold" href="#story">
                اقرأ الحكاية
              </a>
              <a className="btn btn-on-dark" href="#activities">
                الأنشطة
              </a>
            </div>
            <div className="hero-meta">
              <span>
                <span className="dot" aria-hidden="true" />
                نبني الأنظمة
              </span>
              <span>
                <span className="dot" aria-hidden="true" />
                نشغّلها
              </span>
              <span>
                <span className="dot" aria-hidden="true" />
                وننمو مع عملائنا
              </span>
            </div>
          </div>
        </section>

        <section className="product-band" aria-labelledby="first-product">
          <div className="page product-band-inner">
            <div>
              <p className="kicker">أول نظام في المنظومة</p>
              <h2 id="first-product">Bdaey Store</h2>
              <p>
                لم يكن الهدف إنشاء موقع إلكتروني للمحل فقط، بل بناء نظام يساعد صاحب المحل على إدارة
                نشاطه التجاري التقليدي والإلكتروني من خلال منظومة واحدة.
              </p>
            </div>
            <div className="btn-row">
              <Link className="btn" href="/store">
                تفاصيل المتجر والأسعار
              </Link>
            </div>
          </div>
        </section>

        <section className="section" id="story">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠١ / الحكاية</p>
              <h2>كيف بدأت بدائي</h2>
            </div>

            <div className="story-grid">
              <div className="story-body">
                <p>
                  لم تبدأ بدائي بهدف إنشاء متجر إلكتروني أو نظام لإدارة الشركات، بل بدأت بفكرة
                  أوسع: استخدام التكنولوجيا لبناء حلول تساعد الناس على إنجاز أعمالهم بصورة أسهل.
                </p>
                <p>
                  كانت أولى تجارب بدائي في مجال تعليم وتحفيظ القرآن الكريم عبر الإنترنت، من خلال
                  منصة تجمع المعلمين والمعلمات المجازين بالطلاب وأولياء الأمور. وبالفعل، أطلقت بدائي
                  المنصة واستطاعت تسجيل أكثر من 20 معلمًا ومعلمة.
                </p>
                <Link className="story-more" href="/story">
                  اقرأ الحكاية كاملة، بكلمات بدائي
                </Link>
              </div>

              <aside>
                <p className="pull">أول درس: المنتج الجيد لا يكفي وحده</p>
                <p className="lessons-note" style={{ marginTop: '1.2rem' }}>
                  ومن ذلك الدرس جاء ما تلاها من محطات، حتى وصلت بدائي إلى نموذج عملها الحالي.
                </p>
              </aside>
            </div>
          </div>
        </section>

        <section className="section" id="journey">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٢ / الرحلة</p>
              <h2>محطات بالترتيب، بلا تواريخ</h2>
              <p className="lede">
                كل تجربة سابقة ساهمت في تشكيل طريقة تفكير بدائي الحالية.
              </p>
            </div>

            <ol className="stages">
              {stages.map((stage) => (
                <li key={stage.title}>
                  <span className="stage-marker">{stage.marker}</span>
                  <h3>{stage.title}</h3>
                  <p>{stage.body}</p>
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
                ما تقدمه بدائي للعملاء، وما هو خاص بها ولا يُباع.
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
                    <article className="card commercial" key={activity.num}>
                      <span className="card-num">{activity.num}</span>
                      <h4>{activity.title}</h4>
                      <p>{activity.body}</p>
                      <div className="card-foot">
                        <span className="card-state">{activity.state}</span>
                        <Link className="card-link" href={activity.href}>
                          {activity.more}
                        </Link>
                      </div>
                    </article>
                  ))}
                </div>
              </div>

              <div>
                <div className="group-head">
                  <h3>أنشطة خاصة ببدائي</h3>
                  <p>ليست للبيع الآن.</p>
                  <span className="group-tag private">خاص</span>
                </div>

                <div className="cards">
                  {privateWork.map((activity) => (
                    <article className="card private" key={activity.num}>
                      <span className="card-num">{activity.num}</span>
                      <h4>{activity.title}</h4>
                      <p>{activity.body}</p>
                      <div className="card-foot">
                        <span className="card-state">{activity.state}</span>
                      </div>
                    </article>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </section>

        <section className="section" id="lessons">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٤ / الدروس</p>
              <h2>ما تعلمته بدائي من رحلتها</h2>
              <p className="lede">كل تجربة سابقة ساهمت في تشكيل طريقة تفكير بدائي الحالية:</p>
            </div>

            <div className="lessons">
              {lessons.map((row) => (
                <div className="lesson-row" key={row.subject}>
                  <span className="subject">{row.subject}</span>
                  <p className="lesson">{row.lesson}</p>
                </div>
              ))}
            </div>

            <p className="lessons-note">{lessonsNote}</p>
          </div>
        </section>

        <section className="section" id="gallery">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٥ / المعرض</p>
              <h2>صور من بدائي</h2>
              <p className="lede">
                الأماكن الفارغة تنتظر صور بدائي. كل مكان مكتوب تحته ما يحتاجه من مقاس ونسبة.
              </p>
            </div>

            <div className="gallery">
              {gallery.map((item) => (
                <div key={item.slot}>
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
              <p className="lede">لأي سؤال عن بدائي، أو عن أحد أنشطتها.</p>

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

        <section className="tagline">
          <div className="page">
            <p className="latin">Bdaey — Build. Run. Grow.</p>
            <p>{tagline}</p>
          </div>
        </section>
      </main>

      <SiteFooter />
    </>
  );
}
