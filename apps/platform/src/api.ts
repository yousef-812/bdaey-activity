/**
 * The platform API, from the browser that is already on the platform host.
 *
 * Every call carries the session cookie and, for anything that writes, the CSRF token the
 * login handed back. A failure is an ApiError carrying the status, because the screens show
 * the server's reason rather than inventing one.
 */

export class ApiError extends Error {
  readonly status: number;
  readonly code: string | null;

  constructor(status: number, code: string | null, message: string) {
    super(message);
    this.status = status;
    this.code = code;
  }
}

let csrfToken: string | null = null;

export function setCsrfToken(token: string | null): void {
  csrfToken = token;
}

type RequestInitLite = {
  method?: string;
  body?: unknown;
};

async function request<T>(path: string, init: RequestInitLite = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };

  if (init.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  if (csrfToken !== null && init.method !== undefined && init.method !== 'GET') {
    headers['X-CSRF-Token'] = csrfToken;
  }

  const response = await fetch(path, {
    method: init.method ?? 'GET',
    headers,
    credentials: 'include',
    body: init.body === undefined ? undefined : JSON.stringify(init.body),
  });

  const text = await response.text();
  const body = text.length > 0 ? (JSON.parse(text) as unknown) : null;

  if (!response.ok) {
    const error = body as { error?: string } | null;
    throw new ApiError(response.status, error?.error ?? null, error?.error ?? response.statusText);
  }

  return body as T;
}

export type LoginResult = { mfaRequired: boolean; totpSetUp: boolean; csrfToken: string };
export type Session = { email?: string; mfaPassed?: boolean };

export type Terms = {
  id: string;
  effectiveMonth: string;
  baseMonthlyPrice: number;
  commissionRatePercent: number;
  extraBranchMonthlyPrice: number;
  facebookMonthlyPrice: number;
  onlineGraceDays: number;
  offlineGraceDays: number;
  createdAt: string;
};

export type TermsInput = {
  baseMonthlyPrice: number;
  commissionRatePercent: number;
  extraBranchMonthlyPrice: number;
  facebookMonthlyPrice: number;
  onlineGraceDays: number;
  offlineGraceDays: number;
  effectiveYear: number;
  effectiveMonthOfYear: number;
};

export type Grant = {
  code: string;
  name: string;
  enabled: boolean;
  state: 'granted' | 'revoked' | null;
  quantity: number | null;
  periodEnd: string | null;
  expiresAt: string | null;
  graceDays: number | null;
};

export type Tenant = {
  id: string;
  name: string;
  status: string;
  createdAt: string;
  domains: string[];
  userCount: number;
};

/** What opening a shop answers: the tenant, and the owner's first password, shown once. */
export type OpenedShop = {
  tenant: Tenant;
  owner: { id: string; temporaryPassword: string; mustChangePassword: boolean };
};

export type OpenShopInput = { name: string; status: string; host: string; ownerEmail: string };

export type Subscription = {
  id: string;
  subjectTenantId: string;
  serviceCode: string;
  cycle: string;
  status: string;
  periodStart: string;
  periodEnd: string;
};

/** One row of the service catalogue: what a service is called and what it costs per cycle. */
export type Service = {
  code: string;
  name: string;
  monthlyPrice: number | null;
  yearlyPrice: number | null;
  isActive: boolean;
};

/** A coupon as the platform screen sees it: what it is worth, and what is left of it. */
export type Coupon = {
  code: string;
  discountPercent: number;
  maxUses: number;
  usedCount: number;
  expiresOn: string;
  createdAt: string;
  note: string | null;
  state: string;
};

/** What the screen sends to issue one. A missing code is a code the server makes. */
export type CouponInput = {
  code?: string;
  discountPercent: number;
  maxUses: number;
  expiresOn: string;
  note?: string;
};

/** Someone who filled the signup form, as the platform list shows them. */
export type Enquiry = {
  id: string;
  shopName: string;
  ownerName: string;
  phone: string;
  couponCode: string | null;
  discountPercent: number | null;
  status: string;
  createdAt: string;
};

/** A shop that asked to be deleted, as the platform's list shows it. */
export type PendingDeletion = {
  id: string;
  tenantId: string;
  tenantName: string;
  tenantStatus: string;
  reason: string | null;
  createdAt: string;
};

export type Invoice = {
  id: string;
  number: string;
  subjectTenantId: string;
  total: number;
  dueAt: string;
  status: string;
  issuedAt: string;
  remindedAt: string | null;
  paidAt: string | null;
};

export const api = {
  login: (email: string, password: string) =>
    request<LoginResult>('/api/platform/auth/login', { method: 'POST', body: { email, password } }),
  totp: (code: string) =>
    request<{ csrfToken: string }>('/api/platform/auth/totp', { method: 'POST', body: { code } }),
  me: () => request<Session>('/api/platform/auth/me'),
  logout: () => request<unknown>('/api/platform/auth/logout', { method: 'POST', body: {} }),

  terms: () => request<Terms[]>('/api/platform/billing/versions'),
  currentTerms: () => request<Terms>('/api/platform/billing/versions/current'),
  createTerms: (input: TermsInput) =>
    request<Terms>('/api/platform/billing/versions', { method: 'POST', body: input }),

  tenants: () => request<Tenant[]>('/api/platform/tenants'),
  updateTenant: (tenantId: string, body: { status: string }) =>
    request<Tenant>(`/api/platform/tenants/${tenantId}`, { method: 'PATCH', body }),
  grants: (tenantId: string) => request<Grant[]>(`/api/platform/tenants/${tenantId}/grants`),

  // Opening a shop is one call: the tenant, its first owner and the host it lives on. The
  // owner's temporary password comes back exactly once and is never readable again.
  openShop: (input: OpenShopInput) =>
    request<OpenedShop>('/api/platform/tenants', { method: 'POST', body: input }),
  setGrant: (tenantId: string, code: string, body: { enabled: boolean; quota?: string; quantity?: number }) =>
    request<unknown>(`/api/platform/tenants/${tenantId}/services/${code}`, { method: 'PUT', body }),

  // Billing. The price is not on the subscription: it comes from the service catalogue, so the
  // screen reads the catalogue and shows the price the cycle resolves to. There is no per-shop
  // price override in the API, and the screen does not pretend there is.
  services: () => request<Service[]>('/api/platform/services'),
  subscriptions: (tenantId: string) =>
    request<Subscription[]>(`/api/platform/subscriptions?tenantId=${tenantId}`),
  saveSubscription: (
    tenantId: string,
    serviceCode: string,
    body: { cycle: string; status: string; periodStart: string; periodEnd: string },
  ) =>
    request<Subscription>(`/api/platform/subscriptions/${tenantId}/${serviceCode}`, {
      method: 'PUT',
      body,
    }),
  coupons: () => request<Coupon[]>('/api/platform/coupons'),
  enquiries: () => request<Enquiry[]>('/api/platform/enquiries'),
  deletionRequests: () => request<PendingDeletion[]>('/api/platform/deletion-requests'),
  issueCoupon: (input: CouponInput) =>
    request<Coupon>('/api/platform/coupons', { method: 'POST', body: input }),

  invoices: (tenantId: string) => request<Invoice[]>(`/api/platform/invoices?tenantId=${tenantId}`),
  payInvoice: (invoiceId: string, body: { method: string; reference: string; amount: number }) =>
    request<unknown>(`/api/platform/invoices/${invoiceId}/payments`, { method: 'POST', body }),
};
