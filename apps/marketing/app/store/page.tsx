import type { Metadata } from 'next';
import Link from 'next/link';

import SiteFooter from '@/components/SiteFooter';
import SiteHeader from '@/components/SiteHeader';
import {
  button,
  buttonGhost,
  lede,
  ledeLarge,
  page,
  section,
  sectionHead,
  sectionHeading,
  sectionLabel,
} from '@/components/styles';

/**
 * The store, on store.bdaey.com. This is the product page: every part of the system, what it does,
 * and what it costs. The prices are the settled ones and they are the same numbers the terms table
 * bills - 400 a month, 2% of the month's sales after returns taken at the end of the month, two
 * offline branches included, 100 a month for each branch beyond those, the Facebook module at 500 a
 * month, and the first month free. If the terms ever change, this page changes with them.
 *
 * The words here are Bdaey's own: the price lines, the three steps and the 2% example are the copy
 * the owner wrote for this page and they stay as they are. The demo button points at
 * demo.store.bdaey.com, which is apps/web, not this app.
 */

export const metadata: Metadata = {
  title: 'Bdaey Store — نظام لمحل الملابس، بالشهر',
  description:
    'متجر أونلاين وكاشير ومخزون وشحن لمحل الملابس، بـ400 جنيه في الشهر و2% على مبيعات الشهر.',
};

const features = [
  {
    title: 'المتجر الأونلاين',
    body: 'صفحة المحل، بمنتجاتها وصورها ومقاساتها.',
  },
  {
    title: 'المخزون لكل مقاس',
    body: 'كل مقاس مخزونه لوحده، والبيع بيقل منه لوحده.',
  },
  {
    title: 'مخزون كل فرع',
    body: 'لكل فرع مخزونه، والمتجر الأونلاين ليه مخزونه لوحده.',
  },
  {
    title: 'الطلبات',
    body: 'الطلب من أول ما يتعمل لحد ما يتسلّم.',
  },
  {
    title: 'الشحن',
    body: 'سعر لكل محافظة، بتحدده بنفسك.',
  },
  {
    title: 'الكاشير',
    body: 'بيع في المحل، والحساب واحد مع الأونلاين.',
  },
  {
    title: 'الدفع',
    body: 'تحويل أو إنستاباي، بتأكدها بنفسك. مفيش كروت.',
  },
  {
    title: 'الصفحات',
    body: 'بترتبها بنفسك بالسحب.',
  },
  {
    title: 'من غير نت',
    body: 'الكاشير بيكمل شغل لحد ٣ يوم من غير نت.',
  },
  {
    title: 'موديول فيسبوك',
    body: 'لمحل بيبيع على فيسبوك كمان.',
    tag: 'اختياري · 500 جنيه في الشهر',
  },
];

const steps = [
  'ابعتلنا اسم محلك واسمك ورقمك من الفورم.',
  'بنكلمك. لو اتفقنا، بنفتحلك المحل ونديك الدخول.',
  'تحط منتجاتك وتظبط صفحاتك، وتبدأ تبيع.',
];

export default function Store() {
  return (
    <>
      <SiteHeader variant="store" />

      <main>
        <section className="border-b border-line bg-ivory-2 py-[clamp(2.75rem,6vw,4.5rem)]">
          <div className={page}>
            <p className="mb-[1.2rem] text-[0.82rem] text-muted">
              <a className="border-b border-gold-400 text-purple-800 no-underline" href="https://bdaey.com">بدائي</a> / Bdaey Store
            </p>
            <h1 className="text-[clamp(2rem,4.4vw,3.1rem)] text-purple-900">Bdaey Store</h1>
            <p className={`${ledeLarge} mt-[0.9rem] text-[#3a3348]`}>
              نظام لمحل الملابس: متجر أونلاين، كاشير، مخزون، وشحن. بالشهر.
            </p>
            <div className="mt-6 flex flex-wrap gap-3">
              <Link className={button} href="/join">
                قولنا عن محلك
              </Link>
              <a className={buttonGhost} href="https://demo.store.bdaey.com">
                افتح الديمو
              </a>
            </div>
          </div>
        </section>

        <section className={section} id="features">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠١ / النظام</p>
              <h2 className={sectionHeading}>كل حاجة في النظام</h2>
              <p className={lede}>كل جزء لوحده، وكلهم على حساب واحد. بتدفع على اللي بتستخدمه.</p>
            </div>

            <div className="grid gap-px overflow-hidden rounded-[0.5rem] border border-line bg-line [grid-template-columns:repeat(auto-fit,minmax(min(100%,16rem),1fr))]">
              {features.map((feature) => (
                <div className="flex flex-col gap-[0.35rem] bg-white px-[1.3rem] pt-[1.35rem] pb-[1.4rem]" key={feature.title}>
                  <h3 className="font-display text-[1.02rem] font-semibold text-purple-900">{feature.title}</h3>
                  <p className="m-0 text-[0.93rem] leading-[1.75] text-muted">{feature.body}</p>
                  {feature.tag ? (
                    <span className="mt-[0.35rem] self-start rounded-full border border-[rgb(122_78_10_/_0.35)] bg-[rgb(242_181_68_/_0.12)] px-2 py-[0.05rem] text-[0.7rem] tracking-[0.04em] text-gold-ink">
                      {feature.tag}
                    </span>
                  ) : null}
                </div>
              ))}
            </div>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="pricing">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠٢ / السعر</p>
              <h2 className={sectionHeading}>بتدفع كام</h2>
            </div>

            <div className="rounded-[0.5rem] bg-purple-900 px-[clamp(1.6rem,4vw,2.6rem)] py-[clamp(1.6rem,4vw,2.6rem)] text-ivory">
              <h2 className="mb-[1.2rem] text-[clamp(1.45rem,2.8vw,1.95rem)] text-[#fdfbf6]">400 جنيه في الشهر</h2>
              <ul className="m-0 grid list-none gap-[0.55rem] p-0">
                <li className="flex items-start gap-[0.7rem] text-[0.98rem] text-[rgb(247_243_236_/_0.9)] before:mt-[0.72rem] before:h-px before:w-[0.4rem] before:shrink-0 before:bg-gold-400 before:content-['']">
                  2% على مبيعات الشهر بعد المرتجعات، بتتحسب آخر الشهر.
                </li>
                <li className="flex items-start gap-[0.7rem] text-[0.98rem] text-[rgb(247_243_236_/_0.9)] before:mt-[0.72rem] before:h-px before:w-[0.4rem] before:shrink-0 before:bg-gold-400 before:content-['']">
                  فرعين أوفلاين داخلين في السعر. كل فرع زيادة 100 جنيه في الشهر.
                </li>
                <li className="flex items-start gap-[0.7rem] text-[0.98rem] text-[rgb(247_243_236_/_0.9)] before:mt-[0.72rem] before:h-px before:w-[0.4rem] before:shrink-0 before:bg-gold-400 before:content-['']">
                  موديول فيسبوك 500 جنيه في الشهر، اختياري.
                </li>
                <li className="flex items-start gap-[0.7rem] text-[0.98rem] text-[rgb(247_243_236_/_0.9)] before:mt-[0.72rem] before:h-px before:w-[0.4rem] before:shrink-0 before:bg-gold-400 before:content-['']">
                  أول شهر مجاني.
                </li>
              </ul>

              <div className="mt-[1.2rem] rounded-[0.4rem] border border-[rgb(242_181_68_/_0.28)] bg-[rgb(247_243_236_/_0.07)] px-[1.15rem] py-4 text-[0.95rem] text-[rgb(247_243_236_/_0.9)]">
                <p className="m-0">
                  <strong>الـ2% بتتحسب إزاي:</strong> على مبيعات الشهر بعد المرتجعات، آخر الشهر. لو
                  بعت بـ10,000 جنيه ورجعت بضاعة بـ1,000، الحساب بيبقى على 9,000، والـ2% تبقى 180
                  جنيه.
                </p>
              </div>

              <p className="mt-[1.3rem] mb-0 border-t border-[rgb(242_181_68_/_0.28)] pt-[1.1rem] text-[0.88rem] text-[rgb(247_243_236_/_0.72)]">
                مفيش كروت. الدفع تحويل أو إنستاباي، وبتأكده بنفسك. الاشتراك بيتجدد بالشهر أو بالسنة.
              </p>
            </div>
          </div>
        </section>

        <section className={`${section} border-t border-line`} id="start">
          <div className={page}>
            <div className={sectionHead}>
              <p className={sectionLabel}>٠٣ / البداية</p>
              <h2 className={sectionHeading}>تبدأ إزاي</h2>
            </div>

            <ol className="m-0 grid list-none gap-4 p-0 [counter-reset:step]">
              {steps.map((step) => (
                <li
                  className="grid grid-cols-[2.1rem_1fr] items-start gap-[0.9rem] rounded-[0.45rem] border border-line bg-white px-[1.2rem] py-[1.1rem] [counter-increment:step] before:flex before:h-[2.1rem] before:w-[2.1rem] before:items-center before:justify-center before:rounded-full before:bg-[rgb(242_181_68_/_0.3)] before:font-latin before:text-[0.95rem] before:font-semibold before:text-purple-900 before:content-[counter(step)]"
                  key={step}
                >
                  <p className="m-0 text-[0.97rem] text-[#2f2a3a]">{step}</p>
                </li>
              ))}
            </ol>

            <div className="mt-[1.9rem] flex flex-wrap gap-3">
              <Link className={button} href="/join">
                قولنا عن محلك
              </Link>
              <a className={buttonGhost} href="https://demo.store.bdaey.com">
                افتح الديمو
              </a>
            </div>

            <p className="mt-[2.5rem] border-t border-line pt-[1.2rem] text-[0.9rem] text-muted">
              Bdaey Store واحد من أنظمة بدائي. للتعرف على الباقي:{' '}
              <a href="https://bdaey.com">صفحة بدائي</a>.
            </p>
          </div>
        </section>
      </main>

      <SiteFooter />
    </>
  );
}
