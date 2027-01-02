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
            <Link href="/story">الحكاية</Link>
            <Link href="/store">Bdaey Store</Link>
            <Link href="/join">قولنا عن محلك</Link>
          </nav>

          <p className="footer-note">
            © {year} بدائي. ما تبقّى: صور بدائي، وبريدها ورقمها.
          </p>
        </div>
      </div>
    </footer>
  );
}
