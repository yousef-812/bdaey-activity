import { useCallback, useEffect, useMemo, useRef, useState } from 'react';

import { API, headers } from '../api';
import { defaultsFor, type ShopShape } from './defaults';
import { newId, toNodes, toWire, type Breakpoint, type Node, type PageKey } from './model';

/**
 * The page builder's state: one flat list of nodes, the selection, the undo history, and the
 * calls that read and save it.
 *
 * This is a hook rather than a component because the bar that drives the builder lives in the
 * dashboard's shell, above the screen that draws it: the bar and the canvas have to read the same
 * state. `active` says whether this screen is the one on show, so a builder that is not being
 * looked at does not fetch a tree nobody will see.
 *
 * Everything edits one object - the flat list of nodes the API saves - and the canvas is a view
 * of it, never a second model. Undo and redo keep whole snapshots of that list, so a drag and a
 * settings change are undone the same way.
 *
 * Layout is per breakpoint, content is not: text, images, which products a card shows and whether
 * a node is on are the same at every width. Direction, gap, padding, columns and the order of
 * children live under `layout` and are written per breakpoint, falling back to the base values
 * already saved.
 */

type PageTree = { page: string; nodes: { id: string; parentId: string | null; kind: string; type: string; sort: number; enabled: boolean; settings: string }[] };

export type BuilderOptions = {
  /** Whether the builder is the screen on show. A screen that is not on show does not load. */
  active: boolean;
  /** The session is gone: the shell shows the sign-in form instead of the canvas. */
  onUnauthorized: () => void;
};

/**
 * What the shop already shows: its name, its home rows in order, and its categories. The builder
 * needs it to draw the page a shop has before the shop has ever built one.
 */
async function readShop(): Promise<ShopShape> {
  const [home, categories, catalogue] = await Promise.all([
    fetch(`${API}/api/store/home`, { credentials: 'include' }).then((response) =>
      response.ok ? response.json() : null,
    ),
    fetch(`${API}/api/store/categories`, { credentials: 'include' }).then((response) =>
      response.ok ? response.json() : null,
    ),
    fetch(`${API}/api/store/products?limit=100`, { credentials: 'include' }).then((response) =>
      response.ok ? response.json() : null,
    ),
  ]);

  const sections = Array.isArray(home?.sections) ? home.sections : [];
  const rows = sections.map((section: { title?: string | null; products?: { slug?: string }[] }) => ({
    title: section.title ?? null,
    products: (section.products ?? [])
      .map((product) => product.slug)
      .filter((slug): slug is string => typeof slug === 'string' && slug.length > 0),
  }));

  return {
    name: typeof home?.profile?.name === 'string' ? home.profile.name : '',
    rows: rows.filter((row: { products: string[] }) => row.products.length > 0),
    categories: Array.isArray(categories) ? categories : [],
    products: Array.isArray(catalogue?.items) ? catalogue.items : [],
  };
}

const PAGE_TITLES: Record<PageKey, string> = {
  home: 'الصفحة الرئيسية',
  product: 'صفحة المنتج',
  listing: 'صفحة القائمة',
};

export function useBuilder({ active, onUnauthorized }: BuilderOptions) {
  const [nodes, setNodes] = useState<Node[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [breakpoint, setBreakpoint] = useState<Breakpoint>('desktop');
  // The builder edits one page at a time: the home page and the product page are the same tree
  // with the same components, only the nodes differ.
  const [page, setPage] = useState<PageKey>('home');
  const [status, setStatus] = useState('جار التحميل…');
  // The shop itself, so the canvas draws this shop's products and categories rather than a
  // stand-in set: an owner judging their page on somebody else's photographs is judging the
  // wrong page.
  const [shop, setShop] = useState<ShopShape>({ name: '', rows: [], categories: [], products: [] });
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
  const dragTarget = useRef<string | null>(null);

  const load = useCallback(async () => {
    const response = await fetch(`${API}/api/store-settings/pages/${page}`, { credentials: 'include' });
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      setStatus(`تعذر التحميل (${response.status})`);
      return;
    }
    const tree = (await response.json()) as PageTree;
    const saved = toNodes(tree);
    const shopNow = await readShop();
    setShop(shopNow);
    if (saved.length > 0) {
      setNodes(saved);
      setStatus('محفوظ');
      return;
    }

    // Nothing built yet: the canvas shows the page the shop already has, as nodes. It is the
    // owner's to keep, reorder or switch off, and it becomes the shop's config on the first save.
    setNodes(defaultsFor(page, shopNow));
    setStatus('الصفحة الحالية - احفظ لتصبح صفحتك');
  }, [page, onUnauthorized]);

  useEffect(() => {
    if (active) {
      void load();
    }
  }, [active, load]);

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
      headers: headers(true),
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

  return {
    // what the shell's frame and bar need to know about this screen
    title: PAGE_TITLES[page],
    frameClass: review ? 'builder is-reviewing' : 'builder',
    // the tree
    nodes,
    page,
    setPage,
    selected,
    setSelected,
    selectedNode,
    breakpoint,
    setBreakpoint,
    dragging,
    setDragging,
    dragTarget,
    zoom,
    setZoom,
    review,
    setReview,
    status,
    past,
    future,
    commit,
    undo,
    redo,
    save,
    confirmed,
    staleConfirmation,
    confirmReview,
    addNode,
    updateSettings,
    updateLayout,
    move,
    reparent,
    remove,
    canvasWidth,
    canvasScale,
    shop,
  };
}

export type Builder = ReturnType<typeof useBuilder>;
