/**
 * The cart, in the browser.
 *
 * There are no cart tables and no server session: a cart belongs to the person holding the
 * phone, so it lives in their storage until they place the order, and the API never hears
 * about it. What the server does own is the arithmetic at checkout, which is why nothing here
 * decides a shipping fee or a total: the quote endpoint does that, and a price this file
 * carries is only what the page was told to show.
 *
 * Every function that changes a cart takes the lines it is given and returns new ones. That
 * keeps the rule testable without a browser, and keeps a stale tab from writing half an update.
 */

export const CART_STORAGE_KEY = 'bdaey.cart.v1';

/** The most of one variant a guest can ask for. The server checks stock; this stops a fat finger. */
export const MAX_LINE_QUANTITY = 20;

export type CartLine = {
  variantId: string;
  productId: string;
  slug: string;
  /** The product's name, as the buyer last saw it. */
  name: string;
  /** The chosen values, joined for display, such as "أحمر / L". */
  variantLabel: string;
  unitPrice: number;
  quantity: number;
  imageUrl?: string | null;
};

/** The smallest storage surface this file needs, so a test can pass a plain object. */
export type CartStorage = {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
};

function clampQuantity(quantity: number): number {
  if (!Number.isFinite(quantity)) {
    return 1;
  }

  const whole = Math.trunc(quantity);
  return Math.min(MAX_LINE_QUANTITY, Math.max(1, whole));
}

/** The cart as stored, or an empty one. Anything unreadable is treated as empty, never thrown. */
export function readCart(storage: CartStorage | null): CartLine[] {
  if (!storage) {
    return [];
  }

  const raw = storage.getItem(CART_STORAGE_KEY);
  if (!raw) {
    return [];
  }

  try {
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) {
      return [];
    }

    return parsed
      .filter((line): line is CartLine => {
        if (typeof line !== 'object' || line === null) {
          return false;
        }

        const candidate = line as Partial<CartLine>;
        return (
          typeof candidate.variantId === 'string'
          && typeof candidate.name === 'string'
          && typeof candidate.unitPrice === 'number'
          && typeof candidate.quantity === 'number'
        );
      })
      .map((line) => ({ ...line, quantity: clampQuantity(line.quantity) }));
  } catch {
    return [];
  }
}

export function writeCart(storage: CartStorage | null, lines: CartLine[]): void {
  if (!storage) {
    return;
  }

  storage.setItem(CART_STORAGE_KEY, JSON.stringify(lines));
}

/** Add a line, or raise the quantity of the line that is already there. */
export function addLine(lines: CartLine[], line: CartLine): CartLine[] {
  const quantity = clampQuantity(line.quantity);
  const existing = lines.find((candidate) => candidate.variantId === line.variantId);
  if (!existing) {
    return [...lines, { ...line, quantity }];
  }

  return lines.map((candidate) =>
    candidate.variantId === line.variantId
      ? { ...candidate, quantity: clampQuantity(candidate.quantity + quantity) }
      : candidate,
  );
}

/** Set a line's quantity; a quantity of zero or less removes the line. */
export function setQuantity(lines: CartLine[], variantId: string, quantity: number): CartLine[] {
  if (quantity <= 0) {
    return removeLine(lines, variantId);
  }

  return lines.map((line) =>
    line.variantId === variantId ? { ...line, quantity: clampQuantity(quantity) } : line,
  );
}

export function removeLine(lines: CartLine[], variantId: string): CartLine[] {
  return lines.filter((line) => line.variantId !== variantId);
}

/** How many things are in the cart, counting quantities. */
export function cartCount(lines: CartLine[]): number {
  return lines.reduce((total, line) => total + line.quantity, 0);
}

/** What the lines add up to at the prices the pages showed; the quote is what a buyer pays. */
export function cartSubtotal(lines: CartLine[]): number {
  return lines.reduce((total, line) => total + line.unitPrice * line.quantity, 0);
}
