/**
 * A price as the shop shows it, in one place.
 *
 * One function for every price on every screen, so the same amount cannot read two ways on one
 * page. Whole amounts lose the decimals ("450 ج.م"), anything with piastres keeps two
 * ("1,200.50 ج.م"): a shop that prices in whole pounds should not be shown ".00" everywhere, and
 * a shop that does not must never lose the part that matters.
 *
 * The thousands separator is written here rather than taken from Intl: the same text on the
 * server and in the browser, so a price cannot change under a buyer when the page hydrates, and
 * an Arabic locale cannot switch the digits out from under a number the shop typed.
 */
export const CURRENCY = 'ج.م';

export function formatPrice(value: number): string {
  const amount = Number.isFinite(value) ? value : 0;
  const whole = Math.round(Math.abs(amount) * 100) / 100;
  const [units, piastres] = whole.toFixed(2).split('.');
  const grouped = units.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  const sign = amount < 0 ? '-' : '';

  return piastres === '00'
    ? `${sign}${grouped} ${CURRENCY}`
    : `${sign}${grouped}.${piastres} ${CURRENCY}`;
}
