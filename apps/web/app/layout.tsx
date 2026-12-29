import type { ReactNode } from 'react';

import './globals.css';

export const metadata = {
  title: 'bdaey',
  description: 'bdaey builds systems and sells them as subscriptions.',
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="ar" dir="rtl">
      <body>{children}</body>
    </html>
  );
}
