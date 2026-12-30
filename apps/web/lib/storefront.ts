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

/** One line across the top of the shop, which a guest may dismiss. */
export type StoreAnnouncement = {
  text?: string | null;
  enabled: boolean;
};

/** The band at the top of the home page: an image, a line, or both. A button is optional. */
export type StoreHero = {
  imageKey?: string | null;
  /** The address the browser loads, worked out by the API. The page never builds one. */
  imageUrl?: string | null;
  line?: string | null;
  buttonLabel?: string | null;
  buttonHref?: string | null;
};

/** The band that gives a small catalogue a reason to exist. */
export type StoreEditorial = {
  imageKey?: string | null;
  imageUrl?: string | null;
  heading?: string | null;
  body?: string | null;
};

/** Copy-only promises: delivery, exchange, WhatsApp. */
export type StoreTrust = {
  lines: string[];
};

export type StoreSocial = {
  instagram?: string | null;
};

export type StoreDelivery = {
  estimate?: string | null;
};

/**
 * The parts of a shop's face that are not a colour. Every block is optional, and a shop that
 * sets none of them still gets a page that works: a section renders only when its block
 * carries something to render.
 */
export type StoreFace = {
  announcement?: StoreAnnouncement;
  hero?: StoreHero;
  editorial?: StoreEditorial;
  trust?: StoreTrust;
  social?: StoreSocial;
  delivery?: StoreDelivery;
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
  /** Absent on an older API; a page renders the plain version then. */
  face?: StoreFace;
};

/** A category a guest can browse. Staff own it; the shop only reads it. */
export type StoreCategory = {
  id: string;
  parentId?: string | null;
  nameAr: string;
  nameEn?: string | null;
  slug: string;
  sort: number;
  /** The category's own picture, or the first product photograph inside it. */
  imageUrl?: string | null;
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
  hoverImageUrl?: string | null;
  description?: string | null;
  optionValues?: string[] | null;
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
  /** The category the product belongs to, so its page can offer its own neighbours. */
  categoryId?: string | null;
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
