import Link from 'next/link';

import Mark from './Mark';

export default function SiteFooter() {
  const year = new Date().getFullYear();

  return (
    <footer className="site-footer">
      <div className="page">
        <div className="footer-inner">
          <div className="footer-brand">
            <Mark className="mark" />
            <span className="brand-word">بدائي</span>
          </div>

          <nav className="footer-links" aria-label="روابط">
            <Link href="/">الرئيسية</Link>
            <Link href="/store">بدائي ستور</Link>
            <Link href="/join">قولنا عن محلك</Link>
          </nav>

          <p className="footer-note">
            © {year} بدائي. النسخة الأولى: ما هو معلَّم بمسودة ينتظر كلمات بدائي.
          </p>
        </div>
      </div>
    </footer>
  );
}
