import './products.css';

import { STATUS_LABELS, type Products } from './useProducts';

/**
 * The catalogue screen: the list the shop works from, one product opened beside it.
 *
 * Every write goes through the product PATCH, which replaces the variant set: what the owner
 * sees here is what is sent back, plus their edit, with the version that was read. A save that
 * loses the race answers 409 and the screen shows it instead of overwriting.
 */

const money = (value: number | null) => (value === null ? '—' : `${value.toFixed(2)} ج.م`);

const when = (iso: string) => new Date(iso).toLocaleDateString('ar-EG');

export function ProductsBar({ p }: { p: Products }) {
  return (
    <>
      <div className="builder-group">
        <input
          className="products-search"
          placeholder="ابحث بالاسم أو الـ SKU"
          value={p.query}
          onChange={(event) => p.setQuery(event.target.value)}
        />
        <button type="button" onClick={() => void p.reload()}>
          بحث
        </button>
      </div>
      <div className="builder-group">
        <button type="button" className={p.status === null ? 'on' : ''} onClick={() => p.setStatus(null)}>
          الكل
        </button>
        {Object.entries(STATUS_LABELS).map(([status, label]) => (
          <button
            key={status}
            type="button"
            className={p.status === status ? 'on' : ''}
            onClick={() => p.setStatus(status)}
          >
            {label}
          </button>
        ))}
      </div>
      <div className="builder-group">
        <button type="button" disabled={!p.canGoBack} onClick={() => void p.newer()}>
          السابق
        </button>
        <button type="button" disabled={!p.nextCursor} onClick={() => void p.older()}>
          التالي
        </button>
      </div>
      <span className="builder-status">{p.notice}</span>
      <button type="button" className={p.creating ? 'on' : ''} onClick={() => p.setCreating(!p.creating)}>
        منتج جديد
      </button>
    </>
  );
}

export function ProductsBody({ p }: { p: Products }) {
  // One local name for the open product: the callbacks below close over it, and a closure over
  // `p.product` would lose the narrowing the branch above just established.
  const product = p.product;

  return (
    <div className="products-body">
      <section className="products-list">
        {p.items.length === 0 ? (
          <p className="builder-note">لا توجد منتجات.</p>
        ) : (
          <table className="products-table">
            <thead>
              <tr>
                <th>المنتج</th>
                <th>الحالة</th>
                <th>المقاسات</th>
                <th>السعر</th>
                <th>آخر تعديل</th>
              </tr>
            </thead>
            <tbody>
              {p.items.map((item) => (
                <tr key={item.id} className={p.product?.id === item.id ? 'on' : ''} onClick={() => void p.open(item.id)}>
                  <td>
                    {item.nameAr}
                    <span className="products-slug">{item.slug}</span>
                  </td>
                  <td>{STATUS_LABELS[item.status] ?? item.status}</td>
                  <td>{item.variantCount}</td>
                  <td>
                    {item.minPrice === null
                      ? '—'
                      : item.minPrice === item.maxPrice
                        ? money(item.minPrice)
                        : `${money(item.minPrice)} – ${money(item.maxPrice)}`}
                  </td>
                  <td>{when(item.updatedAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <aside className="products-detail">
        {p.creating ? (
          <section className="products-create">
            <h2>منتج جديد</h2>
            <label>
              الاسم
              <input value={p.fresh.nameAr} onChange={(event) => p.setFresh({ ...p.fresh, nameAr: event.target.value })} />
            </label>
            <label>
              الرابط
              <input value={p.fresh.slug} onChange={(event) => p.setFresh({ ...p.fresh, slug: event.target.value })} />
            </label>
            <label>
              اسم الخيار
              <input value={p.fresh.option} onChange={(event) => p.setFresh({ ...p.fresh, option: event.target.value })} />
            </label>
            <label>
              القيم (بينها فاصلة)
              <input value={p.fresh.values} onChange={(event) => p.setFresh({ ...p.fresh, values: event.target.value })} />
            </label>
            <label>
              السعر
              <input
                type="number"
                min={0}
                value={p.fresh.price}
                onChange={(event) => p.setFresh({ ...p.fresh, price: event.target.value })}
              />
            </label>
            <p className="builder-note">
              المنتج يتعمل مسودة، وبمقاس لكل قيمة. تقدر تعدّل أو تضيف بعد كده.
            </p>
            <div className="builder-group">
              <button type="button" className="save" disabled={p.busy} onClick={() => void p.create()}>
                إنشاء
              </button>
              <button type="button" onClick={() => p.setCreating(false)}>
                إلغاء
              </button>
            </div>
            {p.notice ? <p className={p.failed ? 'products-notice is-error' : 'products-notice'}>{p.notice}</p> : null}
          </section>
        ) : product === null ? (
          <p>اختر منتجاً من القائمة.</p>
        ) : (
          <section className="products-edit">
            <div className="products-edit-head">
              <h2>{product.nameAr}</h2>
              <span className="products-version">إصدار {product.version}</span>
            </div>

            <label>
              الاسم
              <input value={p.fields.nameAr} onChange={(event) => p.edit({ nameAr: event.target.value })} />
            </label>
            <label>
              الاسم بالإنجليزي
              <input value={p.fields.nameEn} onChange={(event) => p.edit({ nameEn: event.target.value })} />
            </label>
            <label>
              الرابط
              <input value={p.fields.slug} onChange={(event) => p.edit({ slug: event.target.value })} />
            </label>
            <label>
              الوصف
              <textarea
                rows={3}
                value={p.fields.descriptionAr}
                onChange={(event) => p.edit({ descriptionAr: event.target.value })}
              />
            </label>
            <label>
              الحالة
              <select value={p.fields.status} onChange={(event) => p.edit({ status: event.target.value })}>
                {Object.entries(STATUS_LABELS).map(([status, label]) => (
                  <option key={status} value={status}>
                    {label}
                  </option>
                ))}
              </select>
            </label>

            <h3>المقاسات</h3>
            <table className="products-variants">
              <thead>
                <tr>
                  <th>القيمة</th>
                  <th>SKU</th>
                  <th>السعر</th>
                  <th>قبل الخصم</th>
                  <th>معروض</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {p.rows.map((row, index) => (
                  <tr key={row.id ?? `new-${index}`}>
                    <td className="products-values">
                      {(product.options ?? []).length === 0 ? (
                        <span className="products-slug">بلا خيارات</span>
                      ) : (
                        (product.options ?? []).map((option, optionIndex) => (
                          <select
                            key={option.id}
                            aria-label={option.name}
                            value={row.selection[optionIndex] ?? 0}
                            onChange={(event) =>
                              p.setRow(index, {
                                selection: row.selection.map((value, at) =>
                                  at === optionIndex ? Number(event.target.value) : value,
                                ),
                              })
                            }
                          >
                            {option.values.map((value, valueIndex) => (
                              <option key={value.id} value={valueIndex}>
                                {value.value}
                              </option>
                            ))}
                          </select>
                        ))
                      )}
                    </td>
                    <td>
                      <input value={row.sku} onChange={(event) => p.setRow(index, { sku: event.target.value })} />
                    </td>
                    <td>
                      <input
                        type="number"
                        min={0}
                        value={row.price}
                        onChange={(event) => p.setRow(index, { price: event.target.value })}
                      />
                    </td>
                    <td>
                      <input
                        type="number"
                        min={0}
                        value={row.compareAtPrice}
                        onChange={(event) => p.setRow(index, { compareAtPrice: event.target.value })}
                      />
                    </td>
                    <td>
                      <input
                        type="checkbox"
                        checked={row.isActive}
                        onChange={(event) => p.setRow(index, { isActive: event.target.checked })}
                      />
                    </td>
                    <td>
                      <button type="button" className="danger" onClick={() => p.removeRow(index)}>
                        حذف
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <div className="builder-group products-actions">
              <button type="button" onClick={p.addRow}>
                أضف مقاس
              </button>
              <button type="button" className="save" disabled={p.busy} onClick={() => void p.save()}>
                حفظ
              </button>
              <button type="button" className="danger" disabled={p.busy} onClick={() => void p.archive()}>
                أرشفة
              </button>
            </div>
            <p className="builder-note">
              الحفظ بيبعت المقاسات اللي فوق زي ما هي: مقاس تشيله من الجدول بيتقفل ومش بيتمسح، والطلبات
              القديمة بتفضل تقراه.
            </p>

            <h3>الصور</h3>
            <div className="products-images">
              {product.images.map((image) => (
                <figure key={image.id}>
                  <img src={image.url} alt="" />
                  <button type="button" onClick={() => void p.removeImage(image.id)}>
                    حذف
                  </button>
                </figure>
              ))}
              <label className="products-upload">
                أضف صورة
                <input
                  type="file"
                  accept="image/*"
                  onChange={(event) => {
                    const file = event.target.files?.[0];
                    if (file) {
                      void p.upload(file);
                    }
                  }}
                />
              </label>
            </div>

            <h3>المخزون</h3>
            {p.stock.length === 0 ? (
              <p className="builder-note">لا يوجد رصيد مسجل للمقاسات دي.</p>
            ) : (
              <table className="products-stock">
                <thead>
                  <tr>
                    <th>الفرع</th>
                    <th>SKU</th>
                    <th>موجود</th>
                    <th>محجوز</th>
                    <th>متاح</th>
                  </tr>
                </thead>
                <tbody>
                  {p.stock.map((row) => (
                    <tr key={`${row.branchId}-${row.variantId}`}>
                      <td>{p.branches.find((branch) => branch.id === row.branchId)?.name ?? row.branchId}</td>
                      <td>{row.sku}</td>
                      <td>{row.onHand}</td>
                      <td>{row.reserved}</td>
                      <td>{row.available}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}

            <div className="products-stock-forms">
              <div>
                <h4>استلام</h4>
                <select
                  value={p.receipt.branchId}
                  onChange={(event) => p.setReceipt({ ...p.receipt, branchId: event.target.value })}
                >
                  {p.branches.map((branch) => (
                    <option key={branch.id} value={branch.id}>
                      {branch.name}
                    </option>
                  ))}
                </select>
                <select
                  value={p.receipt.variantId}
                  onChange={(event) => p.setReceipt({ ...p.receipt, variantId: event.target.value })}
                >
                  <option value="">المقاس</option>
                  {product.variants.map((variant) => (
                    <option key={variant.id} value={variant.id}>
                      {variant.sku}
                    </option>
                  ))}
                </select>
                <input
                  type="number"
                  min={1}
                  placeholder="الكمية"
                  value={p.receipt.quantity}
                  onChange={(event) => p.setReceipt({ ...p.receipt, quantity: event.target.value })}
                />
                <button type="button" disabled={p.busy} onClick={() => void p.postReceipt()}>
                  تسجيل
                </button>
              </div>
              <div>
                <h4>تسوية</h4>
                <select
                  value={p.adjustment.branchId}
                  onChange={(event) => p.setAdjustment({ ...p.adjustment, branchId: event.target.value })}
                >
                  {p.branches.map((branch) => (
                    <option key={branch.id} value={branch.id}>
                      {branch.name}
                    </option>
                  ))}
                </select>
                <select
                  value={p.adjustment.variantId}
                  onChange={(event) => p.setAdjustment({ ...p.adjustment, variantId: event.target.value })}
                >
                  <option value="">المقاس</option>
                  {product.variants.map((variant) => (
                    <option key={variant.id} value={variant.id}>
                      {variant.sku}
                    </option>
                  ))}
                </select>
                <input
                  type="number"
                  placeholder="الفرق (مثال -2)"
                  value={p.adjustment.delta}
                  onChange={(event) => p.setAdjustment({ ...p.adjustment, delta: event.target.value })}
                />
                <input
                  placeholder="السبب"
                  value={p.adjustment.note}
                  onChange={(event) => p.setAdjustment({ ...p.adjustment, note: event.target.value })}
                />
                <button type="button" disabled={p.busy} onClick={() => void p.postAdjustment()}>
                  تسجيل
                </button>
              </div>
            </div>

            {p.notice ? <p className={p.failed ? 'products-notice is-error' : 'products-notice'}>{p.notice}</p> : null}
          </section>
        )}
      </aside>
    </div>
  );
}
