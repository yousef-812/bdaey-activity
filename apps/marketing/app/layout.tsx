import type { ReactNode } from 'react';
import type { Viewport } from 'next';

import './globals.css';

export const metadata = {
  title: 'bdaey',
  description: 'bdaey builds the systems a small shop runs on, and sells them by the month.',
};

// Without this a phone lays the page out at a desktop width and scales it down, which is how
// a form ends up with its button off the edge of the screen.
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
