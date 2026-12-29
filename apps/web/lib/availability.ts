import type { CartLine } from './cart';

/** What a product page told us about the thing in a cart line. */
export type VariantAvailability = {
  variants: { id: string; available: boolean }[];
};

/**
 * Which lines in a cart can no longer be bought.
 *
 * Kept out of the component on purpose: the rule is about the cart and the shop, not about how
 * the line looks, and it has to keep working when the screen is redesigned. A line whose product
 * the shop did not answer for is not counted as unavailable - a failed request is not an empty
 * shelf, and the checkout refuses anything that really ran out.
 */
export function unavailableVariantIds(
  lines: CartLine[],
  products: Record<string, VariantAvailability | null | undefined>,
): string[] {
  const out: string[] = [];

  for (const line of lines) {
    const product = products[line.slug];
    if (!product) {
      continue;
    }

    const variant = product.variants.find((candidate) => candidate.id === line.variantId);
    if (variant && !variant.available) {
      out.push(line.variantId);
    }
  }

  return out;
}
