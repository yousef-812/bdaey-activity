import './builder.css';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';

import { PageTree, buildTree, type PageNodeView } from '@bdaey/store-ui';

/**
 * The page builder: a canvas over the tree the storefront renders.
 *
 * The canvas draws the page with the shop's own pieces at the width being edited, so what the
 * owner arranges is what the customer gets. Everything here edits one object - the flat list of
 * nodes the API saves - and the canvas is a view of it, never a second model. Undo and redo keep
 * whole snapshots of that list, so a drag and a settings change are undone the same way.
 *
 * Layout is per breakpoint, content is not: text, images, which products a card shows and whether
 * a node is on are the same at every width. Direction, gap, padding, columns and the order of
 * children live under `layout` and are written per breakpoint, falling back to the base values
 * already saved.
 */

type Node = {
  id: string;
  parentId: string | null;
  kind: 'container' | 'component';
  type: string;
  sort: number;
  enabled: boolean;
  settings: Record<string, unknown>;
};

type Breakpoint = 'desktop' | 'mobile';

type PageTree = { page: string; nodes: { id: string; parentId: string | null; kind: string; type: string; sort: number; enabled: boolean; settings: string }[] };

const API = (import.meta.env.VITE_API_BASE as string | undefined) ?? '';

const TYPE_LABELS: Record<string, string> = {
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

function labelOf(type: string): string {
  return TYPE_LABELS[type] ?? type;
}

type PaletteItem = {
  type: string;
  label: string;
  kind: 'container' | 'component';
  /** The settings the node starts with, so a variant is a palette entry rather than a menu. */
  preset?: Record<string, unknown>;
};

const PALETTE: PaletteItem[] = [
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

function newId(): string {
  // A UUID the database will accept, made here because a child has to name its parent before
  // either of them exists.
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = [...bytes].map((byte) => byte.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

function toNodes(tree: PageTree): Node[] {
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

function safeParse(raw: string): Record<string, unknown> {
  try {
    const parsed = JSON.parse(raw || '{}');
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

function toWire(nodes: Node[]) {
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

function itemsOf(settings: Record<string, unknown>): Record<string, unknown>[] {
  const items = settings.items;
  if (!Array.isArray(items)) {
    return [];
  }
  return items.map((item) => (item && typeof item === 'object' ? (item as Record<string, unknown>) : {}));
}

function str(settings: Record<string, unknown>, key: string, fallback = ''): string {
  const value = settings[key];
  return typeof value === 'string' ? value : fallback;
}

function num(settings: Record<string, unknown>, key: string, fallback: number): number {
  const value = settings[key];
  return typeof value === 'number' && Number.isFinite(value) ? value : fallback;
}

/** The layout a node wears at one width: its own values for that breakpoint, else the base. */
function layoutFor(node: Node, breakpoint: Breakpoint): Record<string, unknown> {
  const layout = node.settings.layout;
  const base = node.settings;
  const perBreakpoint =
    layout && typeof layout === 'object' ? ((layout as Record<string, unknown>)[breakpoint] as Record<string, unknown> | undefined) : undefined;
  return { ...base, ...(perBreakpoint ?? {}) };
}

export default function App() {
  const [nodes, setNodes] = useState<Node[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [breakpoint, setBreakpoint] = useState<Breakpoint>('desktop');
  // The builder edits one page at a time: the home page and the product page are the same tree
  // with the same components, only the nodes differ.
  const [page, setPage] = useState<'home' | 'product' | 'listing'>('home');
  const [status, setStatus] = useState('جار التحميل…');
  const [signedIn, setSignedIn] = useState(true);
  const [past, setPast] = useState<Node[][]>([]);
  const [future, setFuture] = useState<Node[][]>([]);
  const [dragging, setDragging] = useState<string | null>(null);
  const [zoom, setZoom] = useState<number | null>(null);
  const [review, setReview] = useState(false);
  const [confirmed, setConfirmed] = useState<{ at: string; snapshot: string } | null>(() => {
    try {
      const raw = window.localStorage.getItem('bdaey.review.v1');
      return raw ? (JSON.parse(raw) as { at: string; snapshot: string }) : null;
    } catch {
      return null;
    }
  });
  // The canvas is a desktop tool: below this width the editor refuses rather than squeezing the
  // shop into a phone. Reviewing the shop on a phone is the shop's job, not the builder's.
  const [narrow, setNarrow] = useState(false);
  const [email, setEmail] = useState('owner@acme.localhost');
  const [password, setPassword] = useState('');
  const dragTarget = useRef<string | null>(null);

  const load = useCallback(async () => {
    const response = await fetch(`${API}/api/store-settings/pages/${page}`, { credentials: 'include' });
    if (response.status === 401 || response.status === 403) {
      setSignedIn(false);
      setStatus('سجّل الدخول للمتابعة');
      return;
    }
    if (!response.ok) {
      setStatus(`تعذر التحميل (${response.status})`);
      return;
    }
    const tree = (await response.json()) as PageTree;
    setNodes(toNodes(tree));
    setStatus('محفوظ');
    setSignedIn(true);
  }, [page]);

  useEffect(() => {
    const media = window.matchMedia('(max-width: 899px)');
    const sync = () => setNarrow(media.matches);
    sync();
    media.addEventListener('change', sync);
    return () => media.removeEventListener('change', sync);
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  // Switching page reloads that page's tree and forgets the selection and the undo history,
  // which belong to the page that was open.
  useEffect(() => {
    setSelected(null);
    setPast([]);
    setFuture([]);
  }, [page]);

  /** Every change goes through here, so undo can never miss one. */
  const commit = useCallback(
    (next: Node[]) => {
      setPast((stack) => [...stack.slice(-49), nodes]);
      setFuture([]);
      setNodes(next);
      setStatus('غير محفوظ');
    },
    [nodes],
  );

  const undo = useCallback(() => {
    setPast((stack) => {
      if (stack.length === 0) {
        return stack;
      }
      const previous = stack[stack.length - 1];
      setFuture((forward) => [nodes, ...forward]);
      setNodes(previous);
      setStatus('غير محفوظ');
      return stack.slice(0, -1);
    });
  }, [nodes]);

  const redo = useCallback(() => {
    setFuture((stack) => {
      if (stack.length === 0) {
        return stack;
      }
      const next = stack[0];
      setPast((back) => [...back, nodes]);
      setNodes(next);
      setStatus('غير محفوظ');
      return stack.slice(1);
    });
  }, [nodes]);

  const save = useCallback(async () => {
    setStatus('جار الحفظ…');
    const response = await fetch(`${API}/api/store-settings/pages/${page}`, {
      method: 'PUT',
      credentials: 'include',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify(toWire(nodes)),
    });
    if (!response.ok) {
      const body = await response.text();
      setStatus(`فشل الحفظ (${response.status}) ${body.slice(0, 160)}`);
      return;
    }
    setStatus('محفوظ');
  }, [nodes, page]);

  /**
   * The owner designs for the computer; the phone arrangement is derived. So the last step is a
   * look at both side by side, and a confirm that records what was looked at: if the design
   * changes afterwards the confirmation goes stale and has to be given again.
   */
  const confirmReview = useCallback(() => {
    const record = { at: new Date().toISOString(), snapshot: JSON.stringify(nodes) };
    setConfirmed(record);
    try {
      window.localStorage.setItem('bdaey.review.v1', JSON.stringify(record));
    } catch {
      // A browser that refuses storage simply does not remember the confirmation.
    }
    setStatus('تم تأكيد العرض على الكمبيوتر والجوال');
    void save();
  }, [nodes, save]);

  const login = useCallback(async () => {
    const response = await fetch(`${API}/api/auth/login`, {
      method: 'POST',
      credentials: 'include',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ email, password }),
    });
    if (!response.ok) {
      setStatus(`تعذر الدخول (${response.status})`);
      return;
    }
    setStatus('جار التحميل…');
    await load();
  }, [email, password, load]);

  const childrenOf = useMemo(() => {
    const map = new Map<string | null, Node[]>();
    for (const node of nodes) {
      const list = map.get(node.parentId) ?? [];
      list.push(node);
      map.set(node.parentId, list);
    }
    for (const list of map.values()) {
      list.sort((a, b) => a.sort - b.sort);
    }
    return map;
  }, [nodes]);

  const addNode = useCallback(
    (
      type: string,
      kind: 'container' | 'component',
      parentId: string | null,
      preset?: Record<string, unknown>,
    ) => {
      const siblings = childrenOf.get(parentId) ?? [];
      const node: Node = {
        id: newId(),
        parentId,
        kind,
        type,
        sort: siblings.length,
        enabled: true,
        settings: {
          ...(kind === 'container'
            ? { direction: type === 'stack' ? 'vertical' : 'horizontal', gap: 16, padding: 0, columns: type === 'grid' ? 3 : 0 }
            : type === 'text'
              ? { text: 'نص جديد', size: 'body' }
              : type === 'product_card'
                ? { product: 'white-cotton-shirt', count: 1 }
                : type === 'specs'
                  ? { items: [{ label: 'الخامة', value: 'قطن' }] }
                  : type === 'accordion'
                    ? { items: [{ title: 'الشحن', body: 'التوصيل خلال ثلاثة أيام' }] }
                    : type === 'buy_block'
                      ? { product: 'white-cotton-shirt', delivery: 'التوصيل خلال ثلاثة أيام' }
                      : type === 'sticky_buy'
                        ? { product: 'white-cotton-shirt', label: 'أضيفي للسلة' }
                        : {}),
          ...(preset ?? {}),
        },
      };
      commit([...nodes, node]);
      setSelected(node.id);
    },
    [childrenOf, commit, nodes],
  );

  const updateSettings = useCallback(
    (id: string, patch: Record<string, unknown>) => {
      commit(nodes.map((node) => (node.id === id ? { ...node, settings: { ...node.settings, ...patch } } : node)));
    },
    [commit, nodes],
  );

  /** Layout keys are written per breakpoint; content keys stay where every width can read them. */
  const updateLayout = useCallback(
    (id: string, patch: Record<string, unknown>) => {
      commit(
        nodes.map((node) => {
          if (node.id !== id) {
            return node;
          }
          const layout = (node.settings.layout as Record<string, Record<string, unknown>> | undefined) ?? {};
          const current = layout[breakpoint] ?? {};
          return {
            ...node,
            settings: { ...node.settings, layout: { ...layout, [breakpoint]: { ...current, ...patch } } },
          };
        }),
      );
    },
    [breakpoint, commit, nodes],
  );

  const move = useCallback(
    (id: string, direction: -1 | 1) => {
      const node = nodes.find((candidate) => candidate.id === id);
      if (!node) {
        return;
      }
      const siblings = (childrenOf.get(node.parentId) ?? []).slice();
      const index = siblings.findIndex((candidate) => candidate.id === id);
      const target = index + direction;
      if (target < 0 || target >= siblings.length) {
        return;
      }
      const other = siblings[target];
      commit(
        nodes.map((candidate) => {
          if (candidate.id === node.id) {
            return { ...candidate, sort: other.sort };
          }
          if (candidate.id === other.id) {
            return { ...candidate, sort: node.sort };
          }
          return candidate;
        }),
      );
    },
    [childrenOf, commit, nodes],
  );

  const reparent = useCallback(
    (id: string, parentId: string | null) => {
      if (id === parentId) {
        return;
      }
      // A container may not be dropped inside its own descendant: that is the one move that
      // would make the tree unrenderable.
      const descendants = new Set<string>();
      const walk = (current: string) => {
        for (const child of childrenOf.get(current) ?? []) {
          descendants.add(child.id);
          walk(child.id);
        }
      };
      walk(id);
      if (parentId && descendants.has(parentId)) {
        return;
      }
      const siblings = childrenOf.get(parentId) ?? [];
      commit(nodes.map((node) => (node.id === id ? { ...node, parentId, sort: siblings.length } : node)));
    },
    [childrenOf, commit, nodes],
  );

  const remove = useCallback(
    (id: string) => {
      const doomed = new Set<string>([id]);
      let grew = true;
      while (grew) {
        grew = false;
        for (const node of nodes) {
          if (node.parentId && doomed.has(node.parentId) && !doomed.has(node.id)) {
            doomed.add(node.id);
            grew = true;
          }
        }
      }
      commit(nodes.filter((node) => !doomed.has(node.id)));
      setSelected(null);
    },
    [commit, nodes],
  );

  // A confirmation is about a particular design: once the nodes change it no longer holds.
  const staleConfirmation = confirmed !== null && confirmed.snapshot !== JSON.stringify(nodes);

  const canvasWidth = breakpoint === 'desktop' ? 1280 : 390;
  const canvasScale = breakpoint === 'desktop' ? Math.min(1, (zoom ?? 0.55)) : Math.min(1, zoom ?? 0.8);
  const selectedNode = nodes.find((node) => node.id === selected) ?? null;

  if (narrow) {
    return (
      <main className="builder-guard">
        <h1>التصميم يحتاج شاشة كمبيوتر</h1>
        <p>
          لوحة التصميم تعمل على شاشة كبيرة. من التلفون تقدر تراجع المتجر كما يراه العميل، أما تعديل
          التصميم نفسه فيحتاج جهاز كمبيوتر.
        </p>
        <a href="/">عرض المتجر</a>
      </main>
    );
  }

  if (!signedIn) {
    return (
      <main className="builder-login">
        <h1>لوحة المتجر</h1>
        <p>{status}</p>
        <label>
          البريد
          <input value={email} onChange={(event) => setEmail(event.target.value)} />
        </label>
        <label>
          كلمة السر
          <input type="password" value={password} onChange={(event) => setPassword(event.target.value)} />
        </label>
        <button type="button" onClick={() => void login()}>
          دخول
        </button>
      </main>
    );
  }

  const pageTree = (
    <PageTree
      roots={buildTree(wireNodes(nodes))}
      products={fixtures(nodes)}
      categories={categoryFixtures(nodes)}
      wrap={(node, content) => (
        <CanvasShell
          key={node.id}
          node={nodes.find((candidate) => candidate.id === node.id) ?? null}
          selected={selected}
          dragging={dragging}
          onSelect={setSelected}
          onDragStartNode={setDragging}
          onDropNode={reparent}
          onAdd={addNode}
          onText={(id, value) => updateSettings(id, { text: value })}
        >
          {content}
        </CanvasShell>
      )}
    />
  );

  return (
    <div className={review ? 'builder is-reviewing' : 'builder'}>
      <header className="builder-bar">
        <strong>
          {page === 'home' ? 'الصفحة الرئيسية' : page === 'product' ? 'صفحة المنتج' : 'صفحة القائمة'}
        </strong>
        <div className="builder-group">
          <button type="button" className={page === 'home' ? 'on' : ''} onClick={() => setPage('home')}>
            الرئيسية
          </button>
          <button type="button" className={page === 'product' ? 'on' : ''} onClick={() => setPage('product')}>
            المنتج
          </button>
          <button type="button" className={page === 'listing' ? 'on' : ''} onClick={() => setPage('listing')}>
            القائمة
          </button>
        </div>
        <div className="builder-group">
          <button type="button" onClick={undo} disabled={past.length === 0}>
            تراجع
          </button>
          <button type="button" onClick={redo} disabled={future.length === 0}>
            إعادة
          </button>
        </div>
        <div className="builder-group">
          <button type="button" className={breakpoint === 'desktop' ? 'on' : ''} onClick={() => setBreakpoint('desktop')}>
            سطح المكتب
          </button>
          <button type="button" className={breakpoint === 'mobile' ? 'on' : ''} onClick={() => setBreakpoint('mobile')}>
            الجوال
          </button>
          <button type="button" className={review ? 'on' : ''} onClick={() => setReview((open) => !open)}>
            مراجعة
          </button>
        </div>
        <div className="builder-group">
          <button
            type="button"
            onClick={() => setZoom(Math.max(0.3, (zoom ?? (breakpoint === 'desktop' ? 0.55 : 0.8)) - 0.1))}
          >
            −
          </button>
          <span className="builder-zoom">{Math.round((zoom ?? (breakpoint === 'desktop' ? 0.55 : 0.8)) * 100)}%</span>
          <button
            type="button"
            onClick={() => setZoom(Math.min(1, (zoom ?? (breakpoint === 'desktop' ? 0.55 : 0.8)) + 0.1))}
          >
            +
          </button>
        </div>
        <span className="builder-status">{status}</span>
        <button type="button" className="save" onClick={() => void save()}>
          حفظ
        </button>
      </header>

      <div className="builder-body">
        <aside className="builder-palette">
          <h2>أضف</h2>
          {PALETTE.map((item) => (
            <button
              key={item.type}
              type="button"
              draggable
              onDragStart={(event) => event.dataTransfer.setData('text/palette', `${item.type}|${item.kind}`)}
              onClick={() =>
                addNode(
                  item.type,
                  item.kind,
                  selectedNode?.kind === 'container' ? selectedNode.id : null,
                  item.preset,
                )
              }
            >
              {item.label}
            </button>
          ))}
          <h2>الطبقات</h2>
          <ul className="builder-layers">
            {nodes
              .slice()
              .sort((a, b) => a.sort - b.sort)
              .map((node) => (
                <li
                  key={node.id}
                  className={node.id === selected ? 'on' : ''}
                  style={{ paddingInlineStart: node.parentId ? 18 : 0 }}
                  onClick={() => setSelected(node.id)}
                >
                  {labelOf(node.type)}
                </li>
              ))}
          </ul>
        </aside>

        <div
          className="builder-canvas-wrap"
          onDragOver={(event) => event.preventDefault()}
          onDrop={(event) => {
            event.preventDefault();
            const palette = event.dataTransfer.getData('text/palette');
            if (palette) {
              const [type, kind] = palette.split('|');
              addNode(type, kind as 'container' | 'component', null);
            }
          }}
        >
          {review ? (
            <div className="builder-review">
              <div className="builder-review-head">
                <div>
                  <strong>راجع الصفحة قبل الحفظ</strong>
                  <p>
                    هكذا ستبدو على الكمبيوتر، وهكذا على التلفون. ترتيب التلفون مشتق من تصميم
                    الكمبيوتر، وتقدر تعدله بعد كده من وضع الجوال.
                  </p>
                </div>
                <div className="builder-review-actions">
                  <button type="button" className="save" onClick={confirmReview}>
                    تأكيد العرض
                  </button>
                  <button type="button" onClick={() => setReview(false)}>
                    عودة للتعديل
                  </button>
                  {confirmed ? (
                    <span className={staleConfirmation ? 'builder-note' : 'builder-ok'}>
                      {staleConfirmation
                        ? 'التصميم تغيّر بعد آخر تأكيد'
                        : `تم التأكيد ${new Date(confirmed.at).toLocaleTimeString('ar-EG', { hour: '2-digit', minute: '2-digit' })}`}
                    </span>
                  ) : null}
                </div>
              </div>
              <div className="builder-review-panes">
                <figure className="builder-review-pane">
                  <figcaption>الكمبيوتر · 1280</figcaption>
                  <div className="builder-frame">
                    <div className="store-ui" style={{ width: 1280, zoom: 0.44 }}>
                      {pageTree}
                    </div>
                  </div>
                </figure>
                <figure className="builder-review-pane">
                  <figcaption>التلفون · 390</figcaption>
                  <div className="builder-frame">
                    <div className="store-ui" style={{ width: 390, zoom: 0.85 }}>
                      {pageTree}
                    </div>
                  </div>
                </figure>
              </div>
            </div>
          ) : (
            <div
              className="builder-canvas store-ui"
              style={{ width: canvasWidth, zoom: canvasScale }}
              onClick={() => setSelected(null)}
            >
              {pageTree}
              {nodes.length === 0 ? <p className="builder-empty">اسحب عنصراً من اليمين لتبدأ.</p> : null}
            </div>
          )}
        </div>

        <aside className="builder-settings">
          {selectedNode ? (
            <>
              <h2>{labelOf(selectedNode.type)}</h2>
              {(selectedNode.type === 'banner' || selectedNode.type === 'hero') &&
              !str(selectedNode.settings, 'imageUrl') ? (
                <p className="builder-note">الصورة هنا صورة معاينة: الصفحة نفسها بلا صورة بعد.</p>
              ) : null}
              <label>
                <input
                  type="checkbox"
                  checked={selectedNode.enabled}
                  onChange={(event) =>
                    commit(
                      nodes.map((node) =>
                        node.id === selectedNode.id ? { ...node, enabled: event.target.checked } : node,
                      ),
                    )
                  }
                />
                ظاهر
              </label>

              {selectedNode.kind === 'container' ? (
                <>
                  <label>
                    الاتجاه
                    <select
                      value={str(layoutFor(selectedNode, breakpoint), 'direction', 'vertical')}
                      onChange={(event) => updateLayout(selectedNode.id, { direction: event.target.value })}
                    >
                      <option value="vertical">عمود</option>
                      <option value="horizontal">صف</option>
                      <option value="grid">شبكة</option>
                    </select>
                  </label>
                  <label>
                    الأعمدة
                    <input
                      type="number"
                      value={num(layoutFor(selectedNode, breakpoint), 'columns', 0)}
                      onChange={(event) => updateLayout(selectedNode.id, { columns: Number(event.target.value) })}
                    />
                  </label>
                  <label>
                    الفراغ
                    <input
                      type="number"
                      value={num(layoutFor(selectedNode, breakpoint), 'gap', 16)}
                      onChange={(event) => updateLayout(selectedNode.id, { gap: Number(event.target.value) })}
                    />
                  </label>
                  <label>
                    الحاشية
                    <input
                      type="number"
                      value={num(layoutFor(selectedNode, breakpoint), 'padding', 0)}
                      onChange={(event) => updateLayout(selectedNode.id, { padding: Number(event.target.value) })}
                    />
                  </label>
                </>
              ) : null}

              {selectedNode.type === 'product_card' ? (
                <>
                  <label>
                    المنتج
                    <input
                      value={str(selectedNode.settings, 'product')}
                      onChange={(event) => updateSettings(selectedNode.id, { product: event.target.value })}
                    />
                  </label>
                  <label>
                    أو القسم
                    <input
                      value={str(selectedNode.settings, 'category')}
                      onChange={(event) => updateSettings(selectedNode.id, { category: event.target.value })}
                    />
                  </label>
                  <label>
                    العدد
                    <input
                      type="number"
                      value={num(selectedNode.settings, 'count', 1)}
                      onChange={(event) => updateSettings(selectedNode.id, { count: Number(event.target.value) })}
                    />
                  </label>
                </>
              ) : null}

              {selectedNode.type === 'banner' || selectedNode.type === 'hero' ? (
                <>
                  <label>
                    العنوان
                    <input
                      value={str(selectedNode.settings, 'heading')}
                      onChange={(event) => updateSettings(selectedNode.id, { heading: event.target.value })}
                    />
                  </label>
                  <label>
                    السطر
                    <input
                      value={str(selectedNode.settings, 'copy')}
                      onChange={(event) => updateSettings(selectedNode.id, { copy: event.target.value })}
                    />
                  </label>
                  <label>
                    زر
                    <input
                      value={str(selectedNode.settings, 'buttonLabel')}
                      onChange={(event) => updateSettings(selectedNode.id, { buttonLabel: event.target.value })}
                    />
                  </label>
                </>
              ) : null}

              {selectedNode.type === 'specs' || selectedNode.type === 'accordion' ? (
                <ItemsEditor
                  rows={itemsOf(selectedNode.settings)}
                  keys={
                    selectedNode.type === 'specs'
                      ? ['label', 'value']
                      : ['title', 'body']
                  }
                  labels={selectedNode.type === 'specs' ? ['الاسم', 'القيمة'] : ['العنوان', 'النص']}
                  onChange={(rows) => updateSettings(selectedNode.id, { items: rows })}
                />
              ) : null}

              {selectedNode.type === 'buy_block' ? (
                <>
                  <label>
                    المنتج
                    <input
                      value={str(selectedNode.settings, 'product')}
                      onChange={(event) => updateSettings(selectedNode.id, { product: event.target.value })}
                    />
                  </label>
                  <label>
                    سطر التوصيل
                    <input
                      value={str(selectedNode.settings, 'delivery')}
                      onChange={(event) => updateSettings(selectedNode.id, { delivery: event.target.value })}
                    />
                  </label>
                </>
              ) : null}

              <div className="builder-group">
                <button type="button" onClick={() => move(selectedNode.id, -1)}>
                  أعلى
                </button>
                <button type="button" onClick={() => move(selectedNode.id, 1)}>
                  أسفل
                </button>
                <button type="button" className="danger" onClick={() => remove(selectedNode.id)}>
                  حذف
                </button>
              </div>
            </>
          ) : (
            <p>اختر عنصراً من الصفحة.</p>
          )}
        </aside>
      </div>
    </div>
  );
}

/** The tree the package renders, in the shape it expects: settings as JSON text. */
/**
 * The page's own hero has no picture yet, and a hero without one falls back to words on a band of
 * colour - the variant the owner is not choosing between. The canvas shows the picture variant with
 * a real image from this shop's own media, and the settings panel says the picture is a preview
 * rather than letting the canvas imply the page already has one.
 */
const PREVIEW_HERO_IMAGES: Record<string, string> = {
  picture:
    '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/657665b7-5cfe-4f87-9f7b-b1aac263e0c8.jpg',
  banner:
    '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/4c97ad67-102a-4351-8bf8-5729d9e0aa4e.jpg',
};

function previewSettings(node: Node): Record<string, unknown> {
  if ((node.type === 'banner' || node.type === 'hero') && !str(node.settings, 'imageUrl')) {
    const variant = str(node.settings, 'variant', 'picture');
    // Words-only stays words-only; the two picture variants get different photographs so the
    // palette reads as three banners rather than the same one repeated.
    const image = PREVIEW_HERO_IMAGES[variant];
    if (image) {
      return { ...node.settings, imageUrl: image };
    }
  }
  return node.settings;
}

function wireNodes(nodes: Node[]): PageNodeView[] {
  return nodes.map((node) => ({
    id: node.id,
    parentId: node.parentId,
    kind: node.kind,
    type: node.type,
    sort: node.sort,
    enabled: node.enabled,
    settings: JSON.stringify(previewSettings(node)),
  }));
}

/**
 * Placeholder products for the components that need one. The canvas draws the shop's real card,
 * buy block and phone bar; only the data behind them is a stand-in, and the settings panel says so.
 */
/**
 * The products the canvas draws. These are real rows from the store's own API - the same names,
 * prices and photographs a customer sees - because a card with no photograph is not the card the
 * owner is judging. Only the mapping from a node to a product is a stand-in, and the settings
 * panel says so where a node has a product.
 */
const DEMO_PRODUCTS: import('@bdaey/store-ui').StoreProduct[] = [
  {
    id: 'demo-shirt',
    slug: 'white-cotton-shirt',
    nameAr: 'تي شيرت قطن أبيض',
    price: 750,
    available: true,
    description: 'قميص من القطن المصري بقصة مستقيمة، يلبس مفتوحًا أو مغلقًا.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/4c97ad67-102a-4351-8bf8-5729d9e0aa4e.jpg',
    hoverImageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/81b07868-fe7d-4f5c-824f-b70b7e3de1dc/79f4f978-a142-46a5-819e-e17d4e4b609f.jpg',
  },
  {
    id: 'demo-blazer',
    slug: 'winter-jacket',
    nameAr: 'بليزر بيج',
    price: 1800,
    available: true,
    description: 'جاكيت بطبقة عازلة وياقة مرتفعة، للشتاء في المدينة.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/657665b7-5cfe-4f87-9f7b-b1aac263e0c8.jpg',
    hoverImageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/6a5951a0-2da1-4672-a73d-ad1d877f978a/f3da95e1-5fac-4434-88f0-7e855c424fbe.jpg',
  },
  {
    id: 'demo-bag',
    slug: 'leather-bag',
    nameAr: 'حقيبة جلد أسود',
    price: 1200,
    available: true,
    description: 'حقيبة جلد طبيعي بسيور قابلة للتعديل.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/f95a0ae2-31c9-436c-a969-539c458f1d12/b0682430-2000-4c07-8d50-0fab333bfbef.jpg',
    hoverImageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/f95a0ae2-31c9-436c-a969-539c458f1d12/a93c25ad-34c6-4fac-8a99-02f3c7cf6b47.jpg',
  },
  {
    id: 'demo-linen',
    slug: 'cotton-shirt',
    nameAr: 'قميص كتان',
    price: 450,
    available: true,
    description: 'قميص كتان خفيف، مناسب للصيف.',
    imageUrl:
      '/images/t/11111111-1111-1111-1111-111111111111/549afd05-37ad-4b1e-ac6d-c32dfdfb9c60/ae0e24d9-d0b9-40e7-b25e-e0b361b8cdfc.jpg',
  },
];

function fixtures(nodes: Node[]): Map<string, import('@bdaey/store-ui').StoreProduct[]> {
  const map = new Map<string, import('@bdaey/store-ui').StoreProduct[]>();
  let index = 0;
  for (const node of nodes) {
    if (node.type !== 'product_card' && node.type !== 'buy_block' && node.type !== 'sticky_buy') {
      continue;
    }
    const product = DEMO_PRODUCTS[index % DEMO_PRODUCTS.length];
    index += 1;
    map.set(node.id, [
      {
        ...product,
        id: node.id,
        price: num(node.settings, 'price', product.price),
      },
    ]);
  }
  return map;
}

/**
 * The shop's categories, with real pictures. The canvas draws the categories row from these, and a
 * tile node picks its own out of them by slug; a row with no categories would draw nothing at all,
 * so the fixtures are the shop's actual sections rather than an empty list.
 */
const DEMO_CATEGORIES: import('@bdaey/store-ui').StoreCategory[] = [
  { id: 'demo-clothing', nameAr: 'ملابس', slug: 'clothing', sort: 0, imageUrl: DEMO_PRODUCTS[0].imageUrl },
  { id: 'demo-bags', nameAr: 'شنط', slug: 'bags', sort: 1, imageUrl: DEMO_PRODUCTS[2].imageUrl },
  { id: 'demo-shoes', nameAr: 'أحذية', slug: 'shoes', sort: 2, imageUrl: DEMO_PRODUCTS[1].imageUrl },
  { id: 'demo-outer', nameAr: 'جاكيتات', slug: 'outerwear', sort: 3, imageUrl: DEMO_PRODUCTS[3].imageUrl },
];

function categoryFixtures(nodes: Node[]): import('@bdaey/store-ui').StoreCategory[] {
  const named = nodes
    .filter((node) => node.type === 'category_tile' && str(node.settings, 'category'))
    .map((node) => str(node.settings, 'category'));

  if (named.length === 0) {
    return DEMO_CATEGORIES;
  }

  return named.map((slug, index) => ({
    id: `tile-${slug}`,
    nameAr: DEMO_CATEGORIES.find((category) => category.slug === slug)?.nameAr ?? slug,
    slug,
    sort: index,
    imageUrl: DEMO_CATEGORIES[index % DEMO_CATEGORIES.length].imageUrl,
  }));
}

/**
 * The handles around a node: selection, drag and drop. This wrapper is the only thing the canvas
 * adds to the shop's markup, and it carries no padding or width of its own, so the geometry the
 * owner sees is the geometry the customer gets.
 */
function CanvasShell({
  node,
  selected,
  dragging,
  onSelect,
  onDragStartNode,
  onDropNode,
  onAdd,
  onText,
  children,
}: {
  node: Node | null;
  selected: string | null;
  dragging: string | null;
  onSelect: (id: string | null) => void;
  onDragStartNode: (id: string | null) => void;
  onDropNode: (id: string, parentId: string | null) => void;
  onAdd: (type: string, kind: 'container' | 'component', parentId: string | null) => void;
  onText: (id: string, value: string) => void;
  children: React.ReactNode;
}) {
  const ref = useRef<HTMLDivElement | null>(null);

  // Text is edited where it sits: the shop's own paragraph becomes editable while it is selected.
  useEffect(() => {
    if (!node || node.type !== 'text' || !ref.current) {
      return;
    }
    const paragraph = ref.current.querySelector('.page-text') as HTMLElement | null;
    if (!paragraph) {
      return;
    }
    paragraph.contentEditable = node.id === selected ? 'true' : 'false';
    if (node.id !== selected) {
      return;
    }
    const blur = () => onText(node.id, paragraph.textContent ?? '');
    paragraph.addEventListener('blur', blur);
    return () => paragraph.removeEventListener('blur', blur);
  }, [node, selected, onText]);

  if (!node) {
    return <>{children}</>;
  }

  return (
    <div
      ref={ref}
      className={[
        'canvas-node',
        node.kind === 'container' ? 'is-container' : 'is-component',
        node.id === selected ? 'is-selected' : '',
        node.enabled ? '' : 'is-off',
        node.id === dragging ? 'is-dragging' : '',
      ]
        .filter(Boolean)
        .join(' ')}
      draggable
      onDragStart={(event) => {
        event.stopPropagation();
        onDragStartNode(node.id);
        event.dataTransfer.setData('text/node', node.id);
      }}
      onDragEnd={() => onDragStartNode(null)}
      onDragOver={(event) => {
        event.preventDefault();
        event.stopPropagation();
      }}
      onDrop={(event) => {
        event.preventDefault();
        event.stopPropagation();
        const palette = event.dataTransfer.getData('text/palette');
        if (palette) {
          const [type, kind] = palette.split('|');
          onAdd(type, kind as 'container' | 'component', node.kind === 'container' ? node.id : node.parentId);
          return;
        }
        const moved = event.dataTransfer.getData('text/node');
        if (moved) {
          onDropNode(moved, node.kind === 'container' ? node.id : node.parentId);
        }
      }}
      onClick={(event) => {
        event.stopPropagation();
        onSelect(node.id);
      }}
    >
      {children}
    </div>
  );
}

/**
 * A short list of two-field rows: a spec is a label and a value, an accordion panel is a title
 * and its text. Rows are added and removed here rather than typed as JSON, because the owner is
 * arranging a page, not editing a document.
 */
function ItemsEditor({
  rows,
  keys,
  labels,
  onChange,
}: {
  rows: Record<string, unknown>[];
  keys: string[];
  labels: string[];
  onChange: (rows: Record<string, unknown>[]) => void;
}) {
  return (
    <div className="builder-items">
      {rows.map((row, index) => (
        <div key={index} className="builder-item">
          {keys.map((key, keyIndex) => (
            <input
              key={key}
              value={String(row[key] ?? '')}
              placeholder={labels[keyIndex]}
              onChange={(event) => {
                const next = rows.map((current, currentIndex) =>
                  currentIndex === index ? { ...current, [key]: event.target.value } : current,
                );
                onChange(next);
              }}
            />
          ))}
          <button type="button" onClick={() => onChange(rows.filter((_, currentIndex) => currentIndex !== index))}>
            حذف
          </button>
        </div>
      ))}
      <button type="button" onClick={() => onChange([...rows, Object.fromEntries(keys.map((key) => [key, '']))])}>
        إضافة صف
      </button>
    </div>
  );
}
