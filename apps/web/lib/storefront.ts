/**
 * The storefront's types, as the API answers them.
 *
 * They mirror the storefront contract on the server, which is deliberately narrower than the
 * staff one: no cost, no stock count, no draft product. A page that renders these cannot show
 * the shop's business even by accident.
 */

/** The six colours a storefront renders, as the API computed them from the shop's own picks. */
export type StorePalette = {
  primary: string;
  onPrimary: string;
  background: string;
  surface: string;
  text: string;
  muted: string;
};

export type StoreProfile = {
  name: string;
  /** The corrected palette. Absent on an older API; the stylesheet's defaults cover that. */
  palette?: StorePalette;
  logoKey?: string | null;
  whatsapp?: string | null;
  paymentInstructions?: string | null;
  returnPolicy?: string | null;
  pickupEnabled: boolean;
};

/** One product on a shelf. */
export type StoreProduct = {
  id: string;
  slug: string;
  nameAr: string;
  nameEn?: string | null;
  price: number;
  compareAtPrice?: number | null;
  available: boolean;
  imageUrl?: string | null;
};

/** One buyable variant: the thing a cart line points at. */
export type StoreVariant = {
  id: string;
  sku: string;
  price: number;
  compareAtPrice?: number | null;
  available: boolean;
  /** The option values this variant is, in the shop's option order. */
  values: string[];
};

/** One option and the values a buyer can pick from it. */
export type StoreOption = {
  name: string;
  values: string[];
};

/** A product as its own page shows it. */
export type StoreProductDetail = {
  id: string;
  slug: string;
  nameAr: string;
  nameEn?: string | null;
  descriptionAr?: string | null;
  descriptionEn?: string | null;
  variants: StoreVariant[];
  /** Paths the browser can load, such as /images/<key>; the edge sends them to the API. */
  images: string[];
  options: StoreOption[];
};

/** One block of the home page. */
export type StoreSection = {
  kind: string;
  title?: string | null;
  products: StoreProduct[];
};

export type StoreHome = {
  profile: StoreProfile;
  sections: StoreSection[];
};

/**
 * The variant a set of choices means.
 *
 * The API sends each variant's values in the shop's option order, and the picker sends its
 * choices in the same order, so the comparison is by value and not by position: a shop that
 * reorders its options must not silently point a buyer at the wrong variant.
 */
export function variantFor(
  variants: StoreVariant[],
  options: StoreOption[],
  chosen: string[],
): StoreVariant | undefined {
  if (options.length === 0) {
    return variants[0];
  }

  return variants.find((variant) => {
    if (variant.values.length !== chosen.length) {
      return false;
    }

    const left = [...variant.values].sort();
    const right = [...chosen].sort();
    return left.every((value, index) => value === right[index]);
  });
}
