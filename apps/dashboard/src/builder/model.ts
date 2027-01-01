/**
 * The builder's model: the flat list of nodes the API saves, the palette that makes them, and
 * the small conversions between what the API sends and what the canvas draws.
 *
 * Nothing here touches React. A node is data, and every function here is pure, so the builder's
 * undo history and the tests can both rely on the same conversions.
 */

export type Node = {
  id: string;
  parentId: string | null;
  kind: 'container' | 'component';
  type: string;
  sort: number;
  enabled: boolean;
  settings: Record<string, unknown>;
};

export type Breakpoint = 'desktop' | 'mobile';

/** The page trees the shop can edit. The list is the API's, not the builder's. */
export type PageKey = 'home' | 'product' | 'listing';

type PageTree = { page: string; nodes: { id: string; parentId: string | null; kind: string; type: string; sort: number; enabled: boolean; settings: string }[] };

export const API = (import.meta.env.VITE_API_BASE as string | undefined) ?? '';

export const TYPE_LABELS: Record<string, string> = {
  row: 'صف',
  stack: 'عمود',
  grid: 'شبكة',
  hero: 'بانر',
  banner: 'بانر',
  text: 'نص',
  product_card: 'بطاقة منتج',
  gallery: 'معرض الصور',
  breadcrumb: 'مسار التنقل',
  filter_bar: 'شريط الفلاتر',
  sort_control: 'ترتيب',
  product_grid: 'شبكة منتجات',
  pagination: 'ترقيم الصفحات',
  category_row: 'أقسام',
  category_tile: 'قسم',
  footer_columns: 'تذييل',
  specs: 'مواصفات',
  accordion: 'أسئلة وأجوبة',
  buy_block: 'بلوك الشراء',
  sticky_buy: 'شريط الشراء السفلي',
};

export function labelOf(type: string): string {
  return TYPE_LABELS[type] ?? type;
}

export type PaletteItem = {
  type: string;
  label: string;
  kind: 'container' | 'component';
  /** The settings the node starts with, so a variant is a palette entry rather than a menu. */
  preset?: Record<string, unknown>;
};

export const PALETTE: PaletteItem[] = [
  { type: 'row', label: 'صف', kind: 'container' },
  { type: 'stack', label: 'عمود', kind: 'container' },
  { type: 'grid', label: 'شبكة', kind: 'container' },
  { type: 'hero', label: 'بانر بصورة', kind: 'component', preset: { variant: 'picture' } },
  { type: 'hero', label: 'بانر عريض', kind: 'component', preset: { variant: 'banner' } },
  { type: 'hero', label: 'بانر نصي', kind: 'component', preset: { variant: 'fallback' } },
  { type: 'text', label: 'نص', kind: 'component' },
  { type: 'gallery', label: 'معرض الصور', kind: 'component' },
  { type: 'product_card', label: 'بطاقة منتج', kind: 'component', preset: { variant: 'default' } },
  { type: 'product_card', label: 'بطاقة صغيرة', kind: 'component', preset: { variant: 'compact' } },
  { type: 'product_card', label: 'بطاقة كبيرة', kind: 'component', preset: { variant: 'feature' } },
  { type: 'breadcrumb', label: 'مسار التنقل', kind: 'component' },
  { type: 'filter_bar', label: 'شريط الفلاتر', kind: 'component' },
  { type: 'sort_control', label: 'ترتيب', kind: 'component' },
  { type: 'product_grid', label: 'شبكة منتجات', kind: 'component' },
  { type: 'pagination', label: 'ترقيم الصفحات', kind: 'component' },
  { type: 'category_row', label: 'أقسام', kind: 'component' },
  { type: 'category_tile', label: 'قسم', kind: 'component' },
  { type: 'footer_columns', label: 'تذييل', kind: 'component' },
  { type: 'specs', label: 'مواصفات', kind: 'component' },
  { type: 'accordion', label: 'أسئلة وأجوبة', kind: 'component' },
  { type: 'buy_block', label: 'بلوك الشراء', kind: 'component' },
  { type: 'sticky_buy', label: 'شريط الشراء السفلي', kind: 'component' },
];

export function newId(): string {
  // A UUID the database will accept, made here because a child has to name its parent before
  // either of them exists.
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = [...bytes].map((byte) => byte.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

export function toNodes(tree: PageTree): Node[] {
  return tree.nodes.map((node) => ({
    id: node.id,
    parentId: node.parentId,
    kind: node.kind === 'container' ? 'container' : 'component',
    type: node.type,
    sort: node.sort,
    enabled: node.enabled,
    settings: safeParse(node.settings),
  }));
}

export function safeParse(raw: string): Record<string, unknown> {
  try {
    const parsed = JSON.parse(raw || '{}');
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

export function toWire(nodes: Node[]) {
  return nodes.map((node) => ({
    id: node.id,
    parentId: node.parentId,
    kind: node.kind,
    type: node.type,
    sort: node.sort,
    enabled: node.enabled,
    settings: node.settings,
  }));
}

export function itemsOf(settings: Record<string, unknown>): Record<string, unknown>[] {
  const items = settings.items;
  if (!Array.isArray(items)) {
    return [];
  }
  return items.map((item) => (item && typeof item === 'object' ? (item as Record<string, unknown>) : {}));
}

export function str(settings: Record<string, unknown>, key: string, fallback = ''): string {
  const value = settings[key];
  return typeof value === 'string' ? value : fallback;
}

export function num(settings: Record<string, unknown>, key: string, fallback: number): number {
  const value = settings[key];
  return typeof value === 'number' && Number.isFinite(value) ? value : fallback;
}

/** The layout a node wears at one width: its own values for that breakpoint, else the base. */
export function layoutFor(node: Node, breakpoint: Breakpoint): Record<string, unknown> {
  const layout = node.settings.layout;
  const base = node.settings;
  const perBreakpoint =
    layout && typeof layout === 'object' ? ((layout as Record<string, unknown>)[breakpoint] as Record<string, unknown> | undefined) : undefined;
  return { ...base, ...(perBreakpoint ?? {}) };
}
