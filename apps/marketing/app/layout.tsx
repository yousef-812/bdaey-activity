import type { ReactNode } from 'react';
import type { Metadata, Viewport } from 'next';
import { Amiri, Cairo } from 'next/font/google';

import './globals.css';

// Bdaey's two faces, carried over from its earlier site: Amiri for the voice of the page, Cairo for
// everything you have to read quickly. Both are Arabic-first, so the Arabic sets the rhythm and the
// Latin sits under it.
const amiri = Amiri({
  subsets: ['arabic', 'latin'],
  weight: ['400', '700'],
  variable: '--font-amiri',
  display: 'swap',
});

const cairo = Cairo({
  subsets: ['arabic', 'latin'],
  variable: '--font-cairo',
  display: 'swap',
});

const description =
  'بدائي بيت واحد فيه عمل تجاري نقدمه للعملاء، وأنشطة خاصة بنا لا نبيعها. هذه الصفحة تحكي حكايته، ورحلته، وما يعمل عليه.';

export const metadata: Metadata = {
  metadataBase: new URL('https://bdaey.com'),
  title: {
    default: 'بدائي — أنظمة نصنعها، وأنشطة خاصة بنا',
    template: '%s — بدائي',
  },
  description,
  applicationName: 'بدائي',
  openGraph: {
    type: 'website',
    locale: 'ar_EG',
    siteName: 'بدائي',
    title: 'بدائي — أنظمة نصنعها، وأنشطة خاصة بنا',
    description,
  },
};

// Without this a phone lays the page out at a desktop width and scales it down, which is how
// a form ends up with its button off the edge of the screen.
export const viewport: Viewport = {
  width: 'device-width',
  initialScale: 1,
  themeColor: '#0E3A2C',
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="ar" dir="rtl" className={`${amiri.variable} ${cairo.variable}`}>
      <body>{children}</body>
    </html>
  );
}
