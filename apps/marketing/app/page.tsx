import Link from 'next/link';

/**
 * The pricing page, at the apex: what a shop pays, what it gets, how it starts, and one answer
 * about the 2%.
 *
 * The numbers here are the settled ones and they are the same numbers the terms table bills:
 * 400 a month, 2% of the month's sales after returns taken at the end of the month, two offline
 * branches included, 100 a month for each branch beyond those, and the Facebook module at 500 a
 * month if the shop wants it. If the terms ever change, this page changes with them.
 *
 * The demo button points at demo.store.bdaey.com, which is not live yet: the button is here so
 * the page is complete, and the host is the one it will answer on.
 */
export const metadata = {
  title: 'bdaey — نظام لمحل الملابس، بالشهر',
  description: 'متجر أونلاين وكاشير ومخزون وشحن لمحل الملابس، بـ400 جنيه في الشهر و2% على مبيعات الشهر.',
};

const included = [
  'صور ومقاسات ومخزون لكل مقاس.',
  'مخزون لكل فرع، والمتجر الأونلاين ليه مخزونه لوحده.',
  'الطلب من أول ما يتعمل لحد ما يتسلّم.',
  'مصاريف الشحن لكل محافظة، بتحددها بنفسك.',
  'كاشير للبيع في المحل، عشان الحساب يبقى واحد.',
  'تحويل أو إنستاباي، بتأكدها بنفسك. مفيش كروت.',
  'صفحات بترتبها بنفسك بالسحب.',
];

const steps = [
  'ابعتلنا اسم محلك واسمك ورقمك من الفورم.',
  'بنكلمك. لو اتفقنا، بنفتحلك المحل ونديك الدخول.',
  'تحط منتجاتك وتظبط صفحاتك، وتبدأ تبيع.',
];

export default function Home() {
  return (
    <main>
      <h1>bdaey</h1>
      <p className="lead">نظام لمحل الملابس: متجر أونلاين، كاشير، مخزون، وشحن. بالشهر.</p>

      <section className="price">
        <p className="price-main">400 جنيه في الشهر</p>
        <p>2% على مبيعات الشهر بعد المرتجعات، بتتحسب آخر الشهر.</p>
        <p>فرعين أوفلاين داخلين في السعر. كل فرع زيادة 100 جنيه في الشهر.</p>
        <p>موديول فيسبوك 500 جنيه في الشهر، اختياري.</p>
      </section>

      <div className="buttons">
        <Link className="button" href="/join">
          قولنا عن محلك
        </Link>
        <a className="button second" href="https://demo.store.bdaey.com">
          افتح الديمو
        </a>
      </div>

      <section>
        <h2>بتاخد إيه</h2>
        <ul>
          {included.map((item) => (
            <li key={item}>{item}</li>
          ))}
        </ul>
      </section>

      <section>
        <h2>تبدأ إزاي</h2>
        <ol>
          {steps.map((step) => (
            <li key={step}>{step}</li>
          ))}
        </ol>
      </section>

      <section>
        <h2>الـ2% بتتحسب إزاي</h2>
        <p>
          على مبيعات الشهر بعد المرتجعات، آخر الشهر. لو بعت بـ10,000 جنيه ورجعت بضاعة بـ1,000،
          الحساب بيبقى على 9,000، والـ2% تبقى 180 جنيه.
        </p>
      </section>
    </main>
  );
}
