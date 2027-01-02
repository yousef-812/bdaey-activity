import type { Metadata } from 'next';
import Link from 'next/link';

import PhotoSlot from '@/components/PhotoSlot';
import StageArt, { type StageNumber } from '@/components/StageArt';
import {
  button,
  buttonGold,
  buttonOnDark,
  buttonRow,
  lede,
  page,
  section,
  sectionHead,
  sectionHeading,
  sectionLabel,
} from '@/components/styles';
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
const stages: {
  marker: string;
  art: StageNumber;
  title: string;
  body: string;
}[] = [
  {
    marker: 'المرحلة الأولى',
    art: 1,
    title: 'منصة تحفيظ القرآن',
    body: 'منصة تجمع المعلمين والمعلمات المجازين بالطلاب وأولياء الأمور، وسجّلت أكثر من 20 معلمًا ومعلمة. أغلقت بدائي النشاط مؤقتًا، مع الاحتفاظ بإمكانية إعادته مستقبلًا كنظام تجاري مخصص للأكاديميات.',
  },
  {
    marker: 'المرحلة الثانية',
    art: 2,
    title: 'تطوير المواقع وتطبيقات الويب',
    body: 'مشاريع رقمية للعملاء، والعديد من المشاريع، ورضا العملاء عن الخدمات المقدمة.',
  },
  {
    marker: 'المرحلة الثالثة',
    art: 3,
    title: 'أنظمة إدارة الشركات والمصانع',
    body: 'نظام متكامل يُباع بنظام الاشتراك الشهري، اشتركت فيه حوالي أربع شركات، ثم انتقلت إلى أنظمة أخرى.',
  },
  {
    marker: 'المرحلة الرابعة',
    art: 4,
    title: 'المحلات التجارية الصغيرة',
    body: 'بدلًا من البدء بالشركات الكبيرة والمصانع، استهدفت بدائي محلات الملابس التي تعتمد على البيع التقليدي داخل الفروع. ومن هنا ظهرت فكرة Bdaey Store.',
  },
  {
    marker: 'اليوم',
    art: 5,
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
  { slot: 'place', label: 'مكان العمل', need: 'صورة أفقية · ٤:٣', ratio: '4 / 3' },
  { slot: 'detail', label: 'تفصيلة', need: 'مربعة · ١:١', ratio: '1 / 1' },
];

export default function Home() {
  return (
    <>
      <SiteHeader />

      <main>
        <section className="relative overflow-hidden bg-purple-900 pt-[2.75rem] pb-[3.25rem] text-ivory md:pt-[clamp(3.5rem,8vw,6.5rem)] md:pb-[clamp(3.5rem,8vw,6.5rem)]">
          <div className={`${page} relative z-10 grid max-w-[56rem] gap-[clamp(1.4rem,2.6vw,2.2rem)]`}>
            <p className="inline-flex items-center gap-[0.7rem] text-[0.8rem] font-semibold tracking-[0.14em] text-gold-300">
              بدائي · Bdaey
            </p>
            <h1 className="text-[clamp(1.85rem,8.4vw,2.6rem)] leading-[1.18] text-[#fdfbf6] md:text-[clamp(2.15rem,5.4vw,4rem)]">
              من فكرة إلى بناء <span className="text-gold-400">أنظمة رقمية تخدم الأعمال.</span>
            </h1>
            <p className="m-0 max-w-[44rem] text-[clamp(1rem,1.6vw,1.16rem)] leading-[1.95] text-[rgb(247_243_236_/_0.84)]">
              نبني أنظمة متخصصة، ونشغّلها، ونبيع استخدامها بنظام الاشتراكات. وتكون منصة بدائي هي
              الجهة المسؤولة عن تشغيل هذه الأنظمة وإدارة المحلات والعملاء والاشتراكات والخدمات.
            </p>
            <div className={buttonRow}>
              <a className={buttonGold} href="#story">
                اقرأ الحكاية
              </a>
              <a className={buttonOnDark} href="#activities">
                الأنشطة
              </a>
            </div>
            <div className="flex flex-wrap gap-x-[1.6rem] gap-y-[0.6rem] border-t border-[rgb(242_181_68_/_0.3)] pt-[1.2rem] text-[0.86rem] text-[rgb(247_243_236_/_0.74)]">
              <span className="inline-flex items-center gap-[0.5rem]">
                <span className="h-[5px] w-[5px] rounded-full bg-gold-400" aria-hidden="true" />
                نبني الأنظمة
              </span>
              <span className="inline-flex items-center gap-[0.5rem]">
                <span className="h-[5px] w-[5px] rounded-full bg-gold-400" aria-hidden="true" />
                نشغّلها
              </span>
              <span className="inline-flex items-center gap-[0.5rem]">
                <span className="h-[5px] w-[5px] rounded-full bg-gold-400" aria-hidden="true" />
                وننمو مع عملائنا
              </span>
            </div>
          </div>
        </section>

        <section className="bg-gold-400 py-[clamp(2.5rem,5vw,4rem)] text-purple-950" aria-labelledby="first-product">
          <div className={`${page} grid items-center gap-[clamp(1.2rem,3vw,2.2rem)] md:grid-cols-[1.4fr_auto]`}>
            <div>
              <p className="font-latin m-0 mb-2 text-[0.76rem] font-semibold tracking-[0.18em] text-[rgb(27_14_48_/_0.72)] uppercase">
                أول نظام في المنظومة
              </p>
              <h2 id="first-product" className="text-[clamp(1.6rem,3.2vw,2.3rem)] text-purple-950">
                Bdaey Store
              </h2>
              <p className="mt-[0.6rem] mb-0 max-w-[46ch] text-[rgb(27_14_48_/_0.86)]">
                لم يكن الهدف إنشاء موقع إلكتروني للمحل فقط، بل بناء نظام يساعد صاحب المحل على إدارة
                نشاطه التجاري التقليدي والإلكتروني من خلال منظومة واحدة.
              </p>
            </div>
            <div className="flex flex-wrap gap-3">
              <Link className={button} href="/store">
                تفاصيل المتجر والأسعار
              </Link>
            </div>
          </div>
        </section>

        <section className={section} id="story">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠١ / الحكاية</p>
              <h2 className={sectionHeading}>كيف بدأت بدائي</h2>
            </div>

            <div className="grid grid-cols-1 items-start gap-[clamp(2rem,5vw,4rem)] md:grid-cols-[1.15fr_0.85fr]">
              <div>
                <p className="text-[1.04rem] leading-[2] text-[#2f2a3a]">
                  لم تبدأ بدائي بهدف إنشاء متجر إلكتروني أو نظام لإدارة الشركات، بل بدأت بفكرة
                  أوسع: استخدام التكنولوجيا لبناء حلول تساعد الناس على إنجاز أعمالهم بصورة أسهل.
                </p>
                <p className="text-[1.04rem] leading-[2] text-[#2f2a3a]">
                  كانت أولى تجارب بدائي في مجال تعليم وتحفيظ القرآن الكريم عبر الإنترنت، من خلال
                  منصة تجمع المعلمين والمعلمات المجازين بالطلاب وأولياء الأمور. وبالفعل، أطلقت بدائي
                  المنصة واستطاعت تسجيل أكثر من 20 معلمًا ومعلمة.
                </p>
                <Link
                  className="mt-[1.6rem] inline-flex items-center gap-[0.5rem] border-b border-gold-400 font-semibold text-purple-900 no-underline"
                  href="/story"
                >
                  اقرأ الحكاية كاملة، بكلمات بدائي
                </Link>
              </div>

              <aside>
                <p className="m-0 font-display text-[clamp(1.15rem,2.2vw,1.5rem)] leading-[1.55] text-purple-900">
                  أول درس: المنتج الجيد لا يكفي وحده
                </p>
                <p className="mt-[1.2rem] max-w-[62ch] text-muted">
                  ومن ذلك الدرس جاء ما تلاها من محطات، حتى وصلت بدائي إلى نموذج عملها الحالي.
                </p>
              </aside>
            </div>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="journey">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠٢ / الرحلة</p>
              <h2 className={sectionHeading}>محطات بالترتيب، بلا تواريخ</h2>
              <p className={lede}>كل تجربة سابقة ساهمت في تشكيل طريقة تفكير بدائي الحالية.</p>
            </div>

            <ol className="relative m-0 grid list-none gap-[clamp(1.6rem,3vw,2.4rem)] p-0">
              {stages.map((stage) => (
                <li
                  className="grid items-start gap-x-[clamp(1.5rem,3vw,3rem)] gap-y-4 md:grid-cols-[minmax(0,1fr)_minmax(0,20rem)]"
                  key={stage.title}
                >
                  <div className="order-2 md:order-1">
                    <span className="font-latin mb-[0.3rem] block text-[0.76rem] font-semibold tracking-[0.14em] text-gold-ink">
                      {stage.marker}
                    </span>
                    <h3 className="mb-[0.4rem] text-[clamp(1.2rem,2vw,1.45rem)]">{stage.title}</h3>
                    <p className="m-0 max-w-[58ch] text-muted">{stage.body}</p>
                  </div>
                  <div className="order-1 md:order-2">
                    <StageArt stage={stage.art} />
                  </div>
                </li>
              ))}
            </ol>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="activities">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠٣ / الأنشطة</p>
              <h2 className={sectionHeading}>ما نعمل عليه</h2>
              <p className={lede}>ما تقدمه بدائي للعملاء، وما هو خاص بها ولا يُباع.</p>
            </div>

            <div className="grid gap-[clamp(2.5rem,5vw,4rem)]">
              <div>
                <div className="mb-[1.5rem] flex flex-wrap items-baseline gap-3 border-b border-line pb-[0.85rem]">
                  <h3 className="text-[clamp(1.3rem,2.3vw,1.65rem)]">أنشطة تجارية</h3>
                  <p className="m-0 text-[0.94rem] text-muted">نقدمها للعملاء.</p>
                </div>

                <div className="grid justify-start gap-[1.1rem] [grid-template-columns:repeat(auto-fit,minmax(min(100%,17rem),30rem))]">
                  {commercial.map((activity) => (
                    <article
                      data-activity="commercial"
                      className="relative flex min-h-[12rem] flex-col gap-[0.65rem] rounded-[0.5rem] border border-purple-800 bg-purple-900 px-[1.4rem] pt-[1.5rem] pb-[1.35rem] text-ivory"
                      key={activity.num}
                    >
                      <span className="font-latin text-[0.8rem] font-semibold tracking-[0.1em] text-gold-400">
                        {activity.num}
                      </span>
                      <h4 className="text-[1.22rem] leading-[1.35] text-[#fdfbf6]">{activity.title}</h4>
                      <p className="m-0 text-[0.95rem] leading-[1.8] text-[rgb(247_243_236_/_0.82)]">
                        {activity.body}
                      </p>
                      <div className="mt-auto flex flex-col items-start gap-[0.5rem] pt-[0.9rem] text-[0.86rem]">
                        <span className="self-start rounded-full bg-[rgb(242_181_68_/_0.16)] px-[0.6rem] py-[0.15rem] text-[0.74rem] font-semibold tracking-[0.04em] text-gold-300">
                          {activity.state}
                        </span>
                        <Link
                          className="border-b border-gold-400 font-semibold text-gold-400 no-underline"
                          href={activity.href}
                        >
                          {activity.more}
                        </Link>
                      </div>
                    </article>
                  ))}
                </div>
              </div>

              <div>
                <div className="mb-[1.5rem] flex flex-wrap items-baseline gap-3 border-b border-line pb-[0.85rem]">
                  <h3 className="text-[clamp(1.3rem,2.3vw,1.65rem)]">أنشطة خاصة ببدائي</h3>
                  <p className="m-0 text-[0.94rem] text-muted">ليست للبيع الآن.</p>
                </div>

                <div className="grid justify-start gap-[1.1rem] [grid-template-columns:repeat(auto-fit,minmax(min(100%,17rem),30rem))]">
                  {privateWork.map((activity) => (
                    <article
                      data-activity="private"
                      className="relative flex min-h-[12rem] flex-col gap-[0.65rem] rounded-[0.5rem] border border-[rgb(122_78_10_/_0.22)] bg-[#fffdf8] px-[1.4rem] pt-[1.5rem] pb-[1.35rem]"
                      key={activity.num}
                    >
                      <span className="font-latin text-[0.8rem] font-semibold tracking-[0.1em] text-gold-ink">
                        {activity.num}
                      </span>
                      <h4 className="text-[1.22rem] leading-[1.35]">{activity.title}</h4>
                      <p className="m-0 text-[0.95rem] leading-[1.8] text-muted">{activity.body}</p>
                      <div className="mt-auto flex flex-col items-start gap-[0.5rem] pt-[0.9rem] text-[0.86rem]">
                        <span className="self-start rounded-full bg-[rgb(242_181_68_/_0.2)] px-[0.6rem] py-[0.15rem] text-[0.74rem] font-semibold tracking-[0.04em] text-gold-ink">
                          {activity.state}
                        </span>
                      </div>
                    </article>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="lessons">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠٤ / الدروس</p>
              <h2 className={sectionHeading}>ما تعلمته بدائي من رحلتها</h2>
              <p className={lede}>كل تجربة سابقة ساهمت في تشكيل طريقة تفكير بدائي الحالية:</p>
            </div>

            <div className="border-t border-line-strong">
              {lessons.map((row) => (
                <div
                  className="grid items-baseline gap-x-[1.5rem] gap-y-[0.15rem] border-b border-line py-[1.05rem] md:grid-cols-[minmax(0,0.9fr)_minmax(0,1.6fr)] md:gap-x-[1.5rem] md:gap-y-[0.4rem]"
                  key={row.subject}
                >
                  <span className="font-display text-[1.05rem] font-semibold text-purple-900">{row.subject}</span>
                  <p className="m-0 text-muted">{row.lesson}</p>
                </div>
              ))}
            </div>

            <p className="mt-[1.5rem] max-w-[62ch] text-muted">{lessonsNote}</p>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="gallery">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠٥ / المعرض</p>
              <h2 className={sectionHeading}>صور من بدائي</h2>
              <p className={lede}>
                الأماكن الفارغة تنتظر صور بدائي. كل مكان مكتوب تحته ما يحتاجه من مقاس ونسبة.
              </p>
            </div>

            <div className="columns-2 gap-[0.7rem] sm:columns-3 sm:gap-4">
              {gallery.map((item) => (
                <div className="mb-[0.7rem] break-inside-avoid sm:mb-4" key={item.slot}>
                  <PhotoSlot slot={item.slot} label={item.label} need={item.need} ratio={item.ratio} />
                </div>
              ))}
            </div>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="contact">
          <div className={page}>
            <div className="relative overflow-hidden rounded-[0.6rem] bg-purple-900 px-[clamp(2rem,5vw,3.5rem)] py-[clamp(2rem,5vw,3.5rem)] text-ivory">
              <h2 className="mb-[0.8rem] text-[clamp(1.7rem,3.2vw,2.4rem)] text-[#fdfbf6]">تواصل</h2>
              <p className="max-w-[42ch] text-[rgb(247_243_236_/_0.82)]">لأي سؤال عن بدائي، أو عن أحد أنشطتها.</p>

              <div className="relative mt-8 grid gap-4 [grid-template-columns:repeat(auto-fit,minmax(min(100%,15rem),1fr))]">
                <div className="flex flex-col gap-[0.35rem] rounded-[0.4rem] border border-[rgb(242_181_68_/_0.32)] bg-[rgb(27_14_48_/_0.35)] px-[1.2rem] py-[1.1rem]">
                  <span className="text-[0.76rem] font-semibold tracking-[0.1em] text-gold-400">المتجر</span>
                  <Link className="self-start border-b border-gold-400 font-display text-[1.08rem] text-[#fdfbf6] no-underline" href="/join">
                    قولنا عن محلك
                  </Link>
                </div>
                <div className="flex flex-col gap-[0.35rem] rounded-[0.4rem] border border-[rgb(242_181_68_/_0.32)] bg-[rgb(27_14_48_/_0.35)] px-[1.2rem] py-[1.1rem]">
                  <span className="text-[0.76rem] font-semibold tracking-[0.1em] text-gold-400">البريد</span>
                  <span className="self-start border-b border-[rgb(242_181_68_/_0.6)] bg-[rgb(242_181_68_/_0.12)] px-[0.3rem] font-display text-[1.08rem] text-gold-300">
                    [بريد بدائي]
                  </span>
                </div>
                <div className="flex flex-col gap-[0.35rem] rounded-[0.4rem] border border-[rgb(242_181_68_/_0.32)] bg-[rgb(27_14_48_/_0.35)] px-[1.2rem] py-[1.1rem]">
                  <span className="text-[0.76rem] font-semibold tracking-[0.1em] text-gold-400">الهاتف</span>
                  <span className="self-start border-b border-[rgb(242_181_68_/_0.6)] bg-[rgb(242_181_68_/_0.12)] px-[0.3rem] font-display text-[1.08rem] text-gold-300">
                    [رقم بدائي]
                  </span>
                </div>
              </div>
            </div>
          </div>
        </section>

        <section className="border-t border-line py-[clamp(2.5rem,5vw,3.5rem)] text-center">
          <div className={page}>
            <p className="font-latin m-0 mb-[0.6rem] text-[0.8rem] font-semibold tracking-[0.22em] text-gold-ink uppercase">
              Bdaey — Build. Run. Grow.
            </p>
            <p className="m-0 font-display text-[clamp(1.15rem,2.4vw,1.6rem)] text-purple-900">{tagline}</p>
          </div>
        </section>
      </main>

      <SiteFooter />
    </>
  );
}
