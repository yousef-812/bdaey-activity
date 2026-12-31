import type { ReactNode } from 'react';
import type { Viewport } from 'next';

import { fetchStore } from '@/lib/api';
import type { StorePalette, StoreProfile } from '@/lib/storefront';

import './globals.css';
// The shop's components carry their own stylesheet, shared with the builder canvas.
import '@bdaey/store-ui/store.css';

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

/**
 * The palette as custom properties.
 *
 * This is the whole of a shop's look as far as the stylesheet is concerned: the six values are
 * written here and every rule reads them, so a shop's colours are a data change and a design
 * direction is a change to this file and the stylesheet, never to a component. The values are the
 * ones the API derived - on-primary, text and surface are computed there, not taken from the
 * owner - so what a shop picks cannot make its own page unreadable.
 */
function paletteStyle(palette: StorePalette): Record<string, string> {
  return {
    '--color-primary': palette.primary,
    '--color-on-primary': palette.onPrimary,
    '--color-background': palette.background,
    '--color-surface': palette.surface,
    '--color-text': palette.text,
    '--color-muted': palette.muted,
  };
}

export default async function RootLayout({ children }: { children: ReactNode }) {
  const profile = await fetchStore<StoreProfile>('/api/store/profile', 60);
  const palette = profile?.palette ?? DEFAULT_PALETTE;

  return (
    <html lang="ar" dir="rtl" style={paletteStyle(palette) as React.CSSProperties}>
      <body className="store-ui">{children}</body>
    </html>
  );
}
