/** A month said the way a shop owner would say it: "November 2026", never 2026-11-01. */

const NAMES = [
  'January', 'February', 'March', 'April', 'May', 'June',
  'July', 'August', 'September', 'October', 'November', 'December',
];

/** "2026-11-01" or "2026-11" as "November 2026". Anything else is returned untouched. */
export function monthInWords(value: string): string {
  const match = /^(\d{4})-(\d{2})/.exec(value);
  if (match === null) {
    return value;
  }

  const month = Number(match[2]);
  return month >= 1 && month <= 12 ? `${NAMES[month - 1]} ${match[1]}` : value;
}

/** The value a month input takes: "2026-11". */
export function monthInputValue(value: string): string {
  const match = /^(\d{4})-(\d{2})/.exec(value);
  return match === null ? '' : `${match[1]}-${match[2]}`;
}

/** The words beside a version: when it started, or when it will start. */
export function termsTiming(effectiveMonth: string, now = new Date()): string {
  const thisMonth = `${now.getUTCFullYear()}-${String(now.getUTCMonth() + 1).padStart(2, '0')}`;
  const month = monthInputValue(effectiveMonth);

  if (month === thisMonth) {
    return 'in force now';
  }

  return month < thisMonth ? `in force since ${monthInWords(month)}` : `starts ${monthInWords(month)}`;
}
