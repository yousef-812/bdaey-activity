/**
 * A price as the shop shows it.
 *
 * Two decimals and the currency, built from the number itself rather than from Intl: the same
 * text on the server and in the browser, so a page that renders a price cannot disagree with
 * itself after hydration, and a shop whose prices are whole pounds does not show "٢٠٠" in one
 * place and "200" in another.
 */
export const CURRENCY = 'ج.م';

export function formatPrice(value: number): string {
  const amount = Number.isFinite(value) ? value : 0;
  return `${amount.toFixed(2)} ${CURRENCY}`;
}
