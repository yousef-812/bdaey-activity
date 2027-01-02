import { useEffect, useRef, useState } from 'react';

import { PageTree, buildTree, loadProducts } from '@bdaey/store-ui';
import type { StoreProduct } from '@bdaey/store-ui';

import { API } from '../api';
import { wireNodes } from './fixtures';
import { PALETTE, itemsOf, labelOf, layoutFor, num, str, type Node } from './model';
import type { Builder } from './useBuilder';

/**
 * The builder screen, in two pieces: the controls that belong in the dashboard's bar, and the
 * body that fills the window under it. Both read the same state, which the shell holds because
 * the bar sits above the screen.
 */

export function BuilderBar({ b }: { b: Builder }) {
  const zoomOf = (value: number | null) => value ?? (b.breakpoint === 'desktop' ? 0.55 : 0.8);

  return (
    <>
      <div className="builder-group">
        <button type="button" className={b.page === 'home' ? 'on' : ''} onClick={() => b.setPage('home')}>
          الرئيسية
        </button>
        <button type="button" className={b.page === 'product' ? 'on' : ''} onClick={() => b.setPage('product')}>
          المنتج
        </button>
        <button type="button" className={b.page === 'listing' ? 'on' : ''} onClick={() => b.setPage('listing')}>
          القائمة
        </button>
      </div>
      <div className="builder-group">
        <button type="button" onClick={b.undo} disabled={b.past.length === 0}>
          تراجع
        </button>
        <button type="button" onClick={b.redo} disabled={b.future.length === 0}>
          إعادة
        </button>
      </div>
      <div className="builder-group">
        <button
          type="button"
          className={b.breakpoint === 'desktop' ? 'on' : ''}
          onClick={() => b.setBreakpoint('desktop')}
        >
          سطح المكتب
        </button>
        <button
          type="button"
          className={b.breakpoint === 'mobile' ? 'on' : ''}
          onClick={() => b.setBreakpoint('mobile')}
        >
          الجوال
        </button>
        <button type="button" className={b.review ? 'on' : ''} onClick={() => b.setReview((open) => !open)}>
          مراجعة
        </button>
      </div>
      <div className="builder-group">
        <button type="button" onClick={() => b.setZoom(Math.max(0.3, zoomOf(b.zoom) - 0.1))}>
          −
        </button>
        <span className="builder-zoom">{Math.round(zoomOf(b.zoom) * 100)}%</span>
        <button type="button" onClick={() => b.setZoom(Math.min(1, zoomOf(b.zoom) + 0.1))}>
          +
        </button>
      </div>
      <span className="builder-status">{b.status}</span>
      <button type="button" className="save" onClick={() => void b.save()}>
        حفظ
      </button>
    </>
  );
}

export function BuilderBody({ b }: { b: Builder }) {
  // The canvas draws this shop's own catalogue. The tree renderer resolves a node to its products
  // through the same function the shop uses, so the canvas and the shop cannot disagree about
  // what a row shows - only about the frame around it.
  const shop = b.shop;
  const [products, setProducts] = useState<Map<string, StoreProduct[]>>(new Map());

  useEffect(() => {
    let live = true;
    void (async () => {
      const catalogue = shop.products ?? [];
      const bySlug = new Map(catalogue.map((product) => [product.slug, product]));
      const resolved = await loadProducts(
        wireNodes(b.nodes),
        async (slug) => bySlug.get(slug) ?? null,
        async (categoryId, limit) => {
          const response = await fetch(
            `${API}/api/store/products?category=${encodeURIComponent(categoryId)}&limit=${limit}`,
            { credentials: 'include' },
          );
          const body = response.ok ? await response.json() : null;
          return Array.isArray(body?.items) ? (body.items as StoreProduct[]) : [];
        },
        shop.categories,
        async (limit) => catalogue.slice(0, limit),
        undefined,
        // The canvas is the product page too: a block bound to "this page's product" draws the
        // first product in the catalogue, so the owner sees a real page rather than empty frames.
        catalogue[0]?.slug,
      );
      if (live) {
        setProducts(resolved);
      }
    })();
    return () => {
      live = false;
    };
  }, [b.nodes, shop]);

  const pageTree = (
    <PageTree
      roots={buildTree(wireNodes(b.nodes))}
      products={products}
      categories={shop.categories}
      wrap={(node, content) => (
        <CanvasShell
          key={node.id}
          node={b.nodes.find((candidate) => candidate.id === node.id) ?? null}
          selected={b.selected}
          dragging={b.dragging}
          onSelect={b.setSelected}
          onDragStartNode={b.setDragging}
          onDropNode={b.reparent}
          onAdd={b.addNode}
          onText={(id, value) => b.updateSettings(id, { text: value })}
        >
          {content}
        </CanvasShell>
      )}
    />
  );

  const selectedNode = b.selectedNode;

  return (
    <div className="builder-body">
      <aside className="builder-palette">
        <h2>أضف</h2>
        {PALETTE.map((item) => (
          <button
            key={item.label}
            type="button"
            draggable
            onDragStart={(event) => event.dataTransfer.setData('text/palette', `${item.type}|${item.kind}`)}
            onClick={() =>
              b.addNode(item.type, item.kind, selectedNode?.kind === 'container' ? selectedNode.id : null, item.preset)
            }
          >
            {item.label}
          </button>
        ))}
        <h2>الطبقات</h2>
        <ul className="builder-layers">
          {b.nodes
            .slice()
            .sort((a, b2) => a.sort - b2.sort)
            .map((node) => (
              <li
                key={node.id}
                className={node.id === b.selected ? 'on' : ''}
                style={{ paddingInlineStart: node.parentId ? 18 : 0 }}
                onClick={() => b.setSelected(node.id)}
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
            b.addNode(type, kind as 'container' | 'component', null);
          }
        }}
      >
        {b.review ? (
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
                <button type="button" className="save" onClick={b.confirmReview}>
                  تأكيد العرض
                </button>
                <button type="button" onClick={() => b.setReview(false)}>
                  عودة للتعديل
                </button>
                {b.confirmed ? (
                  <span className={b.staleConfirmation ? 'builder-note' : 'builder-ok'}>
                    {b.staleConfirmation
                      ? 'التصميم تغيّر بعد آخر تأكيد'
                      : `تم التأكيد ${new Date(b.confirmed.at).toLocaleTimeString('ar-EG', { hour: '2-digit', minute: '2-digit' })}`}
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
            style={{ width: b.canvasWidth, zoom: b.canvasScale }}
            onClick={() => b.setSelected(null)}
          >
            {pageTree}
            {b.nodes.length === 0 ? <p className="builder-empty">اسحب عنصراً من اليمين لتبدأ.</p> : null}
          </div>
        )}
      </div>

      <aside className="builder-settings">
        {selectedNode ? (
          <>
            <h2>{labelOf(selectedNode.type)}</h2>
            {(selectedNode.type === 'banner' || selectedNode.type === 'hero') && !str(selectedNode.settings, 'imageUrl') ? (
              <p className="builder-note">الصورة هنا صورة معاينة: الصفحة نفسها بلا صورة بعد.</p>
            ) : null}
            <label>
              <input
                type="checkbox"
                checked={selectedNode.enabled}
                onChange={(event) =>
                  b.commit(
                    b.nodes.map((node) =>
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
                    value={str(layoutFor(selectedNode, b.breakpoint), 'direction', 'vertical')}
                    onChange={(event) => b.updateLayout(selectedNode.id, { direction: event.target.value })}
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
                    value={num(layoutFor(selectedNode, b.breakpoint), 'columns', 0)}
                    onChange={(event) => b.updateLayout(selectedNode.id, { columns: Number(event.target.value) })}
                  />
                </label>
                <label>
                  الفراغ
                  <input
                    type="number"
                    value={num(layoutFor(selectedNode, b.breakpoint), 'gap', 16)}
                    onChange={(event) => b.updateLayout(selectedNode.id, { gap: Number(event.target.value) })}
                  />
                </label>
                <label>
                  الحاشية
                  <input
                    type="number"
                    value={num(layoutFor(selectedNode, b.breakpoint), 'padding', 0)}
                    onChange={(event) => b.updateLayout(selectedNode.id, { padding: Number(event.target.value) })}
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
                    onChange={(event) => b.updateSettings(selectedNode.id, { product: event.target.value })}
                  />
                </label>
                <label>
                  أو القسم
                  <input
                    value={str(selectedNode.settings, 'category')}
                    onChange={(event) => b.updateSettings(selectedNode.id, { category: event.target.value })}
                  />
                </label>
                <label>
                  العدد
                  <input
                    type="number"
                    value={num(selectedNode.settings, 'count', 1)}
                    onChange={(event) => b.updateSettings(selectedNode.id, { count: Number(event.target.value) })}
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
                    onChange={(event) => b.updateSettings(selectedNode.id, { heading: event.target.value })}
                  />
                </label>
                <label>
                  السطر
                  <input
                    value={str(selectedNode.settings, 'copy')}
                    onChange={(event) => b.updateSettings(selectedNode.id, { copy: event.target.value })}
                  />
                </label>
                <label>
                  زر
                  <input
                    value={str(selectedNode.settings, 'buttonLabel')}
                    onChange={(event) => b.updateSettings(selectedNode.id, { buttonLabel: event.target.value })}
                  />
                </label>
              </>
            ) : null}

            {selectedNode.type === 'specs' || selectedNode.type === 'accordion' ? (
              <ItemsEditor
                rows={itemsOf(selectedNode.settings)}
                keys={selectedNode.type === 'specs' ? ['label', 'value'] : ['title', 'body']}
                labels={selectedNode.type === 'specs' ? ['الاسم', 'القيمة'] : ['العنوان', 'النص']}
                onChange={(rows) => b.updateSettings(selectedNode.id, { items: rows })}
              />
            ) : null}

            {selectedNode.type === 'buy_block' ? (
              <>
                <label>
                  المنتج
                  <input
                    value={str(selectedNode.settings, 'product')}
                    onChange={(event) => b.updateSettings(selectedNode.id, { product: event.target.value })}
                  />
                </label>
                <label>
                  سطر التوصيل
                  <input
                    value={str(selectedNode.settings, 'delivery')}
                    onChange={(event) => b.updateSettings(selectedNode.id, { delivery: event.target.value })}
                  />
                </label>
              </>
            ) : null}

            <div className="builder-group">
              <button type="button" onClick={() => b.move(selectedNode.id, -1)}>
                أعلى
              </button>
              <button type="button" onClick={() => b.move(selectedNode.id, 1)}>
                أسفل
              </button>
              <button type="button" className="danger" onClick={() => b.remove(selectedNode.id)}>
                حذف
              </button>
            </div>
          </>
        ) : (
          <p>اختر عنصراً من الصفحة.</p>
        )}
      </aside>
    </div>
  );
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
