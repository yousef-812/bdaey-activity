import Link from 'next/link';

/**
 * The front door. The pricing page is its own piece of work and is not built here; this page
 * says what bdaey sells and points at the form, which is the one thing this app does today.
 */
export default function Home() {
  return (
    <main>
      <h1>bdaey</h1>
      <p>
        بنبني الأنظمة اللي بيشتغل عليها المحل الصغير: متجر أونلاين، كاشير، مخزون، شحن، وتسويق. كل خدمة
        بتتباع لوحدها، بالشهر.
      </p>
      <p className="muted">
        مفيش تسجيل من نفسك: بنكلمك الأول، وبعدين بنفتحلك المحل على عنوانه.
      </p>
      <p>
        <Link href="/join">قولنا عن محلك</Link>
      </p>
    </main>
  );
}
