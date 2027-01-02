import type { CSSProperties } from 'react';

import { ProductCard } from './ProductCard';
import { formatPrice } from './money';
import type { StoreCategory, StoreProduct } from './storefront';

/**
 * The shop's page, rendered from the tree the builder saved.
 *
 * A node is either a container that holds other nodes or a component that draws something. The
 * renderer knows the component types and nothing else: a node that is switched off is skipped, a
 * container with nothing left in it is skipped too, so neither ever reaches the DOM. That is the
 * whole contract, and it is why the same tree can be drawn by the editor and by the shop.
 */

export type PageNodeView = {
  id: string;
  parentId: string | null;
  kind: string;
  type: string;
  sort: number;
  enabled: boolean;
  settings: string;
};

/** A caller-supplied wrapper around one rendered node: the editor's handles live here. */
export type NodeWrapper = (node: PageTreeNode, content: React.ReactNode) => React.ReactNode;

export type PageTreeView = {
  page: string;
  nodes: PageNodeView[];
};

export type PageTreeNode = Omit<PageNodeView, 'settings'> & {
  settings: Record<string, unknown>;
  children: PageTreeNode[];
};

function readSettings(node: PageNodeView): Record<string, unknown> {
  try {
    const parsed = JSON.parse(node.settings || '{}');
    return parsed && typeof parsed === 'object' ? (parsed as Record<string, unknown>) : {};
  } catch {
    return {};
  }
}

/** The flat rows the API returns, turned into the tree the renderer walks. */
export function buildTree(nodes: PageNodeView[]): PageTreeNode[] {
  const byId = new Map<string, PageTreeNode>();
  for (const node of nodes) {
    byId.set(node.id, { ...node, settings: readSettings(node), children: [] });
  }

  const roots: PageTreeNode[] = [];
  for (const node of byId.values()) {
    const parent = node.parentId ? byId.get(node.parentId) : undefined;
    if (parent) {
      parent.children.push(node);
    } else if (!node.parentId) {
      roots.push(node);
    }
  }

  const sortDeep = (list: PageTreeNode[]) => {
    list.sort((a, b) => a.sort - b.sort);
    for (const node of list) {
      sortDeep(node.children);
    }
  };
  sortDeep(roots);

  return roots;
}

function text(value: unknown, fallback = ''): string {
  return typeof value === 'string' ? value : fallback;
}

function number(value: unknown, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : fallback;
}

/**
 * A container's layout, at both widths.
 *
 * Layout is written per breakpoint - `settings.layout.desktop` and `settings.layout.mobile` - and
 * content is not, so one node is laid out twice: phone first, then the wider screen. What the
 * owner has not set for the phone collapses: a grid of N becomes one column, two for a four-up
 * row, and a row stacks. An unset phone layout must never render the desktop arrangement squeezed
 * into 390px, and an owner's own phone values still win over that default.
 */
function containerLayout(settings: Record<string, unknown>): { className: string; style: CSSProperties } {
  const layout = (settings.layout ?? {}) as Record<string, Record<string, unknown>>;
  const desktopLayout = layout.desktop ?? {};
  const mobileLayout = layout.mobile ?? {};

  const gap = number(desktopLayout.gap, number(settings.gap, 16));
  const padding = number(desktopLayout.padding, number(settings.padding, 0));
  const desktopDirection = text(desktopLayout.direction, text(settings.direction, 'vertical'));
  const mobileDirection = text(mobileLayout.direction, desktopDirection);
  const desktopColumns = number(desktopLayout.columns, number(settings.columns, 0));
  // Only a value the owner set for the phone counts as one; anything else is the default below,
  // never the desktop count inherited through the base settings.
  const mobileColumns = number(mobileLayout.columns, 0);

  const vars: Record<string, string> = {
    '--page-gap': `${gap}px`,
    '--page-padding': `${padding}px`,
  };

  if (desktopDirection === 'grid' || mobileDirection === 'grid' || desktopColumns > 0 || mobileColumns > 0) {
    const wide = desktopColumns > 0 ? desktopColumns : 2;
    const phone = mobileColumns > 0 ? mobileColumns : wide >= 4 ? 2 : 1;
    return {
      className: 'page-container page-grid',
      style: { ...vars, '--page-cols': String(wide), '--page-cols-phone': String(phone) } as CSSProperties,
    };
  }

  const wrap = settings.wrap === true || desktopLayout.wrap === true ? 'wrap' : 'nowrap';
  return {
    className: `page-container ${desktopDirection === 'horizontal' ? 'page-row' : 'page-col'}`,
    style: { ...vars, '--page-wrap': wrap } as CSSProperties,
  };
}

/** Every product a card node can ask for, fetched once, so the walk itself stays synchronous. */
/** What the listing page is currently showing, as its address says. */
export type ListingView = {
  category?: string;
  sort?: string;
  page?: number;
};

export async function loadProducts(
  nodes: PageNodeView[],
  fetchProduct: (slug: string) => Promise<StoreProduct | null>,
  fetchCategoryProducts: (categoryId: string, limit: number) => Promise<StoreProduct[]>,
  categories: StoreCategory[],
  fetchAllProducts?: (limit: number) => Promise<StoreProduct[]>,
  listing?: ListingView,
  /** The product the page is for, so a node can say "this page's product" instead of a slug. */
  current?: string,
): Promise<Map<string, StoreProduct[]>> {
  const byNode = new Map<string, StoreProduct[]>();

  for (const node of nodes) {
    // A card shows a shelf of products; the buy block and the phone bar show the one product they
    // point at. Both look their product up by the node's id.
    const single =
      node.type === 'buy_block' || node.type === 'sticky_buy' || node.type === 'gallery';
    if (node.type !== 'product_card' && node.type !== 'product_grid' && !single) {
      continue;
    }

    const settings = readSettings(node);
    // A node that names a slug is tied to that product; a node bound to the page follows whatever
    // product the page is for, which is the only way one product page can serve every product.
    const slug =
      settings.bind === 'current' ? (current ?? '') : text(settings.product);
    const categorySlug = text(settings.category);
    // A card row shows a shelf; a grid is the listing page and has to show the catalogue, so its
    // cap is the page size rather than a row's worth.
    const cap = node.type === 'product_grid' ? 60 : 12;
    const count = Math.max(1, Math.min(number(settings.count, 1), cap));

    if (slug) {
      const product = await fetchProduct(slug);
      byNode.set(node.id, product ? [product] : []);
      continue;
    }

    if (single) {
      continue;
    }

    // A grid is the listing's shelf: it shows the category the address asks for, or everything
    // the shop sells when the address asks for nothing.
    const wanted = node.type === 'product_grid' ? categorySlug || listing?.category : categorySlug;
    if (wanted) {
      const category = categories.find((candidate) => candidate.slug === wanted);
      byNode.set(node.id, category ? await fetchCategoryProducts(category.id, count) : []);
      continue;
    }

    if (node.type === 'product_grid' && fetchAllProducts) {
      byNode.set(node.id, await fetchAllProducts(count));
    }

    // Last, a row that names the products it shows one by one. It runs after the category so a row
    // that says "this category" fills itself even when it still carries a product from before the
    // owner switched it; the shop's hand-picked rows ("وصل حديثاً") have no category and land here.
    const shelf = Array.isArray(settings.products)
      ? settings.products.filter((entry): entry is string => typeof entry === 'string' && entry.length > 0)
      : [];
    if (node.type === 'product_card' && shelf.length > 0) {
      const chosen: StoreProduct[] = [];
      for (const entry of shelf.slice(0, count)) {
        const product = await fetchProduct(entry);
        if (product) {
          chosen.push(product);
        }
      }
      byNode.set(node.id, chosen);
    }
  }

  return byNode;
}

export function PageTree({
  roots,
  products,
  categories,
  wrap,
  listing,
}: {
  roots: PageTreeNode[];
  products: Map<string, StoreProduct[]>;
  categories: StoreCategory[];
  wrap?: NodeWrapper;
  listing?: ListingView;
}) {
  return (
    <div className="page-tree">
      {roots.map((node) => (
        <Node
          key={node.id}
          node={node}
          products={products}
          categories={categories}
          wrap={wrap}
          listing={listing}
        />
      ))}
    </div>
  );
}

function Node({
  node,
  products,
  categories,
  wrap,
  listing,
}: {
  node: PageTreeNode;
  products: Map<string, StoreProduct[]>;
  categories: StoreCategory[];
  wrap?: NodeWrapper;
  listing?: ListingView;
}) {
  // A node switched off is not rendered, and neither is a container that has nothing left to
  // hold: an editor that leaves an empty frame behind should not leave a gap on the shop.
  if (!node.enabled) {
    return null;
  }

  if (node.kind === 'container') {
    const children = node.children
      .map((child) => ({
        child,
        rendered: (
          <Node
            key={child.id}
            node={child}
            products={products}
            categories={categories}
            wrap={wrap}
            listing={listing}
          />
        ),
      }))
      .filter(({ child }) => child.enabled);

    if (children.length === 0) {
      return null;
    }

    const layout = containerLayout(node.settings);
    const container = (
      <div className={layout.className} style={layout.style}>
        {children.map(({ rendered }) => rendered)}
      </div>
    );

    return wrap ? wrap(node, container) : container;
  }

  const rendered = renderComponent();

  return wrap ? wrap(node, rendered) : rendered;

  function renderComponent(): React.ReactNode {
  switch (node.type) {
    case 'text': {
      const value = text(node.settings.text);
      if (!value) {
        return null;
      }
      const size = text(node.settings.size, 'body');
      return (
        <p className={`page-text page-text-${size}`} style={{ margin: 0 }}>
          {value}
        </p>
      );
    }

    case 'banner':
    case 'hero': {
      const heading = text(node.settings.heading) || text(node.settings.line);
      const copy = text(node.settings.copy);
      const imageUrl = text(node.settings.imageUrl);
      const label = text(node.settings.buttonLabel);
      const href = text(node.settings.buttonHref);
      if (!heading && !copy && !imageUrl) {
        return null;
      }
      // Three heroes, one component: a picture with the words under it, a wide banner with the
      // words on the picture, and words alone. The variant is a setting, so the same node can be
      // switched without the owner losing what they wrote.
      const variant = text(node.settings.variant, imageUrl ? 'picture' : 'fallback');
      return (
        <section className={`page-banner page-banner--${variant}`}>
          {imageUrl ? <img src={imageUrl} alt="" /> : null}
          <div className="page-banner-copy">
            {heading ? <h2>{heading}</h2> : null}
            {copy ? <p>{copy}</p> : null}
            {label && href ? (
              <a className="hero-button" href={href}>
                {label}
              </a>
            ) : null}
          </div>
        </section>
      );
    }

    case 'product_card': {
      const items = products.get(node.id) ?? [];
      if (items.length === 0) {
        return null;
      }
      // One card component, three weights: the shelf card, a compact one for a dense row, and a
      // feature card that gives one product the width of two on a wide screen. A row with a single
      // product is drawn as the feature card whatever it was set to: a lone small card in a
      // four-column grid reads as a mistake, and a thin category is a normal thing for a shop.
      const variant = items.length === 1 ? 'feature' : text(node.settings.variant, 'default');
      return (
        <div className={`page-cards page-cards--${variant}`}>
          {items.map((product) => (
            <ProductCard key={product.id} product={product} />
          ))}
        </div>
      );
    }

    case 'category_row': {
      if (categories.length === 0) {
        return null;
      }
      return (
        <div className="page-category-row">
          {categories.map((category) => (
            <a key={category.id} className="page-category" href={`/shop?category=${category.slug}`}>
              {category.imageUrl ? <img src={category.imageUrl} alt="" /> : null}
              <span>{category.nameAr}</span>
            </a>
          ))}
        </div>
      );
    }

    case 'category_tile': {
      const slug = text(node.settings.category);
      const category = categories.find((candidate) => candidate.slug === slug);
      if (!category) {
        return null;
      }
      return (
        <a className="page-category" href={`/shop?category=${category.slug}`}>
          {category.imageUrl ? <img src={category.imageUrl} alt="" /> : null}
          <span>{category.nameAr}</span>
        </a>
      );
    }

    case 'footer_columns': {
      const columns = Array.isArray(node.settings.columns) ? node.settings.columns : [];
      if (columns.length === 0) {
        return null;
      }
      return (
        <footer className="page-footer">
          {columns.map((column, index) => {
            const entry = (column ?? {}) as Record<string, unknown>;
            const links = Array.isArray(entry.links) ? entry.links : [];
            return (
              <div key={index}>
                <h3>{text(entry.title)}</h3>
                <ul>
                  {links.map((link, linkIndex) => {
                    const item = (link ?? {}) as Record<string, unknown>;
                    return (
                      <li key={linkIndex}>
                        <a href={text(item.href, '#')}>{text(item.label)}</a>
                      </li>
                    );
                  })}
                </ul>
              </div>
            );
          })}
        </footer>
      );
    }

    case 'breadcrumb': {
      // Where the guest is, in links, so a listing is never a dead end.
      const trail = Array.isArray(node.settings.items) ? node.settings.items : [];
      const items = trail
        .map((entry) => (entry && typeof entry === 'object' ? (entry as Record<string, unknown>) : null))
        .filter((entry): entry is Record<string, unknown> => entry !== null)
        .map((entry) => ({ label: text(entry.label), href: text(entry.href) }))
        .filter((entry) => entry.label.length > 0);
      if (items.length === 0) {
        return null;
      }
      return (
        <nav className="page-breadcrumb" aria-label="breadcrumb">
          {items.map((entry, index) => (
            <span key={`${entry.label}-${index}`}>
              {entry.href ? <a href={entry.href}>{entry.label}</a> : <span>{entry.label}</span>}
              {index < items.length - 1 ? <em>/</em> : null}
            </span>
          ))}
        </nav>
      );
    }

    case 'filter_bar': {
      // The categories as chips, the chosen one lit. The links carry the sort so switching a
      // category does not throw the guest's sort away.
      if (categories.length === 0) {
        return null;
      }
      const active = listing?.category ?? text(node.settings.category);
      const sort = listing?.sort ? `&sort=${encodeURIComponent(listing.sort)}` : '';
      return (
        <div className="page-filter-bar">
          <a className={active ? 'page-chip' : 'page-chip page-chip--on'} href="/shop/all">
            {text(node.settings.allLabel, 'الكل')}
          </a>
          {categories.map((category) => (
            <a
              key={category.id}
              className={active === category.slug ? 'page-chip page-chip--on' : 'page-chip'}
              href={`/shop/all?category=${encodeURIComponent(category.slug)}${sort}`}
            >
              {category.nameAr}
            </a>
          ))}
        </div>
      );
    }

    case 'sort_control': {
      // Three orders, as links: the listing is rendered on the server, so a link is the whole
      // interaction and it survives a reload and a share.
      const configured = Array.isArray(node.settings.options) ? node.settings.options : [];
      const options = configured.length > 0
        ? configured.map((option) => text(option)).filter((option) => option.length > 0)
        : ['newest', 'price_asc', 'price_desc'];
      const active = listing?.sort ?? text(node.settings.sort, options[0]);
      const category = listing?.category
        ? `&category=${encodeURIComponent(listing.category)}`
        : '';
      const label = (value: string) =>
        value === 'price_asc' ? 'الأرخص أولًا' : value === 'price_desc' ? 'الأغلى أولًا' : 'الأحدث';
      return (
        <div className="page-sort">
          <span className="page-sort-label">{text(node.settings.label, 'ترتيب')}</span>
          {options.map((option) => (
            <a
              key={option}
              className={active === option ? 'page-sort-option page-sort-option--on' : 'page-sort-option'}
              href={`/shop/all?sort=${encodeURIComponent(option)}${category}`}
            >
              {label(option)}
            </a>
          ))}
        </div>
      );
    }

    case 'pagination': {
      // Page numbers as links. The count is the node's own setting because the tree does not
      // know how many products the shop has; a shop with one page renders nothing.
      const pages = Math.max(0, Math.min(number(node.settings.pages, 0), 50));
      if (pages <= 1) {
        return null;
      }
      const current = Math.max(1, Math.min(listing?.page ?? 1, pages));
      const query = (page: number) => {
        const parts = [`page=${page}`];
        if (listing?.category) {
          parts.push(`category=${encodeURIComponent(listing.category)}`);
        }
        if (listing?.sort) {
          parts.push(`sort=${encodeURIComponent(listing.sort)}`);
        }
        return `/shop/all?${parts.join('&')}`;
      };
      return (
        <nav className="page-pagination" aria-label="pagination">
          {current > 1 ? <a href={query(current - 1)}>السابق</a> : null}
          {Array.from({ length: pages }, (_, index) => index + 1).map((page) => (
            <a
              key={page}
              className={page === current ? 'page-page page-page--on' : 'page-page'}
              href={query(page)}
            >
              {page}
            </a>
          ))}
          {current < pages ? <a href={query(current + 1)}>التالي</a> : null}
        </nav>
      );
    }

    case 'product_grid': {
      const items = products.get(node.id) ?? [];
      if (items.length === 0) {
        return null;
      }
      const sort = listing?.sort ?? text(node.settings.sort, 'newest');
      const ordered = [...items].sort((left, right) => {
        if (sort === 'price_asc') {
          return left.price - right.price;
        }
        if (sort === 'price_desc') {
          return right.price - left.price;
        }
        return left.nameAr.localeCompare(right.nameAr, 'ar');
      });
      return (
        <div className="page-cards page-cards--grid">
          {ordered.map((product) => (
            <ProductCard key={product.id} product={product} />
          ))}
        </div>
      );
    }

    case 'specs': {
      // A spec list is label/value pairs, not prose: a row with neither is not a row.
      const items = Array.isArray(node.settings.items) ? node.settings.items : [];
      const rows = items
        .map((item) => (item ?? {}) as Record<string, unknown>)
        .filter((item) => text(item.label) || text(item.value));
      if (rows.length === 0) {
        return null;
      }
      return (
        <dl className="page-specs">
          {rows.map((item, index) => (
            <div key={index}>
              <dt>{text(item.label)}</dt>
              <dd>{text(item.value)}</dd>
            </div>
          ))}
        </dl>
      );
    }

    case 'accordion': {
      const items = Array.isArray(node.settings.items) ? node.settings.items : [];
      const rows = items
        .map((item) => (item ?? {}) as Record<string, unknown>)
        .filter((item) => text(item.title));
      if (rows.length === 0) {
        return null;
      }
      return (
        <div className="page-accordion">
          {rows.map((item, index) => (
            <details key={index} open={index === 0 && node.settings.firstOpen !== false}>
              <summary>{text(item.title)}</summary>
              {text(item.body) ? <p>{text(item.body)}</p> : null}
            </details>
          ))}
        </div>
      );
    }

    case 'sticky_buy': {
      // The phone's buy bar: price and the action, pinned to the bottom of the product page.
      const items = products.get(node.id) ?? [];
      const product = items[0];
      if (!product) {
        return null;
      }
      return (
        <div className="page-sticky-buy">
          <span className="page-sticky-price">{formatPrice(product.price)}</span>
          <button type="button" className="page-sticky-action">
            {text(node.settings.label, 'أضيفي للسلة')}
          </button>
        </div>
      );
    }

    case 'gallery': {
      // The product's photographs: one big picture, the rest as thumbnails that swap it. The
      // swapping is radio buttons and CSS, not script, so the gallery is a server component like
      // everything else in the tree and still works with no JavaScript.
      const items = products.get(node.id) ?? [];
      const product = items[0];
      const images = [product?.imageUrl, product?.hoverImageUrl]
        .filter((src): src is string => typeof src === 'string' && src.length > 0)
        .slice(0, 6);
      if (images.length === 0) {
        return null;
      }

      return (
        <div className="page-gallery">
          {images.map((src, index) => (
            <input
              key={`radio-${src}`}
              className="gallery-radio"
              type="radio"
              name={`gallery-${node.id}`}
              id={`gallery-${node.id}-${index}`}
              defaultChecked={index === 0}
              aria-label={`صورة ${index + 1}`}
            />
          ))}
          <div className="gallery-stage">
            {images.map((src) => (
              <div key={`slide-${src}`} className="gallery-slide">
                <img src={src} alt="" />
              </div>
            ))}
          </div>
          {images.length > 1 ? (
            <div className="gallery-thumbs">
              {images.map((src, index) => (
                <label key={`thumb-${src}`} className="gallery-thumb" htmlFor={`gallery-${node.id}-${index}`}>
                  <img src={src} alt="" />
                </label>
              ))}
            </div>
          ) : null}
        </div>
      );
    }

    case 'buy_block': {
      // The buy block is the product page's decision point: price, delivery promise, the variant
      // chips, a quantity, and the two actions the reference shop puts side by side.
      const items = products.get(node.id) ?? [];
      const product = items[0];
      if (!product) {
        return null;
      }
      const delivery = text(node.settings.delivery);
      const options = product.optionValues ?? [];
      return (
        <section className="page-buy">
          <h1 className="page-buy-title">{product.nameAr}</h1>
          {product.description ? (<p className="page-buy-description">{product.description}</p>) : null}
          <p className="page-buy-price">{formatPrice(product.price)}</p>
          {delivery ? <p className="page-buy-delivery">{delivery}</p> : null}
          {options.length > 0 ? (
            <div className="page-buy-sizes">
              {options.map((option) => (
                <span key={option}>{option}</span>
              ))}
            </div>
          ) : null}
          <div className="page-buy-actions">
            <button type="button" className="page-buy-add">
              أضيفي للسلة
            </button>
            <button type="button" className="page-buy-now">
              اشتري الآن
            </button>
          </div>
        </section>
      );
    }

    default:
      // A type the shop does not know how to draw yet is skipped rather than shown as raw JSON.
      return null;
  }
  }
}
