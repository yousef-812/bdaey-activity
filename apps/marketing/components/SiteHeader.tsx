import Link from 'next/link';

import Mark from './Mark';

/**
 * The header both front doors share. On the brand page the links are anchors into the page; on the
 * store host they have to leave it, because the store host only serves the store, so `brand` turns
 * them into absolute links to bdaey.com.
 */
type SiteHeaderProps = {
  brand?: boolean;
};

const BRAND_URL = process.env.NEXT_PUBLIC_BRAND_URL ?? 'https://bdaey.com';

export default function SiteHeader({ brand = false }: SiteHeaderProps) {
  const home = brand ? BRAND_URL : '/';
  const link = (hash: string) => (brand ? `${BRAND_URL}/${hash}` : hash);

  return (
    <header className="site-header">
      <div className="page site-header-inner">
        <Link className="brand" href={home} aria-label="بديع — الصفحة الرئيسية">
          <Mark className="mark" />
          <span>
            <span className="brand-word">بديع</span>
            <span className="brand-latin">Bdaey</span>
          </span>
        </Link>

        <nav className="site-nav" aria-label="أقسام الصفحة">
          {brand ? (
            <>
              <a href={link('#story')}>الحكاية</a>
              <a href={link('#journey')}>الرحلة</a>
              <a href={link('#activities')}>الأنشطة</a>
              <a href={link('#gallery')}>المعرض</a>
              <a href={link('#contact')}>تواصل</a>
            </>
          ) : (
            <>
              <a href={`${BRAND_URL}/#story`}>عن بديع</a>
              <a href="#features">ما يفعله النظام</a>
              <a href="#pricing">السعر</a>
              <Link href="/join">ابدأ</Link>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}
