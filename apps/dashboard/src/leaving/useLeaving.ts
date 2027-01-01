import { useCallback, useEffect, useState } from 'react';

import { API, headers } from '../api';

/**
 * Leaving: the shop's own data, and telling us it wants to be deleted.
 *
 * Two calls, both on the shop's own host and both the shop's own: the download is a plain link
 * the browser follows (the session cookie travels with it), and the request is one POST. The
 * screen never decides anything: what it shows is what the API answered, and once a request is
 * pending the API keeps answering with it, so asking twice is the same request.
 */

export type DeletionRequest = {
  id: string;
  status: string;
  reason: string | null;
  createdAt: string;
};

export type Leaving = {
  title: string;
  frameClass: string;
  request: DeletionRequest | null;
  reason: string;
  setReason: (value: string) => void;
  asking: boolean;
  setAsking: (value: boolean) => void;
  busy: boolean;
  notice: string;
  exportUrl: string;
  ask: () => Promise<void>;
};

export function useLeaving({
  active,
  onUnauthorized,
}: {
  active: boolean;
  onUnauthorized: () => void;
}): Leaving {
  const [request, setRequest] = useState<DeletionRequest | null>(null);
  const [reason, setReason] = useState('');
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');

  const load = useCallback(async () => {
    const response = await fetch(`${API}/api/account/deletion-request`, { credentials: 'include' });
    if (response.status === 401 || response.status === 403) {
      onUnauthorized();
      return;
    }
    if (!response.ok) {
      setNotice(`تعذر قراءة الطلب (${response.status})`);
      return;
    }
    const body = (await response.json()) as { request: DeletionRequest | null };
    setRequest(body.request);
  }, [onUnauthorized]);

  useEffect(() => {
    if (active) {
      void load();
    }
  }, [active, load]);

  const ask = useCallback(async () => {
    setBusy(true);
    setNotice('');
    try {
      const response = await fetch(`${API}/api/account/deletion-request`, {
        method: 'POST',
        credentials: 'include',
        headers: headers(true),
        body: JSON.stringify({ reason: reason.trim().length > 0 ? reason.trim() : null }),
      });

      if (response.status === 401 || response.status === 403) {
        onUnauthorized();
        return;
      }

      if (!response.ok) {
        setNotice(`تعذر تسجيل الطلب (${response.status})`);
        return;
      }

      const body = (await response.json()) as { request: DeletionRequest };
      setRequest(body.request);
      setAsking(false);
      setNotice('طلبك اتسجل. مش بنحذف حاجة لوحدنا: هنكلمك قبل أي خطوة.');
    } finally {
      setBusy(false);
    }
  }, [asking, onUnauthorized, reason]);

  return {
    title: 'بياناتي',
    frameClass: 'leaving',
    request,
    reason,
    setReason,
    asking,
    setAsking,
    busy,
    notice,
    exportUrl: `${API}/api/account/export`,
    ask,
  };
}
