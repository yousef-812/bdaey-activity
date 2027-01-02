import type { ReactNode } from 'react';
import type { Metadata, Viewport } from 'next';
import { Alexandria, IBM_Plex_Sans_Arabic, Inter } from 'next/font/google';

import './globals.css';

// Bdaey's three faces: Alexandria carries the headings, IBM Plex Sans Arabic carries everything
// read at speed, and Inter covers the Latin that sits inside the Arabic.
const alexandria = Alexandria({
  subsets: ['arabic', 'latin'],
  weight: ['400', '500', '600', '700'],
  variable: '--font-alexandria',
  display: 'swap',
});

const plexArabic = IBM_Plex_Sans_Arabic({
  subsets: ['arabic', 'latin'],
  weight: ['300', '400', '500', '600', '700'],
  variable: '--font-plex-arabic',
  display: 'swap',
});

const inter = Inter({
  subsets: ['latin'],
  variable: '--font-inter',
  display: 'swap',
});

const description =
  'بدائي تبني أنظمة متخصصة، وتشغّلها، وتبيع استخدامها بنظام الاشتراكات. وأول نظام في المنظومة هو Bdaey Store.';

export const metadata: Metadata = {
  metadataBase: new URL('https://bdaey.com'),
  title: {
    default: 'بدائي — نبني الأنظمة، ونشغّلها، وننمو مع عملائنا',
    template: '%s — بدائي',
  },
  description,
  applicationName: 'بدائي',
  openGraph: {
    type: 'website',
    locale: 'ar_EG',
    siteName: 'بدائي',
    title: 'بدائي — نبني الأنظمة، ونشغّلها، وننمو مع عملائنا',
    description,
  },
};

// Without this a phone lays the page out at a desktop width and scales it down.
export const viewport: Viewport = {
  width: 'device-width',
  initialScale: 1,
  themeColor: '#2B174A',
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html
      lang="ar"
      dir="rtl"
      className={`${alexandria.variable} ${plexArabic.variable} ${inter.variable}`}
    >
      <body>{children}</body>
    </html>
  );
}
