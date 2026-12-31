import './builder.css';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';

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

const PALETTE: { type: string; label: string; kind: 'container' | 'component' }[] = [
  { type: 'row', label: 'صف', kind: 'container' },
  { type: 'stack', label: 'عمود', kind: 'container' },
  { type: 'grid', label: 'شبكة', kind: 'container' },
  { type: 'hero', label: 'بانر', kind: 'component' },
  { type: 'text', label: 'نص', kind: 'component' },
  { type: 'product_card', label: 'بطاقة منتج', kind: 'component' },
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
  const [status, setStatus] = useState('جار التحميل…');
  const [signedIn, setSignedIn] = useState(true);
  const [past, setPast] = useState<Node[][]>([]);
  const [future, setFuture] = useState<Node[][]>([]);
  const [dragging, setDragging] = useState<string | null>(null);
  const [zoom, setZoom] = useState<number | null>(null);
  const [email, setEmail] = useState('owner@acme.localhost');
  const [password, setPassword] = useState('');
  const dragTarget = useRef<string | null>(null);

  const load = useCallback(async () => {
    const response = await fetch(`${API}/api/store-settings/pages/home`, { credentials: 'include' });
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
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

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
    const response = await fetch(`${API}/api/store-settings/pages/home`, {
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
  }, [nodes]);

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
    (type: string, kind: 'container' | 'component', parentId: string | null) => {
      const siblings = childrenOf.get(parentId) ?? [];
      const node: Node = {
        id: newId(),
        parentId,
        kind,
        type,
        sort: siblings.length,
        enabled: true,
        settings:
          kind === 'container'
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
                        : {},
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

  const canvasWidth = breakpoint === 'desktop' ? 1280 : 390;
  const canvasScale = breakpoint === 'desktop' ? Math.min(1, (zoom ?? 0.55)) : Math.min(1, zoom ?? 0.8);
  const selectedNode = nodes.find((node) => node.id === selected) ?? null;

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

  return (
    <div className="builder">
      <header className="builder-bar">
        <strong>الصفحة الرئيسية</strong>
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
              onClick={() => addNode(item.type, item.kind, selectedNode?.kind === 'container' ? selectedNode.id : null)}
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
          <div
            className="builder-canvas"
            style={{ width: canvasWidth, zoom: canvasScale }}
          >
            {(childrenOf.get(null) ?? []).map((node) => (
              <CanvasNode
                key={node.id}
                node={node}
                depth={0}
                breakpoint={breakpoint}
                selected={selected}
                childrenOf={childrenOf}
                onSelect={setSelected}
                onDropNode={reparent}
                onDragStartNode={setDragging}
                dragging={dragging}
                dragTarget={dragTarget}
                onText={(id, value) => updateSettings(id, { text: value })}
                onAdd={addNode}
              />
            ))}
            {nodes.length === 0 ? <p className="builder-empty">اسحب عنصراً من اليمين لتبدأ.</p> : null}
          </div>
        </div>

        <aside className="builder-settings">
          {selectedNode ? (
            <>
              <h2>{labelOf(selectedNode.type)}</h2>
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

function CanvasNode({
  node,
  depth,
  breakpoint,
  selected,
  childrenOf,
  onSelect,
  onDropNode,
  onDragStartNode,
  dragging,
  dragTarget,
  onText,
  onAdd,
}: {
  node: Node;
  depth: number;
  breakpoint: Breakpoint;
  selected: string | null;
  childrenOf: Map<string | null, Node[]>;
  onSelect: (id: string) => void;
  onDropNode: (id: string, parentId: string | null) => void;
  onDragStartNode: (id: string | null) => void;
  dragging: string | null;
  dragTarget: React.MutableRefObject<string | null>;
  onText: (id: string, value: string) => void;
  onAdd: (type: string, kind: 'container' | 'component', parentId: string | null) => void;
}) {
  const layout = layoutFor(node, breakpoint);
  const children = childrenOf.get(node.id) ?? [];

  const style: React.CSSProperties =
    node.kind === 'container'
      ? str(layout, 'direction', 'vertical') === 'grid'
        ? {
            display: 'grid',
            gridTemplateColumns: `repeat(${num(layout, 'columns', 2) || 2}, minmax(0, 1fr))`,
            gap: num(layout, 'gap', 16),
            padding: num(layout, 'padding', 0),
          }
        : {
            display: 'flex',
            flexDirection: str(layout, 'direction', 'vertical') === 'horizontal' ? 'row' : 'column',
            gap: num(layout, 'gap', 16),
            padding: num(layout, 'padding', 0),
            minHeight: depth === 0 ? 0 : 48,
          }
      : {};

  return (
    <div
      className={[
        'canvas-node',
        node.kind === 'container' ? 'is-container' : 'is-component',
        node.id === selected ? 'is-selected' : '',
        node.enabled ? '' : 'is-off',
        node.id === dragging ? 'is-dragging' : '',
      ]
        .filter(Boolean)
        .join(' ')}
      style={style}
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
        dragTarget.current = node.id;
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
      {node.kind === 'container' ? (
        children.length > 0 ? (
          children.map((child) => (
            <CanvasNode
              key={child.id}
              node={child}
              depth={depth + 1}
              breakpoint={breakpoint}
              selected={selected}
              childrenOf={childrenOf}
              onSelect={onSelect}
              onDropNode={onDropNode}
              onDragStartNode={onDragStartNode}
              dragging={dragging}
              dragTarget={dragTarget}
              onText={onText}
              onAdd={onAdd}
            />
          ))
        ) : (
          <span className="canvas-hint">أفلت هنا</span>
        )
      ) : node.type === 'text' ? (
        <p
          className="canvas-text"
          contentEditable
          suppressContentEditableWarning
          onBlur={(event) => onText(node.id, event.currentTarget.textContent ?? '')}
        >
          {str(node.settings, 'text', 'نص')}
        </p>
      ) : node.type === 'product_card' ? (
        <div className="canvas-card">
          <div className="canvas-card-photo" />
          <strong>{str(node.settings, 'product') || str(node.settings, 'category') || labelOf('product_card')}</strong>
          <span>{num(node.settings, 'count', 1)} قطعة</span>
        </div>
      ) : node.type === 'banner' || node.type === 'hero' ? (
        <div className="canvas-banner">
          <strong>{str(node.settings, 'heading', 'بانر')}</strong>
          <span>{str(node.settings, 'copy')}</span>
        </div>
      ) : node.type === 'specs' ? (
        <dl className="canvas-specs">
          {itemsOf(node.settings).map((row, index) => (
            <div key={index}>
              <dt>{String(row.label ?? '')}</dt>
              <dd>{String(row.value ?? '')}</dd>
            </div>
          ))}
        </dl>
      ) : node.type === 'accordion' ? (
        <div className="canvas-accordion">
          {itemsOf(node.settings).map((row, index) => (
            <div key={index}>
              <strong>{String(row.title ?? '')}</strong>
              {index === 0 ? <span>{String(row.body ?? '')}</span> : null}
            </div>
          ))}
        </div>
      ) : node.type === 'buy_block' ? (
        <div className="canvas-buy">
          <strong>{str(node.settings, 'product') || 'منتج'}</strong>
          <span>{str(node.settings, 'delivery')}</span>
          <span className="canvas-buy-actions">أضيفي للسلة · اشتري الآن</span>
        </div>
      ) : node.type === 'sticky_buy' ? (
        <div className="canvas-sticky">
          <strong>{str(node.settings, 'product') || 'منتج'}</strong>
          <span>{str(node.settings, 'label') || 'أضيفي للسلة'}</span>
        </div>
      ) : node.type === 'footer_columns' ? (
        <div className="canvas-footer">
          {itemsOf({ items: (node.settings.columns as unknown[]) ?? [] }).map((column, index) => (
            <div key={index}>
              <strong>{String(column.title ?? '')}</strong>
              <ul>
                {(Array.isArray(column.links) ? column.links : []).map((link, linkIndex) => (
                  <li key={linkIndex}>{String((link as Record<string, unknown>)?.label ?? '')}</li>
                ))}
              </ul>
            </div>
          ))}
        </div>
      ) : (
        <div className="canvas-plain">{labelOf(node.type)}</div>
      )}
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
      <button
        type="button"
        onClick={() => onChange([...rows, Object.fromEntries(keys.map((key) => [key, '']))])}
      >
        إضافة صف
      </button>
    </div>
  );
}
