import { useCallback, useEffect, useState } from 'react';

import { API, headers } from '../api';

/**
 * The catalogue: what the shop sells, one product at a time.
 *
 * The API is `GET /api/products` (search, status, paging), `GET /api/products/{id}`,
 * `POST /api/products`, `PATCH /api/products/{id}`, the image endpoints under the same product,
 * and `POST /api/receipts` / `POST /api/adjustments` for stock.
 *
 * One rule shapes every write here: **the product PATCH replaces the variant set**, so a variant
 * left out of the body is retired. The screen therefore sends back exactly what it loaded plus
 * its own edit, with the `version` it read - a second person editing the same product gets a 409
 * instead of silently retiring a size.
 */

export type ProductListItem = {
  id: string;
  categoryId: string | null;
  nameAr: string;
  nameEn: string | null;
  slug: string;
  status: string;
  version: number;
  variantCount: number;
  minPrice: number | null;
  maxPrice: number | null;
  updatedAt: string;
};

export type OptionValue = { id: string; value: string; sort: number };
export type Option = { id: string; name: string; sort: number; values: OptionValue[] };

export type Variant = {
  id: string;
  productId: string;
  sku: string;
  barcode: string | null;
  price: number;
  compareAtPrice: number | null;
  isActive: boolean;
  optionValueIds: string[];
};

export type Image = { id: string; objectKey: string; url: string; sort: number; bytes: number; width: number; height: number };

export type Product = {
  id: string;
  categoryId: string | null;
  nameAr: string;
  nameEn: string | null;
  slug: string;
  descriptionAr: string | null;
  descriptionEn: string | null;
  status: string;
  version: number;
  options: Option[];
  variants: Variant[];
  images: Image[];
};

export type StockRow = { branchId: string; variantId: string; sku: string; onHand: number; reserved: number; available: number };
export type Branch = { id: string; name: string; isActive: boolean; isOnline: boolean; safetyReserve: number };

export const STATUS_LABELS: Record<string, string> = {
  draft: 'مسودة',
  active: 'معروض',
  archived: 'مؤرشف',
};

type ProductPage = { items: ProductListItem[]; nextCursor: string | null };

/** A row the owner is typing: a variant that exists, or one that is being added. */
export type VariantRow = {
  id: string | null;
  sku: string;
  price: string;
  compareAtPrice: string;
  isActive: boolean;
  /** One value position per option, in the option order the product was loaded with. */
  selection: number[];
};

export type ProductsOptions = { active: boolean; onUnauthorized: () => void };

/** Where a loaded variant sits in its product's options, as positions rather than value ids. */
function rowOf(product: Product, variant: Variant): VariantRow {
  const selection = product.options.map((option) => {
    const at = option.values.findIndex((value) => variant.optionValueIds.includes(value.id));
    return at < 0 ? 0 : at;
  });
  return {
    id: variant.id,
    sku: variant.sku,
    price: String(variant.price),
    compareAtPrice: variant.compareAtPrice === null ? '' : String(variant.compareAtPrice),
    isActive: variant.isActive,
    selection,
  };
}

/** The whole product as the PATCH wants it: what was loaded, plus the rows as they stand now. */
function documentBody(
  product: Product,
  fields: { nameAr: string; nameEn: string; slug: string; descriptionAr: string; status: string },
  rows: VariantRow[],
  status: string,
) {
  return {
    nameAr: fields.nameAr,
    nameEn: fields.nameEn || null,
    slug: fields.slug,
    descriptionAr: fields.descriptionAr || null,
    status,
    version: product.version,
    options: product.options.map((option) => ({ name: option.name, values: option.values.map((value) => value.value) })),
    variants: rows.map((row) => ({
      ...(row.id ? { id: row.id } : {}),
      sku: row.sku,
      price: Number(row.price),
      compareAtPrice: row.compareAtPrice === '' ? null : Number(row.compareAtPrice),
      isActive: row.isActive,
      selection: row.selection.map((value, option) => ({ option, value })),
    })),
  };
}

export function useProducts({ active, onUnauthorized }: ProductsOptions) {
  const [items, setItems] = useState<ProductListItem[]>([]);
  const [query, setQuery] = useState('');
  const [status, setStatus] = useState<string | null>(null);
  const [cursor, setCursor] = useState<string | null>(null);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [trail, setTrail] = useState<(string | null)[]>([]);

  const [product, setProduct] = useState<Product | null>(null);
  const [fields, setFields] = useState<{ nameAr: string; nameEn: string; slug: string; descriptionAr: string; status: string }>({
    nameAr: '',
    nameEn: '',
    slug: '',
    descriptionAr: '',
    status: 'draft',
  });
  const [rows, setRows] = useState<VariantRow[]>([]);

  const [creating, setCreating] = useState(false);
  const [fresh, setFresh] = useState({ nameAr: '', slug: '', option: 'المقاس', values: 'S,M,L', price: '' });

  const [notice, setNotice] = useState('');
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);

  const [branches, setBranches] = useState<Branch[]>([]);
  const [stock, setStock] = useState<StockRow[]>([]);
  const [receipt, setReceipt] = useState({ branchId: '', variantId: '', quantity: '' });
  const [adjustment, setAdjustment] = useState({ branchId: '', variantId: '', delta: '', note: '' });

  /**
   * Stock for this product's variants, read one variant at a time: `/api/stock` pages, and a
   * product's rows are not guaranteed to be on its first page.
   */
  const loadStock = useCallback(
    async (variantIds: string[]) => {
      const [branchResponse, ...stockResponses] = await Promise.all([
        fetch(`${API}/api/branches`, { credentials: 'include' }),
        ...variantIds.map((id) => fetch(`${API}/api/stock?variantId=${id}`, { credentials: 'include' })),
      ]);
      if (branchResponse.status === 401 || branchResponse.status === 403) {
        onUnauthorized();
        return;
      }
      if (!branchResponse.ok) {
        return;
      }
      const branchList = (await branchResponse.json()) as Branch[];
      const rows: StockRow[] = [];
      for (const response of stockResponses) {
        if (!response.ok) {
          continue;
        }
        const page = (await response.json()) as { items: StockRow[]; nextCursor: string | null };
        rows.push(...page.items);
      }
      setBranches(branchList);
      setStock(rows);
      setReceipt((current) => ({ ...current, branchId: current.branchId || (branchList[0]?.id ?? '') }));
      setAdjustment((current) => ({ ...current, branchId: current.branchId || (branchList[0]?.id ?? '') }));
    },
    [onUnauthorized],
  );

  const list = useCallback(
    async (at: string | null) => {
      const params = new URLSearchParams();
      if (query.trim().length > 0) {
        params.set('q', query.trim());
      }
      if (status) {
        params.set('status', status);
      }
      if (at) {
        params.set('cursor', at);
      }
      const response = await fetch(`${API}/api/products?${params.toString()}`, { credentials: 'include' });
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(`تعذر تحميل المنتجات (${response.status})`);
        return;
      }
      const page = (await response.json()) as ProductPage;
      setItems(page.items);
      setNextCursor(page.nextCursor);
      setCursor(at);
      setFailed(false);
    },
    [onUnauthorized, query, status],
  );

  useEffect(() => {
    if (active) {
      setTrail([]);
      void list(null);
    }
  }, [active, list]);

  /** The whole product, as the API has it: the version in here is the one a save must send. */
  const open = useCallback(
    async (id: string) => {
      setNotice('');
      setFailed(false);
      const response = await fetch(`${API}/api/products/${id}`, { credentials: 'include' });
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(`تعذر فتح المنتج (${response.status})`);
        return;
      }
      const found = (await response.json()) as Product;
      setProduct(found);
      setFields({
        nameAr: found.nameAr,
        nameEn: found.nameEn ?? '',
        slug: found.slug,
        descriptionAr: found.descriptionAr ?? '',
        status: found.status,
      });
      setRows(found.variants.map((variant) => rowOf(found, variant)));
      await loadStock(found.variants.map((variant) => variant.id));
    },
    [loadStock, onUnauthorized],
  );

  const edit = useCallback((patch: Partial<typeof fields>) => {
    setFields((current) => ({ ...current, ...patch }));
  }, []);

  const setRow = useCallback((index: number, patch: Partial<VariantRow>) => {
    setRows((current) => current.map((row, at) => (at === index ? { ...row, ...patch } : row)));
  }, []);

  const addRow = useCallback(() => {
    setRows((current) => [
      ...current,
      {
        id: null,
        sku: '',
        price: '',
        compareAtPrice: '',
        isActive: true,
        // A new size starts on the first value of each option; the owner picks the real one.
        selection: (product?.options ?? []).map(() => 0),
      },
    ]);
  }, [product]);

  const removeRow = useCallback((index: number) => {
    setRows((current) => current.filter((_, at) => at !== index));
  }, []);

  /**
   * Saves the product. Everything the API sent comes back unchanged, the rows the owner edited
   * are the variants, and a row without an id is a new one. The version is the one that was read.
   *
   * The variants are named by `selection` - a position into the options in the same body - and
   * never by value id: the PATCH replaces the option values, so the ids the screen loaded are
   * gone by the time the write lands, and naming a dead id is a 500.
   */
  const save = useCallback(async () => {
    if (!product) {
      return;
    }
    setBusy(true);
    setNotice('');
    setFailed(false);
    const response = await fetch(`${API}/api/products/${product.id}`, {
      method: 'PATCH',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify(documentBody(product, fields, rows, fields.status)),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      const problem = (await response.json().catch(() => ({}))) as { error?: string };
      setFailed(true);
      // A 409 here is the version check: someone else saved this product first.
      setNotice(`${response.status}: ${problem.error ?? 'تعذر الحفظ'}`);
      return;
    }
    const saved = (await response.json()) as Product;
    setProduct(saved);
    setRows(saved.variants.map((variant) => rowOf(saved, variant)));
    setNotice('تم الحفظ');
    await list(cursor);
  }, [cursor, fields, list, onUnauthorized, product, rows]);

  const archive = useCallback(async () => {
    if (!product) {
      return;
    }
    edit({ status: 'archived' });
    setBusy(true);
    setNotice('');
    const response = await fetch(`${API}/api/products/${product.id}`, {
      method: 'PATCH',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify(documentBody(product, fields, rows, 'archived')),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      const problem = (await response.json().catch(() => ({}))) as { error?: string };
      setFailed(true);
      setNotice(`${response.status}: ${problem.error ?? 'تعذر الأرشفة'}`);
      return;
    }
    const saved = (await response.json()) as Product;
    setProduct(saved);
    setFields((current) => ({ ...current, status: saved.status }));
    setNotice('تمت الأرشفة');
    await list(cursor);
  }, [cursor, edit, fields, list, onUnauthorized, product, rows]);

  const upload = useCallback(
    async (file: File) => {
      if (!product) {
        return;
      }
      setBusy(true);
      setNotice('');
      setFailed(false);
      const body = new FormData();
      body.append('file', file);
      // No content-type here: the browser writes the multipart boundary itself.
      const response = await fetch(`${API}/api/products/${product.id}/images`, {
        method: 'POST',
        credentials: 'include',
        headers: headers(false),
        body,
      });
      setBusy(false);
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        const problem = (await response.json().catch(() => ({}))) as { error?: string };
        setFailed(true);
        setNotice(`${response.status}: ${problem.error ?? 'تعذر رفع الصورة'}`);
        return;
      }
      setNotice('تم رفع الصورة');
      await open(product.id);
    },
    [onUnauthorized, open, product],
  );

  const removeImage = useCallback(
    async (imageId: string) => {
      if (!product) {
        return;
      }
      setBusy(true);
      const response = await fetch(`${API}/api/products/${product.id}/images/${imageId}`, {
        method: 'DELETE',
        credentials: 'include',
        headers: headers(false),
      });
      setBusy(false);
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(`تعذر حذف الصورة (${response.status})`);
        return;
      }
      await open(product.id);
    },
    [onUnauthorized, open, product],
  );

  /** A new product starts as a draft with one variant per value the owner typed. */
  const create = useCallback(async () => {
    const values = fresh.values
      .split(',')
      .map((value) => value.trim())
      .filter((value) => value.length > 0);
    if (fresh.nameAr.trim().length === 0 || fresh.slug.trim().length === 0 || values.length === 0) {
      setFailed(true);
      setNotice('اكتب الاسم والرابط والقيم.');
      return;
    }
    const price = Number(fresh.price);
    if (!Number.isFinite(price) || price <= 0) {
      setFailed(true);
      setNotice('السعر لازم يكون رقم أكبر من صفر.');
      return;
    }
    setBusy(true);
    setNotice('');
    setFailed(false);
    const response = await fetch(`${API}/api/products`, {
      method: 'POST',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify({
        nameAr: fresh.nameAr.trim(),
        slug: fresh.slug.trim(),
        status: 'draft',
        options: [{ name: fresh.option.trim() || 'المقاس', values }],
        variants: values.map((value, index) => ({
          sku: `${fresh.slug.trim()}-${value}`,
          price,
          isActive: true,
          selection: [{ option: 0, value: index }],
        })),
      }),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      const problem = (await response.json().catch(() => ({}))) as { error?: string };
      setFailed(true);
      setNotice(`${response.status}: ${problem.error ?? 'تعذر إنشاء المنتج'}`);
      return;
    }
    const made = (await response.json()) as Product;
    setCreating(false);
    setFresh({ nameAr: '', slug: '', option: 'المقاس', values: 'S,M,L', price: '' });
    setNotice(`تم إنشاء ${made.nameAr}`);
    await list(null);
    await open(made.id);
  }, [fresh, list, onUnauthorized, open]);

  /** Stock: a receipt adds what arrived, an adjustment corrects a count that was wrong. */
  const postReceipt = useCallback(async () => {
    const quantity = Number(receipt.quantity);
    if (!receipt.branchId || !receipt.variantId || !Number.isInteger(quantity) || quantity <= 0) {
      setFailed(true);
      setNotice('اختر الفرع والمقاس واكتب كمية صحيحة.');
      return;
    }
    setBusy(true);
    const response = await fetch(`${API}/api/receipts`, {
      method: 'POST',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify({ branchId: receipt.branchId, lines: [{ variantId: receipt.variantId, quantity }] }),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      const problem = (await response.json().catch(() => ({}))) as { error?: string };
      setFailed(true);
      setNotice(`${response.status}: ${problem.error ?? 'تعذر تسجيل الاستلام'}`);
      return;
    }
    setReceipt((current) => ({ ...current, quantity: '' }));
    setNotice('تم تسجيل الاستلام');
    if (product) {
      await open(product.id);
    }
  }, [onUnauthorized, open, product, receipt]);

  const postAdjustment = useCallback(async () => {
    const delta = Number(adjustment.delta);
    if (!adjustment.branchId || !adjustment.variantId || !Number.isInteger(delta) || delta === 0) {
      setFailed(true);
      setNotice('اختر الفرع والمقاس واكتب فرقاً صحيحاً (مش صفر).');
      return;
    }
    setBusy(true);
    const response = await fetch(`${API}/api/adjustments`, {
      method: 'POST',
      credentials: 'include',
      headers: headers(true),
      body: JSON.stringify({
        branchId: adjustment.branchId,
        variantId: adjustment.variantId,
        delta,
        note: adjustment.note || null,
      }),
    });
    setBusy(false);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      const problem = (await response.json().catch(() => ({}))) as { error?: string };
      setFailed(true);
      setNotice(`${response.status}: ${problem.error ?? 'تعذر التسوية'}`);
      return;
    }
    setAdjustment((current) => ({ ...current, delta: '', note: '' }));
    setNotice('تم تسجيل التسوية');
    if (product) {
      await open(product.id);
    }
  }, [adjustment, onUnauthorized, open, product]);

  const older = useCallback(async () => {
    if (!nextCursor) {
      return;
    }
    setTrail((current) => [...current, cursor]);
    await list(nextCursor);
  }, [cursor, list, nextCursor]);

  const newer = useCallback(async () => {
    if (trail.length === 0) {
      return;
    }
    const previous = trail[trail.length - 1];
    setTrail((current) => current.slice(0, -1));
    await list(previous);
  }, [list, trail]);

  return {
    title: 'المنتجات',
    frameClass: 'builder',
    items,
    query,
    setQuery,
    status,
    setStatus,
    nextCursor,
    canGoBack: trail.length > 0,
    older,
    newer,
    reload: () => list(cursor),
    product,
    fields,
    edit,
    rows,
    setRow,
    addRow,
    removeRow,
    save,
    archive,
    upload,
    removeImage,
    creating,
    setCreating,
    fresh,
    setFresh,
    create,
    open,
    close: () => {
      setProduct(null);
      setNotice('');
    },
    branches,
    stock,
    receipt,
    setReceipt,
    adjustment,
    setAdjustment,
    postReceipt,
    postAdjustment,
    notice,
    failed,
    busy,
  };
}

export type Products = ReturnType<typeof useProducts>;
