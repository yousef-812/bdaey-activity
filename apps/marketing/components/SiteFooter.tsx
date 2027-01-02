import Link from 'next/link';

import { page } from './styles';

export default function SiteFooter() {
  const year = new Date().getFullYear();

  return (
    <footer className="border-t border-line py-[2.5rem] pb-[3rem] text-[0.88rem] text-muted">
      <div className={page}>
        <div className="flex flex-wrap items-start justify-between gap-x-[2.5rem] gap-y-[1.5rem]">
          <div className="flex items-center gap-[0.6rem] text-purple-900">
            <span className="font-display text-[1.5rem] leading-none font-bold">بدائي</span>
          </div>

          <nav className="flex flex-wrap gap-x-[1.4rem] gap-y-[0.6rem]" aria-label="روابط">
            <Link className="text-muted no-underline hover:text-purple-900" href="/">الرئيسية</Link>
            <Link className="text-muted no-underline hover:text-purple-900" href="/story">الحكاية</Link>
            <Link className="text-muted no-underline hover:text-purple-900" href="/store">Bdaey Store</Link>
            <Link className="text-muted no-underline hover:text-purple-900" href="/join">قولنا عن محلك</Link>
          </nav>

          <p className="m-0 w-full border-t border-line pt-[1.4rem] text-[0.8rem] text-muted">
            © {year} بدائي. ما تبقّى: صور بدائي، وبريدها ورقمها.
          </p>
        </div>
      </div>
    </footer>
  );
}
