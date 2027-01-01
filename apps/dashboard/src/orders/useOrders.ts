import { useCallback, useEffect, useState } from 'react';

import { API, headers } from '../api';

/**
 * The orders screen's state: the list, the filter, the one order that is open, and the calls
 * that move an order along.
 *
 * The API is the whole surface here - `GET /api/orders`, `GET /api/orders/{id}`,
 * `POST /api/orders/{id}/{step}` for confirm, cancel, ship, deliver and return, and
 * `POST /api/orders/{id}/mark-paid` - so nothing on this screen invents a call the server does
 * not answer. A refused move is shown as the server worded it, because "already paid" and
 * "cannot deliver before it shipped" are the two things the person at the counter needs to read.
 */

export type OrderListItem = {
  id: string;
  number: string;
  status: string;
  paymentStatus: string;
  fulfilment: string;
  phone: string;
  customerName: string | null;
  total: number;
  createdAt: string;
};

export type OrderItem = { variantId: string; name: string; unitPrice: number; quantity: number; lineTotal: number };

export type OrderEvent = { kind: string; note: string | null; actorUserId: string | null; createdAt: string };

export type OrderDetail = {
  id: string;
  number: string;
  status: string;
  paymentStatus: string;
  paymentMethod: string;
  fulfilment: string;
  address: Record<string, unknown> | null;
  phone: string;
  customerName: string | null;
  items: OrderItem[];
  subtotal: number;
  shippingFee: number;
  discount: number;
  total: number;
  createdAt: string;
  expiresAt: string | null;
  events: OrderEvent[];
};

type OrderPage = { items: OrderListItem[]; nextCursor: string | null };

/** The statuses the API knows, in the order they happen. */
export const ORDER_STATUSES = ['pending', 'confirmed', 'shipped', 'delivered', 'returned', 'cancelled'] as const;

export const STATUS_LABELS: Record<string, string> = {
  pending: 'قيد الانتظار',
  confirmed: 'مؤكد',
  shipped: 'تم الشحن',
  delivered: 'تم التسليم',
  returned: 'مرتجع',
  cancelled: 'ملغى',
};

export const PAYMENT_LABELS: Record<string, string> = {
  unpaid: 'غير مدفوع',
  paid: 'مدفوع',
  refunded: 'مسترد',
};

export const METHOD_LABELS: Record<string, string> = {
  cod: 'الدفع عند التسليم',
  transfer: 'تحويل أو محفظة',
};

export const STEP_LABELS: Record<string, string> = {
  confirm: 'تأكيد الطلب',
  cancel: 'إلغاء',
  ship: 'تم الشحن',
  deliver: 'تم التسليم',
  return: 'مرتجع',
};

/**
 * The moves the API allows from a status, copied from OrderStatus.NextFrom. Anything else is a
 * 409, so the screen offers only these and lets the server refuse the rest.
 */
export function nextSteps(status: string): string[] {
  switch (status) {
    case 'pending':
      return ['confirm', 'cancel'];
    case 'confirmed':
      return ['ship', 'cancel'];
    case 'shipped':
      return ['deliver'];
    case 'delivered':
      return ['return'];
    default:
      return [];
  }
}

/** A guest's address arrives as whatever the storefront stored; this reads it for a person. */
export function addressLines(address: Record<string, unknown> | null): string[] {
  if (!address) {
    return [];
  }
  return Object.entries(address)
    .filter(([, value]) => typeof value === 'string' && value.trim().length > 0)
    .map(([key, value]) => `${key}: ${String(value)}`);
}

export type OrdersOptions = {
  active: boolean;
  onUnauthorized: () => void;
};

export function useOrders({ active, onUnauthorized }: OrdersOptions) {
  const [orders, setOrders] = useState<OrderListItem[]>([]);
  const [filter, setFilter] = useState<string | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);
  const [detail, setDetail] = useState<OrderDetail | null>(null);
  const [notice, setNotice] = useState('');
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  /** The order waiting for a yes. Marking an order paid is the one move that spends money. */
  const [asking, setAsking] = useState<string | null>(null);

  const load = useCallback(async () => {
    const query = filter ? `?status=${encodeURIComponent(filter)}` : '';
    const response = await fetch(`${API}/api/orders${query}`, { credentials: 'include' });
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      setFailed(true);
      setNotice(`تعذر تحميل الطلبات (${response.status})`);
      return;
    }
    const page = (await response.json()) as OrderPage;
    setOrders(page.items);
    setFailed(false);
  }, [filter, onUnauthorized]);

  useEffect(() => {
    if (active) {
      void load();
    }
  }, [active, load]);

  const open = useCallback(
    async (id: string) => {
      setOpenId(id);
      setDetail(null);
      setAsking(null);
      setNotice('');
      const response = await fetch(`${API}/api/orders/${id}`, { credentials: 'include' });
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        setFailed(true);
        setNotice(`تعذر فتح الطلب (${response.status})`);
        return;
      }
      setDetail((await response.json()) as OrderDetail);
    },
    [onUnauthorized],
  );

  /** One move, from the API's own list. A refusal is kept as the server's own sentence. */
  const move = useCallback(
    async (id: string, step: string) => {
      setBusy(step);
      setNotice('');
      setFailed(false);
      const response = await fetch(`${API}/api/orders/${id}/${step}`, {
        method: 'POST',
        credentials: 'include',
        headers: headers(true),
        body: JSON.stringify({}),
      });
      setBusy(null);
      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }
      if (!response.ok) {
        const body = (await response.json().catch(() => ({}))) as { error?: string };
        // Refresh first, then say what happened: a reload clears the notice it did not cause.
        await load();
        setFailed(true);
        setNotice(`${response.status}: ${body.error ?? 'تعذر تنفيذ الطلب'}`);
        return;
      }
      setDetail((await response.json()) as OrderDetail);
      setNotice(`تم: ${STEP_LABELS[step] ?? step}`);
      await load();
    },
    [load, onUnauthorized],
  );

  /** Marking paid asks first, because it is the money action and it cannot be undone here. */
  const askPaid = useCallback((id: string) => {
    setAsking(id);
    setNotice('');
    setFailed(false);
  }, []);

  const cancelPaid = useCallback(() => setAsking(null), []);

  const confirmPaid = useCallback(async () => {
    const id = asking;
    if (!id) {
      return;
    }
    setAsking(null);
    setBusy('mark-paid');
    setNotice('');
    setFailed(false);
    const response = await fetch(`${API}/api/orders/${id}/mark-paid`, {
      method: 'POST',
      credentials: 'include',
      headers: headers(true),
    });
    setBusy(null);
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      const body = (await response.json().catch(() => ({}))) as { error?: string };
      await load();
      // 409 is the API saying the order already moved: show it as the server worded it.
      setFailed(true);
      setNotice(`${response.status}: ${body.error ?? 'تعذر تسجيل الدفع'}`);
      return;
    }
    setDetail((await response.json()) as OrderDetail);
    setNotice('تم تسجيل الدفع');
    await load();
  }, [asking, load, onUnauthorized]);

  return {
    title: 'الطلبات',
    frameClass: 'builder',
    orders,
    filter,
    setFilter,
    openId,
    detail,
    notice,
    failed,
    busy,
    asking,
    open,
    move,
    askPaid,
    cancelPaid,
    confirmPaid,
    reload: load,
  };
}

export type Orders = ReturnType<typeof useOrders>;
