import { cookies } from 'next/headers';
import type { ReactNode } from 'react';
import type { Viewport } from 'next';

import { fetchStore } from '@/lib/api';
import type { StorePalette, StoreProfile } from '@/lib/storefront';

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

/** The stylesheet's own defaults, used when a shop has picked nothing or cannot be read. */
const DEFAULT_PALETTE: StorePalette = {
  primary: '#1f6f4a',
  onPrimary: '#ffffff',
  background: '#faf9f7',
  surface: '#ffffff',
  text: '#1b1b1b',
  muted: '#5c5c5c',
};

/** The directions the stylesheet carries. Anything else is no direction at all. */
const DIRECTIONS = new Set(['hadi', 'dafi', 'josus']);

/**
 * The shop's palette, as custom properties.
 *
 * These are the shop's own values as the API computed them, and every rule in the stylesheet reads
 * them. They are written as `--shop-*` and mapped to `--color-*` in the stylesheet, so a design
 * direction can override a colour without fighting an inline style.
 */
function paletteStyle(palette: StorePalette): Record<string, string> {
  return {
    '--shop-primary': palette.primary,
    '--shop-on-primary': palette.onPrimary,
    '--shop-background': palette.background,
    '--shop-surface': palette.surface,
    '--shop-text': palette.text,
    '--shop-muted': palette.muted,
  };
}

/**
 * The direction a page renders in, if any.
 *
 * This is a preview mechanism, so it is honoured in development only: in a production build the
 * cookie is ignored and a shop renders its own palette. A buyer must not be able to switch a
 * shop's look from a URL or a cookie.
 */
async function direction(): Promise<string | null> {
  if (process.env.NODE_ENV === 'production' && process.env.BDAEY_THEME_PREVIEW !== '1') {
    return null;
  }

  const chosen = (await cookies()).get('theme')?.value;
  return chosen && DIRECTIONS.has(chosen) ? chosen : null;
}

export default async function RootLayout({ children }: { children: ReactNode }) {
  const [profile, theme] = await Promise.all([
    fetchStore<StoreProfile>('/api/store/profile', 60),
    direction(),
  ]);

  const palette = profile?.palette ?? DEFAULT_PALETTE;

  return (
    <html
      lang="ar"
      dir="rtl"
      data-theme={theme ?? undefined}
      style={paletteStyle(palette) as React.CSSProperties}
    >
      <body>{children}</body>
    </html>
  );
}
