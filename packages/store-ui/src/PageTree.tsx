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
export async function loadProducts(
  nodes: PageNodeView[],
  fetchProduct: (slug: string) => Promise<StoreProduct | null>,
  fetchCategoryProducts: (categoryId: string, limit: number) => Promise<StoreProduct[]>,
  categories: StoreCategory[],
): Promise<Map<string, StoreProduct[]>> {
  const byNode = new Map<string, StoreProduct[]>();

  for (const node of nodes) {
    // A card shows a shelf of products; the buy block and the phone bar show the one product they
    // point at. Both look their product up by the node's id.
    const single =
      node.type === 'buy_block' || node.type === 'sticky_buy' || node.type === 'gallery';
    if (node.type !== 'product_card' && !single) {
      continue;
    }

    const settings = readSettings(node);
    const slug = text(settings.product);
    const categorySlug = text(settings.category);
    const count = Math.max(1, Math.min(number(settings.count, 1), 12));

    if (slug) {
      const product = await fetchProduct(slug);
      byNode.set(node.id, product ? [product] : []);
      continue;
    }

    if (single) {
      continue;
    }

    if (categorySlug) {
      const category = categories.find((candidate) => candidate.slug === categorySlug);
      byNode.set(node.id, category ? await fetchCategoryProducts(category.id, count) : []);
    }
  }

  return byNode;
}

export function PageTree({
  roots,
  products,
  categories,
  wrap,
}: {
  roots: PageTreeNode[];
  products: Map<string, StoreProduct[]>;
  categories: StoreCategory[];
  wrap?: NodeWrapper;
}) {
  return (
    <div className="page-tree">
      {roots.map((node) => (
        <Node key={node.id} node={node} products={products} categories={categories} wrap={wrap} />
      ))}
    </div>
  );
}

function Node({
  node,
  products,
  categories,
  wrap,
}: {
  node: PageTreeNode;
  products: Map<string, StoreProduct[]>;
  categories: StoreCategory[];
  wrap?: NodeWrapper;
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
        rendered: <Node key={child.id} node={child} products={products} categories={categories} wrap={wrap} />,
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
      // feature card that gives one product the width of two on a wide screen.
      const variant = text(node.settings.variant, 'default');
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
      // The product's photographs, big one first with the rest as thumbnails. The shop's own
      // gallery styles do the work, so the canvas and the product page draw the same picture.
      const items = products.get(node.id) ?? [];
      const product = items[0];
      const images = [product?.imageUrl, product?.hoverImageUrl].filter(
        (src): src is string => typeof src === 'string' && src.length > 0,
      );
      if (images.length === 0) {
        return null;
      }
      return (
        <div className="page-gallery">
          <div className="gallery-main">
            <img src={images[0]} alt="" />
          </div>
          {images.length > 1 ? (
            <div className="gallery-thumbs">
              {images.slice(1).map((src) => (
                <span key={src} className="gallery-thumb">
                  <img src={src} alt="" />
                </span>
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
