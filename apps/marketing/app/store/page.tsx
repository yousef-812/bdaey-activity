import type { Metadata } from 'next';
import Link from 'next/link';

import SiteFooter from '@/components/SiteFooter';
import SiteHeader from '@/components/SiteHeader';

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
        <section className="store-hero">
          <div className="page">
            <p className="crumbs">
              <a href="https://bdaey.com">بدائي</a> / Bdaey Store
            </p>
            <h1>Bdaey Store</h1>
            <p className="lede-large">
              نظام لمحل الملابس: متجر أونلاين، كاشير، مخزون، وشحن. بالشهر.
            </p>
            <div className="btn-row">
              <Link className="btn" href="/join">
                قولنا عن محلك
              </Link>
              <a className="btn btn-ghost" href="https://demo.store.bdaey.com">
                افتح الديمو
              </a>
            </div>
          </div>
        </section>

        <section className="section" id="features">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠١ / النظام</p>
              <h2>كل حاجة في النظام</h2>
              <p className="lede">
                كل جزء لوحده، وكلهم على حساب واحد. بتدفع على اللي بتستخدمه.
              </p>
            </div>

            <div className="features">
              {features.map((feature) => (
                <div className="feature" key={feature.title}>
                  <h3>{feature.title}</h3>
                  <p>{feature.body}</p>
                  {feature.tag ? <span className="tag">{feature.tag}</span> : null}
                </div>
              ))}
            </div>
          </div>
        </section>

        <section className="section" id="pricing">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٢ / السعر</p>
              <h2>بتدفع كام</h2>
            </div>

            <div className="price-block">
              <h2>400 جنيه في الشهر</h2>
              <ul className="price-lines">
                <li>2% على مبيعات الشهر بعد المرتجعات، بتتحسب آخر الشهر.</li>
                <li>فرعين أوفلاين داخلين في السعر. كل فرع زيادة 100 جنيه في الشهر.</li>
                <li>موديول فيسبوك 500 جنيه في الشهر، اختياري.</li>
                <li>أول شهر مجاني.</li>
              </ul>

              <div className="example">
                <p style={{ margin: 0 }}>
                  <strong>الـ2% بتتحسب إزاي:</strong> على مبيعات الشهر بعد المرتجعات، آخر الشهر. لو
                  بعت بـ10,000 جنيه ورجعت بضاعة بـ1,000، الحساب بيبقى على 9,000، والـ2% تبقى 180
                  جنيه.
                </p>
              </div>

              <p className="fine">
                مفيش كروت. الدفع تحويل أو إنستاباي، وبتأكده بنفسك. الاشتراك بيتجدد بالشهر أو بالسنة.
              </p>
            </div>
          </div>
        </section>

        <section className="section" id="start">
          <div className="page">
            <div className="section-head">
              <p className="section-label">٠٣ / البداية</p>
              <h2>تبدأ إزاي</h2>
            </div>

            <ol className="steps">
              {steps.map((step) => (
                <li key={step}>
                  <p>{step}</p>
                </li>
              ))}
            </ol>

            <div className="btn-row">
              <Link className="btn" href="/join">
                قولنا عن محلك
              </Link>
              <a className="btn btn-ghost" href="https://demo.store.bdaey.com">
                افتح الديمو
              </a>
            </div>

            <p className="store-note">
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
