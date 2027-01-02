import Link from 'next/link';

import Mark from './Mark';

/**
 * The header both front doors share. On the brand page the links are anchors into the page; on the
 * store host they have to leave it, because the store host only serves the store, so the store
 * variant points them at bdaey.com.
 */
type SiteHeaderProps = {
  variant?: 'brand' | 'store';
};

const BRAND_URL = process.env.NEXT_PUBLIC_BRAND_URL ?? 'https://bdaey.com';

export default function SiteHeader({ variant = 'brand' }: SiteHeaderProps) {
  const isStore = variant === 'store';

  return (
    <header className="site-header">
      <div className="page site-header-inner">
        <Link className="brand" href={isStore ? BRAND_URL : '/'} aria-label="بدائي — الصفحة الرئيسية">
          <Mark className="mark" />
          <span>
            <span className="brand-word">بدائي</span>
            <span className="brand-latin">Bdaey</span>
          </span>
        </Link>

        <nav className="site-nav" aria-label="أقسام الصفحة">
          {isStore ? (
            <>
              <a href={`${BRAND_URL}/#story`}>عن بدائي</a>
              <a href="#features">ما يفعله النظام</a>
              <a href="#pricing">السعر</a>
              <Link href="/join">ابدأ</Link>
            </>
          ) : (
            <>
              <a href="/#story">الحكاية</a>
              <a href="/#journey">الرحلة</a>
              <a href="/#activities">الأنشطة</a>
              <a href="/#gallery">المعرض</a>
              <a href="/#contact">تواصل</a>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}
