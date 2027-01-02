/**
 * The handful of utility strings that repeat across more than one page.
 *
 * They are utilities, not a stylesheet: every value here is a Tailwind class that ends up in the
 * markup, and a page that needs something else writes the class inline. Keeping the four or five
 * that all three pages share in one place is the only reason this file exists.
 */

/** The page's measure: 76rem wide, with the same breathing room at every breakpoint. */
export const page = 'mx-auto w-full max-w-[76rem] px-[clamp(1.15rem,4vw,3rem)]';

/** A full section's vertical rhythm. */
export const section = 'py-[clamp(4rem,9vw,7.5rem)]';

/** The small gold label above a section heading, e.g. "٠١ / الحكاية". */
export const sectionLabel =
  'inline-flex items-center gap-[0.7rem] text-[0.78rem] font-semibold tracking-[0.12em] text-gold-ink';

/** The heading block at the top of a section. */
export const sectionHead = 'mb-[clamp(2rem,4vw,3.25rem)] flex max-w-[68ch] flex-col gap-[0.9rem]';

/** A section heading, and the lede under it. */
export const sectionHeading = 'text-[clamp(1.75rem,3.4vw,2.7rem)]';
export const lede = 'm-0 text-[1.03rem] text-muted';
export const ledeLarge = 'max-w-[68ch] text-[clamp(1.02rem,1.6vw,1.18rem)] leading-[1.9] text-muted';

/** Buttons. One base, three finishes. */
const buttonBase =
  'inline-flex items-center justify-center gap-[0.55rem] rounded-[0.35rem] border px-6 py-[0.85rem] text-[0.98rem] font-semibold no-underline transition-colors duration-150';

export const button = `${buttonBase} border-purple-900 bg-purple-900 text-ivory hover:border-purple-800 hover:bg-purple-800 hover:text-white`;
export const buttonGhost = `${buttonBase} border-line-strong bg-transparent text-purple-900 hover:border-purple-900 hover:bg-[rgb(43_23_74_/_0.06)] hover:text-purple-950`;
export const buttonGold = `${buttonBase} border-gold-400 bg-gold-400 text-purple-950 hover:border-gold-300 hover:bg-gold-300 hover:text-purple-950`;
export const buttonOnDark = `${buttonBase} border-[rgb(247_243_236_/_0.4)] bg-transparent text-ivory hover:border-gold-400 hover:bg-[rgb(247_243_236_/_0.1)] hover:text-white`;
export const buttonRow = 'mt-[1.9rem] flex flex-wrap gap-3';

/** The crumb line at the top of a page that is not the front door. */
export const crumbs = 'mb-[1.2rem] text-[0.82rem]';
