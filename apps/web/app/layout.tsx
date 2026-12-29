import type { ReactNode } from 'react';
import type { Viewport } from 'next';

import './globals.css';

export const metadata = {
  title: 'bdaey',
  description: 'bdaey builds systems and sells them as subscriptions.',
};

// Without this the phone lays the page out at a desktop width and scales it down, which is
// how a shop ends up with a product page whose price is cut off at the edge of the screen.
export const viewport: Viewport = {
  width: 'device-width',
  initialScale: 1,
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="ar" dir="rtl">
      <body>{children}</body>
    </html>
  );
}
