import Link from 'next/link';

import { page } from './styles';

/**
 * The header both front doors share. On the brand page the links are anchors into the page; on the
 * store host they have to leave it, because the store host only serves the store, so the store
 * variant points them at bdaey.com.
 *
 * The wordmark is type and nothing else. There is no drawn mark beside it.
 */
type SiteHeaderProps = {
  variant?: 'brand' | 'store';
};

const BRAND_URL = process.env.NEXT_PUBLIC_BRAND_URL ?? 'https://bdaey.com';

export default function SiteHeader({ variant = 'brand' }: SiteHeaderProps) {
  const isStore = variant === 'store';

  return (
    <header className="sticky top-0 z-20 border-b border-line bg-[rgb(247_243_236_/_0.92)] backdrop-blur-[10px]">
      <div
        className={`${page} flex min-h-[4.25rem] flex-wrap items-center justify-between gap-x-4 gap-y-[0.15rem] py-[0.55rem] pb-[0.45rem]`}
      >
        <Link
          className="flex shrink-0 items-center gap-[0.6rem] text-purple-900 no-underline"
          href={isStore ? BRAND_URL : '/'}
          aria-label="بدائي — الصفحة الرئيسية"
        >
          <span className="font-display text-[1.5rem] leading-none font-bold">بدائي</span>
          <span className="font-latin mt-[0.15rem] block text-[0.6rem] tracking-[0.32em] text-gold-ink uppercase">
            Bdaey
          </span>
        </Link>

        <nav
          className="flex w-full flex-wrap items-center gap-x-[1rem] gap-y-[0.35rem] text-[0.82rem] md:w-auto md:flex-nowrap md:gap-x-[clamp(0.9rem,2.4vw,1.9rem)] md:text-[0.92rem]"
          aria-label="أقسام الصفحة"
        >
          {isStore ? (
            <>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href={`${BRAND_URL}/#story`}>عن بدائي</a>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="#features">ما يفعله النظام</a>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="#pricing">السعر</a>
              <Link className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="/join">ابدأ</Link>
            </>
          ) : (
            <>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="/#story">الحكاية</a>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="/#journey">الرحلة</a>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="/#activities">الأنشطة</a>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="/#gallery">المعرض</a>
              <a className="border-b border-transparent py-1 text-muted no-underline hover:border-gold-400 hover:text-purple-900" href="/#contact">تواصل</a>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}
